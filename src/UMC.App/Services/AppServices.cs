// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.ViewModels;
using UMC.Core;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Hardware;
using UMC.Core.Media;
using UMC.Core.Ocr;
using UMC.Core.Translation;
using UMC.Core.Text;
using UMC.Core.Updates;

namespace UMC.App.Services;

public enum Section
{
    Converter,
    Montage,
    Queue,
    Subtitles,
    Settings,
}

/// <summary>Короткое сообщение внизу окна, иногда с действием: «Вернуть».</summary>
public sealed record Toast(string Text, string? Action, IRelayCommand Run);

/// <summary>Общее для всех экранов: настройки, движок, видеокарты, сообщения и диалоги.</summary>
public sealed partial class AppServices : ObservableObject
{
    private readonly JsonFile<AppSettings> _settingsFile;
    private readonly Func<Task<(EncoderSupport, HardwareInfo)>> _findCards;
    private EncoderSupport _found = EncoderSupport.CpuOnly;
    private Task _check = Task.CompletedTask;
    private SpellChecker? _spelling;
    private IOcrEngine? _ocr;
    private ITranslator? _translator;

    /// <param name="folder">Папка с настройками и пресетами.</param>
    /// <param name="tools">null, если FFmpeg не найден.</param>
    /// <param name="findCards">Ищет видеокарты вместо обычной проверки: так тесты задают свои.</param>
    public AppServices(string folder, FfmpegTools? tools, Func<Task<(EncoderSupport, HardwareInfo)>>? findCards = null)
    {
        _findCards = findCards ?? FindCards;
        Folder = folder;
        Errors = new ErrorLog(folder);
        _settingsFile = new JsonFile<AppSettings>(Path.Combine(folder, "settings.json"));
        Settings = _settingsFile.Load();
        Presets = new PresetStore(Path.Combine(folder, "presets.json"));
        HasFfmpeg = tools is not null;
        tools ??= new FfmpegTools("ffmpeg", "ffprobe");
        Tools = tools;
        Reader = new MediaReader(tools);
        Frames = new FrameGrabber(tools);
        Estimator = new ConversionEstimator(Settings.MeasuredSpeeds);
        Temporary = new TemporaryFiles(folder);
        Queue = new ConversionQueue(new MediaConverter(tools, Temporary))
        {
            LimitFor = device => Settings.For(device) is { } s && (device == VideoDevice.Cpu || s.IsOn) ? s.Jobs : 0,
            FallBackToCpu = Settings.FallBackToCpu,
        };
    }

