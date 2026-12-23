// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Строка таблицы субтитров.</summary>
/// <remarks>После правки остаётся та же строка таблицы с новым содержимым, поэтому выбор и прокрутка не сбиваются.</remarks>
public sealed class SubtitleRow : ObservableObject
{
    public SubtitleRow(int number, SubtitleLine line, AppSettings rules)
    {
        Number = number;
        Line = line;
        Problem = FindProblem(line, rules);
    }

    public int Number { get; private set; }
    public SubtitleLine Line { get; private set; }
    public string Start => Texts.TimeCode(Line.Start);
    public string End => Texts.TimeCode(Line.End);
    public string Duration => Line.Duration.TotalSeconds.ToString("0.000");

    /// <summary>Что не так со временем; null, если всё хорошо.</summary>
    public string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    public void Update(int number, SubtitleLine line, AppSettings rules)
    {
        var problem = FindProblem(line, rules);
        if (ReferenceEquals(line, Line) && number == Number && problem == Problem)
        {
            return;
        }

        Number = number;
        Line = line;
        Problem = problem;
        OnPropertyChanged(string.Empty);
    }

    private static string? FindProblem(SubtitleLine line, AppSettings rules)
    {
        var seconds = line.Duration.TotalSeconds;
        if (seconds < rules.ShortestLineSeconds - 0.0005)
        {
            return Texts.Fill(Strings.TooShort, seconds.ToString("0.00"), Texts.Number(rules.ShortestLineSeconds));
        }

        var speed = line.PlainText.Count(c => c != '\n') / Math.Max(0.05, seconds);
        return speed > rules.CharsPerSecond + 0.05 ? Texts.Fill(Strings.TooFast, speed.ToString("0.0")) : null;
    }
}

/// <summary>Редактор субтитров.</summary>
public sealed partial class SubtitlesViewModel : ObservableObject, IDisposable
{
    private const int UndoLimit = 200;

    // При большей разнице таблицу быстрее построить заново.
    private const int MaxRowChanges = 40;

    // Пауза в наборе текста, после которой начинается новое действие для отмены.
    private const int StepPause = 1200;

    private readonly AppServices _app;
    private readonly QueueViewModel _queue;
    private readonly List<(Document Document, int Line)> _undo = [];
    private readonly List<(Document Document, int Line)> _redo = [];
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Document _document;
    private Document _saved;
    private string? _lastStep;
    private long _lastStepTime;

    public SubtitlesViewModel(AppServices app, QueueViewModel queue)
    {
        _app = app;
        _queue = queue;
        _document = _saved = NewDocument();
        Format = new Picker(FormatChoices(), SubtitleKind.SubRip, v => _ = ChooseFormatAsync((SubtitleKind?)v));
        Player = new PlayerViewModel(app);
        Wave = new WaveViewModel(app, Player);
        Player.Moved += OnMoved;
        _messageTimer.Tick += (_, _) =>
        {
            _messageTimer.Stop();
            Status = DocumentStatus();
        };
        Refresh();
    }

    /// <summary>Открытый файл в одном из состояний. Прежние состояния хранятся для отмены.</summary>
    /// <param name="Original">
    /// Содержимое до смены формата. Следующая смена считается от него, поэтому стили ASS не пропадут,
    /// если заглянуть в SubRip и вернуться.
    /// </param>
    /// <param name="Name">Имя файла без расширения.</param>
    /// <param name="File">Файл на диске; null, если его ещё нет.</param>
    /// <param name="FileKind">Формат файла на диске; null, если сохранить в нём нельзя.</param>
    private sealed record Document(
        SubtitleContent Content,
        SubtitleContent Original,
        string Name,
        string? File,
        SubtitleKind? FileKind,
        TextEncoding? Encoding)
    {
        /// <summary>Где предложить сохранить, пока файла на диске нет.</summary>
        public string? Folder { get; init; }

        /// <summary>Язык дорожки видео, из которой взяты субтитры.</summary>
        public string? Language { get; init; }

        /// <summary>Сохранение перепишет тот же файл.</summary>
        public bool IsSameFile => File is not null && Content.Kind == FileKind;

        public string FileName => IsSameFile ? Path.GetFileName(File!) : Name + Content.Kind.Extension;
    }