    /// <summary>Папка с настройками, пресетами и журналом ошибок.</summary>
    /// <param name="programFolder">Папка, в которой лежит UMC.exe.</param>
    public static string FolderFor(string programFolder)
    {
        if (File.Exists(Path.Combine(programFolder, ProgramCopy.PortableMark)))
        {
            var folder = Path.Combine(programFolder, "data");
            try
            {
                Directory.CreateDirectory(folder);
                // Папка могла найтись, а записать в неё нельзя: например, флешка защищена от записи.
                using (File.Create(Path.Combine(folder, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose))
                {
                    return folder;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Настройки сохранятся в обычном месте.
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);
    }

    /// <summary>Папка с настройками, пресетами и журналом ошибок.</summary>
    public string Folder { get; }

    public AppSettings Settings { get; }
    public ErrorLog Errors { get; }
    public PresetStore Presets { get; }
    public FfmpegTools Tools { get; }
    public bool HasFfmpeg { get; }
    public MediaReader Reader { get; }
    public FrameGrabber Frames { get; }
    public ConversionEstimator Estimator { get; }
    public ConversionQueue Queue { get; }
    public TemporaryFiles Temporary { get; }

    /// <summary>Видеокарты, которые прошли проверку, вместе с выключенными.</summary>
    public EncoderSupport Found => _found;

    /// <summary>Видеокарты, которыми можно пользоваться.</summary>
    public EncoderSupport Encoders => _found.Only(device => Settings.For(device).IsOn);

    public HardwareInfo Hardware { get; private set; } = new(null, new Dictionary<VideoDevice, string>());

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    /// <summary>Идущая или последняя проверка видеокарт.</summary>
    public Task Checked => _check;

    public ObservableCollection<Toast> Toasts { get; } = [];

    [ObservableProperty]
    public partial DialogViewModel? Dialog { get; private set; }

    /// <summary>Сколько места на диске, где лежит путь. Тесты подставляют свой ответ.</summary>
    public Func<string, DriveSpace?> FindSpace { get; set; } = DriveSpace.Of;

    /// <summary>Откуда брать новые версии. Тесты подставляют свои.</summary>
    public UpdateSource Updates { get; set; } = new();

    /// <summary>Эта копия программы. Тесты подставляют свою.</summary>
    public ProgramCopy Program { get; set; } = ProgramCopy.Find(AppContext.BaseDirectory);

    /// <summary>Окно выбора файлов. Даёт главное окно.</summary>
    public IStorageProvider? Storage { get; set; }

    /// <summary>Изменились видеокарты, их пределы или предпочтение.</summary>
    public event Action? DevicesChanged;

    public event Action<Section, SettingsTab?>? Navigated;

    public void GoTo(Section section, SettingsTab? tab = null) => Navigated?.Invoke(section, tab);

    public Task CheckCardsAsync() => IsChecking ? _check : _check = Check();

    public void OnDevicesChanged()
    {
        Queue.FallBackToCpu = Settings.FallBackToCpu;
        SaveSettings();
        DevicesChanged?.Invoke();
        Queue.StartWaiting();
    }

    /// <summary>Проверка орфографии: словари Hunspell из папки и свои слова из настроек.</summary>
    public SpellChecker Spelling => _spelling ??= SpellLibrary.Open(Settings.DictionaryFolder, Settings.OwnWords);

    /// <summary>Распознавание субтитров-картинок: Tesseract рядом с программой.</summary>
    /// <returns>null, если Tesseract не найден.</returns>
    public IOcrEngine? Ocr => _ocr ??= OcrTools.Find() is { } tools ? new TesseractOcr(tools.Program, Settings.OcrLanguages) : null;

    /// <summary>Подменяет движок распознавания: так тесты проверяют весь путь без Tesseract.</summary>
    public void SetOcr(IOcrEngine? engine) => _ocr = engine;

    /// <summary>Модели перевода, которые лежат рядом с программой.</summary>
    public IReadOnlyList<TranslationModel> Translations => TranslationModel.Installed(Settings.TranslateFolder);

    /// <summary>Переводчик выбранной модели; null, если моделей нет.</summary>
    /// <remarks>Модель читается при первом переводе: полторы сотни мегабайт в память просто так не берём.</remarks>
    public ITranslator? Translator =>
        _translator ??= (TranslationModel.Find(Settings.TranslateFolder) is { } model ? new MarianTranslator(model) : null);

    /// <summary>Запоминает выбранную модель.</summary>
    public void ChooseTranslation(TranslationModel model)
    {
        if (Settings.TranslateFolder == model.Folder)
        {
            return;
        }

        (_translator as IDisposable)?.Dispose();
        _translator = null;
        Settings.TranslateFolder = model.Folder;
        SaveSettings();
    }

    /// <summary>Подменяет переводчика: так тесты проверяют весь путь без моделей.</summary>
    public void SetTranslator(ITranslator? translator) => _translator = translator;

    /// <summary>Добавляет слово в свои, если его там ещё нет.</summary>
    /// <returns>true, если слово новое.</returns>
    public bool AddOwnWord(string word)
    {
        var clean = word.Trim();
        if (clean.Length == 0 || Settings.OwnWords.Contains(clean, StringComparer.CurrentCultureIgnoreCase))
        {
            return false;
        }

        Settings.OwnWords.Add(clean);
        ForgetSpelling();
        SaveSettings();
        return true;
    }

    /// <summary>Заменяет список своих слов целиком.</summary>
    public void SetOwnWords(IEnumerable<string> words)
    {
        Settings.OwnWords = [.. words.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)];
        ForgetSpelling();
        SaveSettings();
    }

    /// <summary>Забывает собранную проверку: её надо пересобрать, если сменились словари или свои слова.</summary>
    public void ForgetSpelling() => _spelling = null;

    public void SaveSettings()
    {
        try
        {
            _settingsFile.Save(Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Show(Texts.Fill(Strings.CannotSave, e.Message));
        }
    }

    /// <summary>Непредвиденная ошибка: записывает её и предлагает посмотреть. Программа продолжает работать.</summary>
    public void Report(Exception error)
    {
        Errors.Write(error);
        if (!Toasts.Any(t => t.Text == Strings.Unexpected))
        {
            Show(Strings.Unexpected, Strings.ShowDetails, () => SystemActions.ShowInFolder(Errors.FilePath));
        }
    }

    /// <returns>Убирает сообщение раньше времени.</returns>
    public Action Show(string text, string? action = null, Action? run = null)
    {
        Toast? toast = null;
        toast = new Toast(text, action, new RelayCommand(() =>
        {
            Toasts.Remove(toast!);
            run?.Invoke();
        }));
        while (Toasts.Count > 2)
        {
            Toasts.RemoveAt(0);
        }

        Toasts.Add(toast);
        DispatcherTimer.RunOnce(() => Toasts.Remove(toast), TimeSpan.FromSeconds(action is null ? 4 : 7));
        return () => Toasts.Remove(toast);
    }

    /// <summary>Показывает диалог и ждёт ответа. Второй диалог подождёт первого.</summary>
    /// <returns>Ключ нажатой кнопки; null, если диалог закрыли.</returns>
    public async Task<string?> AskAsync(DialogViewModel dialog)
    {
        while (Dialog is { } open)
        {
            await open.Answer;
        }

        Dialog = dialog;
        var answer = await dialog.Answer;
        Dialog = null;
        return answer;
    }

    /// <summary>Спрашивает, что делать с файлами, которые уже есть.</summary>
    /// <returns>«skip», «replace», «number» или null, если пользователь передумал.</returns>
    public Task<string?> AskAboutExistingAsync(string name, int count) => AskAsync(new DialogViewModel(Strings.ExistsTitle)
    {
        Message = Texts.Fill(Strings.ExistsText, count == 1 ? name : Texts.Fill(Strings.ExistsMore, name, count - 1)),
    }.With("skip", Strings.ExistsSkip).With("replace", Strings.ExistsReplace).With("number", Strings.ExistsNumber, isPrimary: true));

    /// <summary>Имена для новых задач: не совпадут ни с исходниками, ни с результатами тех, что уже в очереди.</summary>
    /// <param name="sources">Другие файлы, которые нельзя заменять.</param>
    public OutputNames NamesForQueue(IEnumerable<string> sources)
    {
        var others = Queue.Items.Where(i => i.State is QueueItemState.Waiting or QueueItemState.Running).ToList();
        return new OutputNames(
        [
            .. sources, .. others.SelectMany(i => i.Plan.Files), .. others.Select(i => i.OutputPath),
            .. others.SelectMany(i => i.Plan.SubtitleFilesFor(i.OutputPath)).Select(s => s.Path),
        ]);
    }

    /// <summary>Читает файлы по нескольку сразу и отдаёт в том же порядке. Вместо того, что не открылось, – null.</summary>
    public async IAsyncEnumerable<(string Path, MediaInfo? Media)> ReadFilesAsync(IReadOnlyList<string> files)
    {
        using var slots = new SemaphoreSlim(4);
        var reading = files.Select(async path =>
        {
            await slots.WaitAsync();
            try
            {
                return await Reader.ReadAsync(path);
            }
            catch (Exception e) when (e is MediaReadException or IOException or UnauthorizedAccessException or Win32Exception)
            {
                return null;
            }
            finally
            {
                slots.Release();
            }
        }).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            yield return (files[i], await reading[i]);
        }
    }

    /// <summary>Окно выбора файлов.</summary>
    /// <param name="filter">Как назвать нужные файлы.</param>
    public async Task<IReadOnlyList<string>> PickFilesAsync(string title, string filter, IEnumerable<string> extensions, bool several = true)
    {
        var files = await Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = several,
            FileTypeFilter =
            [
                new FilePickerFileType(filter) { Patterns = [.. extensions.Select(e => "*" + e)] },
                new FilePickerFileType(Strings.FilterAll) { Patterns = ["*"] },
            ],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await Storage!.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    /// <summary>Куда сохраняются готовые файлы.</summary>
    public string FolderText => Settings.OutputFolder ?? Strings.NextToSource;

    [RelayCommand]
    private async Task ChangeFolder()
    {
        var folders = new[] { Settings.OutputFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) }
            .Where(f => !string.IsNullOrEmpty(f)).Distinct();
        var dialog = new DialogViewModel(Strings.OutputFolder)
        {
            Options = new Picker([new Choice(null, Strings.NextToSource), .. folders.Select(f => new Choice(f, f!))], Settings.OutputFolder),
        };
        dialog.With("other", Strings.OtherFolder).With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true);
        var folder = await AskAsync(dialog) switch
        {
            "ok" => (string?)dialog.Options.Value,
            "other" => await PickFolderAsync(Strings.OutputFolder) ?? Settings.OutputFolder,
            _ => Settings.OutputFolder,
        };
        if (folder != Settings.OutputFolder)
        {
            Settings.OutputFolder = folder;
            SaveSettings();
            OnPropertyChanged(nameof(FolderText));
        }
    }

    /// <summary>Кадр из видео или null, если достать его не удалось.</summary>
    public async Task<Bitmap?> FrameAsync(MediaInfo media, TimeSpan position, int width, CancellationToken cancellationToken = default)
    {
        try
        {
            var picture = await Frames.GrabAsync(media, position, width, cancellationToken);
            return picture is null ? null : new Bitmap(new MemoryStream(picture));
        }
        catch (Exception e) when (e is Win32Exception or IOException or ArgumentException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task Check()
    {
        IsChecking = true;
        try
        {
            (_found, Hardware) = await _findCards();
        }
        finally
        {
            IsChecking = false;
        }

        DevicesChanged?.Invoke();
        Queue.StartWaiting();
    }

    private async Task<(EncoderSupport, HardwareInfo)> FindCards()
    {
        var hardware = await Task.Run(HardwareInfo.Read);
        return (HasFfmpeg ? await EncoderProbe.RunAsync(Tools) : EncoderSupport.CpuOnly, hardware);
    }
}