    public Picker Format { get; }

    [ObservableProperty]
    public partial ObservableCollection<SubtitleRow> Rows { get; private set; } = [];

    public bool IsEmpty => Rows.Count == 0 && !ShowsText;
    public bool HasRows => Rows.Count > 0 && !ShowsText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Counter))]
    public partial SubtitleRow? Selected { get; set; }

    public string Counter => $"{Selected?.Number ?? 0}/{Rows.Count}";

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasRows))]
    public partial bool ShowsText { get; private set; }

    /// <summary>Файл в выбранном формате, каким он будет на диске.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>Пустой новый файл сохранять незачем.</summary>
    public bool IsChanged => _document != _saved && (_document.File is not null || _document.Content.Lines.Count > 0);

    /// <summary>Имя файла для заголовка окна, у изменённого — со звёздочкой.</summary>
    public string Title => (IsChanged ? "*" : "") + _document.FileName;

    private bool CanUndo => _undo.Count > 0;
    private bool CanRedo => _redo.Count > 0;
    private bool CanReopen => _document is { File: not null, Encoding: not null };

    private TextEncoding SaveEncoding => EncodingFor(_document.Content.Kind, _document.Encoding);

    /// <summary>Спрашивает о несохранённых изменениях.</summary>
    /// <returns>false, если пользователь передумал.</returns>
    public async Task<bool> KeepChangesAsync()
    {
        if (!IsChanged)
        {
            return true;
        }

        var answer = await _app.AskAsync(new DialogViewModel(Strings.UnsavedTitle) { Message = Texts.Fill(Strings.UnsavedText, _document.FileName) }
            .With("cancel", Strings.Cancel).With("no", Strings.DoNotSave).With("save", Strings.Save, isPrimary: true));
        return answer == "no" || (answer == "save" && await SaveAsync());
    }

    public async Task OpenAsync(string path)
    {
        if (await KeepChangesAsync())
        {
            await ReadAsync(path, null);
        }
    }

    private async Task ReadAsync(string path, TextEncoding? encoding)
    {
        if (await ReadFileAsync(path, encoding) is not { } file)
        {
            return;
        }

        var video = FindVideo(path) ?? (_isVideoChosen ? VideoPath : null);
        Load(new Document(
            file.Content,
            file.Content,
            Path.GetFileNameWithoutExtension(path),
            path,
            file.CanSaveSame ? file.Content.Kind : null,
            file.Encoding));
        UseVideo(video);
        Say(file.CanSaveSame ? null : Texts.Fill(Strings.SubOnlyRead, file.FormatName));
    }

    /// <summary>Читает файл и при необходимости спрашивает частоту кадров.</summary>
    /// <returns>null, если файл не прочитан; об ошибке уже сказано.</returns>
    private async Task<SubtitleFile?> ReadFileAsync(string path, TextEncoding? encoding)
    {
        try
        {
            var file = await Task.Run(() => SubtitleFiles.Read(path, encoding));
            if (file.NeedsFrameRate)
            {
                if (await AskRateAsync(file.FormatName) is not { } rate)
                {
                    return null;
                }

                file = await Task.Run(() => SubtitleFiles.Read(path, encoding, rate));
            }

            if (file.UnreadLines > 0)
            {
                _app.Show(Texts.Fill(Strings.SubUnread, file.UnreadLines));
            }

            return file;
        }
        catch (Exception e) when (e is SubtitleException or IOException or UnauthorizedAccessException)
        {
            await TellAsync(Texts.Fill(Strings.SubOpenError, Path.GetFileName(path)), Texts.Error(e));
            return null;
        }
    }

    /// <summary>Открывает диалог конвертации с этими файлами.</summary>
    public async Task ConvertAsync(IReadOnlyList<string> paths)
    {
        var batch = new BatchViewModel(_app);
        batch.Add(paths);
        var answer = await _app.AskAsync(new DialogViewModel(Strings.BatchTitle) { Body = batch, IsWide = true }
            .With("cancel", Strings.Cancel).With("ok", Strings.BatchStart, isPrimary: true, batch.Check));
        if (answer == "ok")
        {
            await batch.RunAsync();
        }
    }

    [RelayCommand]
    private async Task New()
    {
        if (!await KeepChangesAsync())
        {
            return;
        }

        Edit(NewDocument());
        Say(Strings.SubCreated);
    }

    [RelayCommand]
    private async Task Open()
    {
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.SubOpen.TrimEnd('…'),
            FileTypeFilter = FileTypes(),
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await OpenAsync(path);
        }
    }

    [RelayCommand(CanExecute = nameof(CanReopen))]
    private async Task Reopen()
    {
        // Сохранять здесь не предлагаем: неверно прочитанный текст затёр бы исходный файл.
        if (IsChanged && !await ConfirmAsync(Strings.ReopenTitle, Texts.Fill(Strings.ReopenLose, _document.FileName), Strings.Continue))
        {
            return;
        }

        var path = _document.File!;
        DialogViewModel? dialog = null;
        var known = TextEncoding.Known;
        var current = known.FirstOrDefault(e => e.Encoding.CodePage == _document.Encoding!.Encoding.CodePage) ?? known[0];
        var options = new Picker(known.Select(e => new Choice(e, Texts.Encoding(e))), current, v => dialog!.Message = Preview((TextEncoding)v!));
        dialog = new DialogViewModel(Strings.ReopenTitle) { Options = options, Message = Preview(current) };
        dialog.With("cancel", Strings.Cancel).With("ok", Strings.SubOpen.TrimEnd('…'), isPrimary: true);
        if (await _app.AskAsync(dialog) == "ok")
        {
            await ReadAsync(path, (TextEncoding)options.Value!);
        }

        // Первые строки сразу показывают, подошла ли кодировка.
        string Preview(TextEncoding encoding)
        {
            try
            {
                var lines = SubtitleFiles.Read(path, encoding, _document.Content.FrameRate).Content.Lines;
                return string.Join("\n", lines.Take(3).Select(l => l.PlainText.Replace('\n', ' ')));
            }
            catch (Exception e) when (e is SubtitleException or IOException or UnauthorizedAccessException)
            {
                return Texts.Error(e);
            }
        }
    }

    [RelayCommand]
    private Task Save() => SaveAsync();

    [RelayCommand]
    private Task SaveAs() => SaveAsync(chooseName: true);

    [RelayCommand]
    private Task Batch() => ConvertAsync([]);

    [RelayCommand]
    private void ToggleText()
    {
        ShowsText = !ShowsText;
        RefreshText();
        Say(ShowsText ? Strings.SubAsText : Strings.SubAsTable);
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Step(_undo, _redo, Strings.SubUndone, Strings.SubNothingUndo);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Step(_redo, _undo, Strings.SubRedone, Strings.SubNothingRedo);

    [RelayCommand]
    private void OpenOptions() => _app.GoTo(Section.Settings, SettingsTab.Subtitles);

    [RelayCommand]
    private void OpenAbout() => _app.GoTo(Section.Settings, SettingsTab.About);

    [RelayCommand]
    private Task ShowKeys() => _app.AskAsync(new DialogViewModel(Strings.SubKeysTitle)
    {
        Body = new KeyList(
        [
            new(Strings.KeySpace, Strings.SubPlay),
            new(Strings.SubKeysLines, Strings.SubKeysLinesText),
            new("Insert", Strings.SubAddLine),
            new("Delete", Strings.SubDeleteLine),
            new("F8", Strings.SubSetAll),
            new("F9", Strings.SubSetStart),
            new("F10", Strings.SubSetEnd),
            new("Ctrl+I", Strings.SubItalic),
            new("Ctrl+F", Strings.SubFind),
            new("Ctrl+H", Strings.SubReplace),
            new("Ctrl+Shift+F", Strings.FixTitle),
            new("Ctrl+Z", Strings.SubUndo),
            new("Ctrl+Y", Strings.SubRedo),
            new("Alt+Enter", Strings.SubFullScreen),
            new(Strings.KeyArrows, Strings.KeyArrowsText),
            new(Strings.KeyWheel, Strings.KeyWheelText),
            new("Ctrl+N", Strings.SubNew),
            new("Ctrl+O", Strings.SubOpen.TrimEnd('…')),
            new("Ctrl+S", Strings.Save),
            new("Ctrl+Shift+S", Strings.SubSaveAs.TrimEnd('…')),
            new("F2", Strings.SubSource),
        ]),
    }.With("ok", Strings.Close, isPrimary: true));

    /// <summary>Правила для красных ячеек и кодировка могли поменяться в настройках.</summary>
    public void RefreshRules() => Refresh();

    public void Dispose()
    {
        _messageTimer.Stop();
        Wave.Dispose();
        Player.Dispose();
    }

    /// <summary>Если видео уже открыто, субтитры к нему и назовутся так же.</summary>
    private Document NewDocument()
    {
        var content = new SubtitleContent(SubtitleKind.SubRip, []);
        return new Document(content, content, VideoPath is null ? Strings.Untitled : Path.GetFileNameWithoutExtension(VideoPath), null, null, null)
        {
            Folder = Path.GetDirectoryName(VideoPath),
        };
    }

    private static List<Choice> FormatChoices() =>
        [.. SubtitleKind.Common.Select(k => new Choice(k, k.Name)), new Choice(null, Strings.AllFormats)];

    private static List<FilePickerFileType> FileTypes() =>
    [
        new(Strings.FilterSubtitles) { Patterns = [.. SubtitleKind.Extensions.Order().Select(e => "*" + e)] },
        new(Strings.FilterAll) { Patterns = ["*"] },
    ];

    private TextEncoding EncodingFor(SubtitleKind kind, TextEncoding? source) => SubtitleFiles.EncodingFor(
        kind,
        _app.Settings.SubtitleEncoding is { } name ? TextEncoding.Named(name) : source ?? TextEncoding.Utf8);

    /// <param name="kind">null — показать список всех форматов.</param>
    private async Task ChooseFormatAsync(SubtitleKind? kind)
    {
        if (kind is null)
        {
            var list = new FormatListViewModel(_document.Content.Kind);
            var answer = await _app.AskAsync(new DialogViewModel(Strings.AllFormatsTitle) { Body = list }
                .With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true, () => list.Selected is null ? Strings.NoSuchFormats : null));
            kind = answer == "ok" ? list.Selected : null;
        }

        var rate = _document.Original.FrameRate;
        if (kind is { IsFrameBased: true } && rate is null)
        {
            rate = await AskRateAsync(kind.Name);
            kind = rate is null ? null : kind;
        }

        if (kind is null || kind == _document.Content.Kind)
        {
            ShowFormat();
            return;
        }

        var original = _document.Original with { FrameRate = rate };
        Edit(_document with { Original = original, Content = original.ConvertTo(kind) });
        Say(Texts.Fill(Strings.FormatChanged, kind.Name, _document.FileName));
    }

    private async Task<double?> AskRateAsync(string format)
    {
        var rates = new Picker(BatchViewModel.Rates(), SubtitleContent.DefaultFrameRate);
        var answer = await _app.AskAsync(new DialogViewModel(Strings.RateTitle) { Message = Texts.Fill(Strings.RateText, format), Options = rates }
            .With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true));
        return answer == "ok" ? (double?)rates.Value : null;
    }

    /// <returns>false, если файл не сохранён.</returns>
    private async Task<bool> SaveAsync(bool chooseName = false)
    {
        var document = _document;
        var kind = document.Content.Kind;
        string path;
        if (document.File is null || chooseName)
        {
            var near = document.File is { } old ? Path.GetDirectoryName(old) : document.Folder;
            var folder = near is null ? null : await _app.Storage!.TryGetFolderFromPathAsync(near);
            var picked = await _app.Storage!.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.SubSaveAs.TrimEnd('…'),
                SuggestedFileName = document.FileName,
                SuggestedStartLocation = folder,
                DefaultExtension = kind.Extension,
                FileTypeChoices = [new FilePickerFileType(kind.Name) { Patterns = ["*" + kind.Extension] }],
            });
            if (picked?.TryGetLocalPath() is not { } chosen)
            {
                return false;
            }

            path = chosen;
        }
        else
        {
            path = Path.Combine(Path.GetDirectoryName(document.File)!, document.FileName);
            if (!document.IsSameFile && File.Exists(path) && !await ConfirmAsync(
                Strings.ReplaceTitle, Texts.Fill(Strings.ReplaceText, document.FileName), Strings.ExistsReplace))
            {
                return false;
            }
        }

        if (await WriteAsync(document.Content, path) is not { } encoding)
        {
            return false;
        }

        _document = _saved = document with
        {
            Name = Path.GetFileNameWithoutExtension(path),
            File = path,
            FileKind = kind,
            Encoding = encoding,
        };
        RefreshState();
        Say(Texts.Fill(Strings.SubSaved, path));
        return true;
    }

    /// <summary>Записывает файл и предупреждает, если формат или кодировка не сохранят весь текст.</summary>
    /// <returns>Кодировка файла; null, если он не записан.</returns>
    private async Task<TextEncoding?> WriteAsync(SubtitleContent content, string path)
    {
        var text = await Task.Run(() => content.ToText(Path.GetFileNameWithoutExtension(path)));
        if (!await Task.Run(() => content.IsTextKept(text)) &&
            !await ConfirmAsync(Strings.LossyTitle, Texts.Fill(Strings.LossyText, content.Kind.Name), Strings.SaveAnyway))
        {
            return null;
        }

        var encoding = SaveEncoding;
        if (encoding.Missing(text) is { Length: > 0 } missing)
        {
            if (!await ConfirmAsync(Strings.LostTitle, Texts.Fill(Strings.LostText, encoding.Name, missing), Strings.SaveUtf8))
            {
                return null;
            }

            encoding = TextEncoding.Utf8;
        }

        try
        {
            await Task.Run(() => SubtitleFiles.Write(path, text, encoding));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await TellAsync(Texts.Fill(Strings.SubSaveError, Path.GetFileName(path)), Texts.Error(e));
            return null;
        }

        return encoding;
    }

    private async Task<bool> ConfirmAsync(string title, string text, string yes) =>
        await _app.AskAsync(new DialogViewModel(title) { Message = text }
            .With("cancel", Strings.Cancel).With("ok", yes, isPrimary: true)) == "ok";

    private Task TellAsync(string title, string text) =>
        _app.AskAsync(new DialogViewModel(title) { Message = text }.With("ok", Strings.Close, isPrimary: true));

    /// <summary>Показывает только что открытые субтитры.</summary>
    private void Load(Document document)
    {
        _undo.Clear();
        _redo.Clear();
        _lastStep = null;
        _document = _saved = document;
        Refresh(0);
    }

    /// <param name="line">Номер строки с нуля, которую выбрать.</param>
    /// <param name="step">
    /// Одинаковый у правок, которые отменяются вместе: набор текста, перетаскивание, удержание кнопки.
    /// </param>
    private void Edit(Document document, int? line = null, string? step = null)
    {
        var isSameStep = step is not null && step == _lastStep && Environment.TickCount64 - _lastStepTime < StepPause;
        if (!isSameStep)
        {
            _undo.Add((_document, SelectedIndex));
            if (_undo.Count > UndoLimit)
            {
                _undo.RemoveAt(0);
            }
        }

        _lastStep = step;
        _lastStepTime = Environment.TickCount64;
        _redo.Clear();
        _document = document;
        Refresh(line);
    }

    private void Step(List<(Document Document, int Line)> from, List<(Document Document, int Line)> to, string done, string nothing)
    {
        if (from.Count == 0)
        {
            Say(nothing);
            return;
        }

        _lastStep = null;
        to.Add((_document, SelectedIndex));
        (_document, var line) = from[^1];
        from.RemoveAt(from.Count - 1);
        Refresh(line);
        Say(done);
    }

    /// <summary>Обновляет таблицу после правки. Строки, которые не изменились, не трогает.</summary>
    /// <param name="line">Какую строку выбрать; null — оставить прежнюю.</param>
    private void Refresh(int? line = null)
    {
        var lines = _document.Content.Lines;
        var selected = line ?? SelectedIndex;
        _isQuiet = true;
        if (Math.Abs(lines.Count - Rows.Count) > MaxRowChanges)
        {
            Rows = [.. lines.Select((l, i) => new SubtitleRow(i + 1, l, _app.Settings))];
        }
        else
        {
            var same = 0;
            while (same < lines.Count && same < Rows.Count && ReferenceEquals(lines[same], Rows[same].Line))
            {
                same++;
            }

            while (Rows.Count > lines.Count)
            {
                Rows.RemoveAt(Math.Min(same, Rows.Count - 1));
            }

            while (Rows.Count < lines.Count)
            {
                Rows.Insert(same, new SubtitleRow(same + 1, lines[same], _app.Settings));
                same++;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                Rows[i].Update(i + 1, lines[i], _app.Settings);
            }
        }

        Selected = Rows.Count == 0 ? null : Rows[Math.Clamp(selected, 0, Rows.Count - 1)];
        _isQuiet = false;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(FoundText));
        Player.SetEmptyLength(Math.Max(60, (lines.Count == 0 ? 0 : lines.Max(l => l.End).TotalSeconds) + 30));
        RefreshText();
        RefreshState();
        RefreshLine();
    }

    private void RefreshText() => Text = ShowsText ? _document.Content.ToText(_document.Name) : "";

    private void RefreshState()
    {
        ShowFormat();
        Status = DocumentStatus();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(Counter));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        ReopenCommand.NotifyCanExecuteChanged();
        EmbedCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Редкий формат появляется в списке, только пока он выбран.</summary>
    private void ShowFormat()
    {
        var kind = _document.Content.Kind;
        foreach (var extra in Format.Choices.Where(c => c.Value is SubtitleKind k && k != kind && !SubtitleKind.Common.Contains(k)).ToList())
        {
            Format.Choices.Remove(extra);
        }

        if (Format.Choices.All(c => !Equals(c.Value, kind)))
        {
            Format.Choices.Insert(Format.Choices.Count - 1, new Choice(kind, kind.Name));
        }

        Format.Show(kind);
    }

    private string DocumentStatus()
    {
        var kind = _document.Content.Kind;
        var name = kind.IsFrameBased && _document.Content.FrameRate is { } rate
            ? $"{kind.Name}, {Texts.Fill(Strings.Fps, rate.ToString("0.###"))}"
            : kind.Name;
        return _document.Encoding is { } source
            ? Texts.Fill(Strings.SubStatus, name, source.Name, SaveEncoding.Name)
            : Texts.Fill(Strings.SubStatusNew, name, SaveEncoding.Name);
    }

    /// <summary>Показывает сообщение в строке состояния; через пять секунд вернутся сведения о файле.</summary>
    private void Say(string? message)
    {
        _messageTimer.Stop();
        Status = message ?? DocumentStatus();
        if (message is not null)
        {
            _messageTimer.Start();
        }
    }
}

/// <summary>Сочетание клавиш и что оно делает.</summary>
public sealed record KeyHelp(string Keys, string Text);

public sealed record KeyList(IReadOnlyList<KeyHelp> Keys);

/// <summary>Список всех форматов с поиском.</summary>
public sealed partial class FormatListViewModel(SubtitleKind current) : ObservableObject
{
    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<SubtitleKind> Kinds { get; private set; } = SubtitleKind.All;

    [ObservableProperty]
    public partial SubtitleKind? Selected { get; set; } = SubtitleKind.All.Contains(current) ? current : SubtitleKind.All[0];

    partial void OnSearchChanged(string value)
    {
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var was = Selected;
        Kinds = [.. SubtitleKind.All.Where(k => Array.TrueForAll(words, w => $"{k.Name} {k.Extension}".Contains(w, StringComparison.OrdinalIgnoreCase)))];
        Selected = was is not null && Kinds.Contains(was) ? was : Kinds.FirstOrDefault();
    }
}
