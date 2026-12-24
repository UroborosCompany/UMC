// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using Container = UMC.Core.Conversion.Container;

namespace UMC.App.ViewModels;

public enum ConverterTab
{
    Video,
    Audio,
    Subtitles,
}

public sealed partial class ConverterViewModel : ObservableObject, IDisposable
{
    // Шкала качества: слева CRF 32, справа CRF 14.
    private const int WorstQuality = 32;
    private const int DefaultKbps = 6000;
    private const string OwnBitrate = "own";

    // С какой доли фильма брать кадр для списка: в начале часто темно.
    private const double PosterPlace = 0.38;

    private static readonly int[] Bitrates = [1000, 2000, 3000, 5000, 8000, 12000, 20000, 40000];

    internal static readonly string[] VideoExtensions =
    [
        ".mkv", ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".webm", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".vob", ".flv",
        ".f4v", ".3gp", ".3g2", ".ogv", ".asf", ".divx", ".dv", ".mxf", ".rm", ".rmvb",
    ];

    internal static readonly HashSet<string> MediaExtensions = new(
        [
            .. VideoExtensions, ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".ac3", ".dts", ".mka",
            ".aif", ".aiff", ".ape", ".wv",
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Дорожку субтитров просят открыть в редакторе.</summary>
    public event Action<MediaInfo, MediaTrack>? TrackOpened;

    private readonly AppServices _app;
    private readonly QueueViewModel _queue;
    private ConversionSettings _common = new();
    private FileViewModel? _selected;
    private int _reading;
    private readonly SubtitleLoader _loader;

    public ConverterViewModel(AppServices app, QueueViewModel queue)
    {
        _app = app;
        _queue = queue;
        _loader = new SubtitleLoader(app);
        Player = new PlayerViewModel(app);
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PlayerViewModel.Position) or nameof(PlayerViewModel.IsPlaying))
            {
                OnPropertyChanged(nameof(ShowsPoster));
            }
        };

        Preset = new Picker([new Choice(null, Strings.PresetOwn)], null, UsePreset);
        Preset.Choices.Add(new Choice(BuiltInPresets.Tv, Strings.PresetTv));
        Preset.Choices.Add(new Choice(BuiltInPresets.Phone, Strings.PresetPhone));
        Preset.Choices.Add(new Choice(BuiltInPresets.Archive, Strings.PresetArchive));
        Preset.Choices.Add(new Choice(BuiltInPresets.Web, Strings.PresetWeb));
        Preset.Choices.Add(new Choice(BuiltInPresets.Mp3, Strings.PresetMp3));
        foreach (var preset in _app.Presets.Load())
        {
            Preset.Choices.Add(new Choice(preset.Settings, preset.Name));
        }

        Scope = new Picker([new(false, Strings.ScopeAll), new(true, Strings.ScopeOne)], false, own =>
        {
            Selected!.Own = own is true ? Current : null;
            Forget(Selected);
            Refresh();
        });
        Format = new Picker(
            Enum.GetValues<Container>().Select(c => new Choice(c, Texts.Name(c))),
            Container.Mp4,
            v => Change(s => s with { Container = (Container)v! }));
        Mode = new Picker(
            [
                new(ConversionMode.Lossless, Strings.ModeLossless), new(ConversionMode.Fast, Strings.ModeFast),
                new(ConversionMode.Balanced, Strings.ModeBalanced), new(ConversionMode.Best, Strings.ModeBest),
            ],
            ConversionMode.Balanced,
            v => Change(s => s with { Mode = (ConversionMode)v! }));
        Tab = new Picker(
            [
                new(ConverterTab.Video, Strings.KindVideo), new(ConverterTab.Audio, Strings.KindAudio),
                new(ConverterTab.Subtitles, Strings.KindSubtitles),
            ],
            ConverterTab.Video,
            _ =>
            {
                OnPropertyChanged(nameof(IsVideoTab));
                OnPropertyChanged(nameof(IsAudioTab));
                OnPropertyChanged(nameof(IsSubtitlesTab));
            });

        VideoCodec = new Picker(
            [
                new(null, Strings.CopyIfPossible), new(Core.Conversion.VideoCodec.H264, "H.264"),
                new(Core.Conversion.VideoCodec.H265, "H.265 (HEVC)"), new(Core.Conversion.VideoCodec.Av1, "AV1"),
                new(Core.Conversion.VideoCodec.Vp9, "VP9"),
                .. new[]
                {
                    Core.Conversion.VideoCodec.Mpeg4, Core.Conversion.VideoCodec.Mpeg2, Core.Conversion.VideoCodec.Wmv,
                    Core.Conversion.VideoCodec.Theora, Core.Conversion.VideoCodec.ProRes,
                }.Select(c => new Choice(c, Texts.Name(c))),
            ],
            null,
            v => Change(s => s with { VideoCodec = (VideoCodec?)v }));
        Device = new Picker([new Choice(null, Strings.Auto)], null, v => Change(s => s with { Device = (VideoDevice?)v }));
        Bitrate = new Picker(
            [
                new(null, Strings.BitrateByQuality), .. Bitrates.Select(k => new Choice(k, Texts.Rate(k))),
                new(OwnBitrate, Strings.BitrateOwn),
            ],
            null,
            v => _ = ChooseBitrateAsync(v));
        FrameSize = new Picker(
            [
                new(null, Strings.AsSource), new(2160, "3840×2160"), new(1080, "1920×1080"), new(720, "1280×720"),
                new(480, "854×480"),
            ],
            null,
            v => Change(s => s with { MaxHeight = (int?)v }));
        FrameRate = new Picker(
            [new(null, Strings.AsSource), new(60.0, "60"), new(30.0, "30"), new(25.0, "25"), new(24.0, "24")],
            null,
            v => Change(s => s with { FrameRate = (double?)v }));
        AudioCodec = new Picker(
            [new(null, Strings.CopyIfPossible), .. Enum.GetValues<AudioCodec>().Select(c => new Choice(c, Texts.Name(c)))],
            null,
            v => Change(s => s with { AudioCodec = (AudioCodec?)v }));
        AudioBitrate = new Picker(
            new[] { 128, 192, 256, 320 }.Select(k => new Choice(k, Texts.Rate(k))),
            192,
            v => Change(s => s with { AudioKbps = (int)v! }));
        Channels = new Picker(
            [new(null, Strings.AsSource), new(2, Strings.Stereo), new(6, "5.1")],
            null,
            v => Change(s => s with { Channels = (int?)v }));
        Subtitles = new Picker(
            [
                new(SubtitleHandling.Keep, Strings.SubtitlesKeep), new(SubtitleHandling.Burn, Strings.SubtitlesBurn),
                new(SubtitleHandling.SideFile, Strings.SubtitlesSide), new(SubtitleHandling.Remove, Strings.SubtitlesRemove),
            ],
            SubtitleHandling.Keep,
            v => Change(s => s with { Subtitles = (SubtitleHandling)v! }));

        Files.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasFiles));
        _app.DevicesChanged += () =>
        {
            ShowDevices();
            Refresh();
        };
        ShowDevices();
        ShowFolder();
        Refresh();
    }

    public ObservableCollection<FileViewModel> Files { get; } = [];
    public bool HasFiles => Files.Count > 0;

    public Picker Preset { get; }
    public Picker Scope { get; }
    public Picker Format { get; }
    public Picker Mode { get; }
    public Picker Tab { get; }
    public Picker VideoCodec { get; }
    public Picker Device { get; }
    public Picker Bitrate { get; }
    public Picker FrameSize { get; }
    public Picker FrameRate { get; }
    public Picker AudioCodec { get; }
    public Picker AudioBitrate { get; }
    public Picker Channels { get; }
    public Picker Subtitles { get; }

    public bool IsVideoTab => Tab.Value is ConverterTab.Video;
    public bool IsAudioTab => Tab.Value is ConverterTab.Audio;
    public bool IsSubtitlesTab => Tab.Value is ConverterTab.Subtitles;

    public FileViewModel? Selected
    {
        get => _selected;
        set
        {
            // null приходит от списка, когда он перестраивается.
            if (value == _selected || (value is null && HasFiles))
            {
                return;
            }

            if (_selected is not null)
            {
                _selected.Position = Player.Position;
            }

            _selected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPicture));
            Refresh();
            OpenVideo();
        }
    }

    /// <summary>Настройки, которые сейчас видны в правой панели.</summary>
    private ConversionSettings Current => Selected?.Own ?? _common;

    public PlayerViewModel Player { get; }

    /// <summary>Кадр из фильма, пока просмотр не начали.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPoster))]
    public partial Bitmap? Poster { get; private set; }

    public bool ShowsPoster => Poster is not null && Player is { IsPlaying: false, Position: 0 };

    public bool HasPicture => Selected?.Video is not null;

    [ObservableProperty]
    public partial string DropText { get; private set; } = Strings.DropHere;

    [ObservableProperty]
    public partial string Say { get; private set; } = "";

    [ObservableProperty]
    public partial Tone SayTone { get; private set; }

    [ObservableProperty]
    public partial IconKind SayIcon { get; private set; }

    [ObservableProperty]
    public partial bool OffersMkv { get; private set; }

    /// <summary>Подпись второй кнопки рядом с ошибкой; null — кнопки нет.</summary>
    [ObservableProperty]
    public partial string? OfferText { get; private set; }

    [ObservableProperty]
    public partial string ResultHeader { get; private set; } = "";

    [ObservableProperty]
    public partial string FormatHint { get; private set; } = "";

    [ObservableProperty]
    public partial string ModeHint { get; private set; } = "";

    [ObservableProperty]
    public partial string QualityText { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanSetQuality { get; private set; }

    [ObservableProperty]
    public partial string? VideoHint { get; private set; }

    [ObservableProperty]
    public partial string SubtitlesHint { get; private set; } = "";

    [ObservableProperty]
    public partial string FolderText { get; private set; } = "";

    [ObservableProperty]
    public partial string TotalText { get; private set; } = "";

    [ObservableProperty]
    public partial string TotalSizes { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToQueueCommand))]
    public partial bool CanQueue { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool CanStart { get; private set; }

    public double Quality
    {
        get => WorstQuality - Current.Quality;
        set
        {
            var quality = WorstQuality - (int)Math.Round(value);
            if (quality != Current.Quality && Selected is not null)
            {
                Change(s => s with { Quality = quality });
            }
        }
    }

    /// <summary>Добавляет файлы и все видео из папок. Порядок сохраняется.</summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        _reading++;
        DropText = Strings.Reading;
        try
        {
            var files = await Task.Run(() => paths.SelectMany(p => Directory.Exists(p) ? MediaIn(p) : [p]).ToList());
            if (files.Count == 0)
            {
                _app.Show(Strings.FolderEmpty);
                return;
            }

            using var slots = new SemaphoreSlim(4);
            var reading = files.Select(async path =>
            {
                await slots.WaitAsync();
                try
                {
                    return await _app.Reader.ReadAsync(path);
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

            FileViewModel? first = null;
            var broken = new List<string>();
            for (var i = 0; i < files.Count; i++)
            {
                if (await reading[i] is { } media)
                {
                    var file = new FileViewModel(media, this);
                    Plan(file, 0);
                    Files.Add(file);
                    first ??= file;
                }
                else
                {
                    broken.Add(Path.GetFileName(files[i]));
                }
            }

            if (first is not null)
            {
                Selected = first;
                Refresh();
                _ = LoadImagesAsync();
            }

            if (broken.Count > 0)
            {
                var names = broken.Count == 1 ? broken[0] : Texts.Fill(Strings.ExistsMore, broken[0], broken.Count - 1);
                _app.Show(Texts.Fill(Strings.CannotRead, names));
            }
            else if (paths.Any(Directory.Exists))
            {
                _app.Show(Texts.Fill(Strings.FolderAdded, files.Count));
            }
        }
        finally
        {
            if (--_reading == 0)
            {
                DropText = Strings.DropHere;
            }
        }
    }

    private static IEnumerable<string> MediaIn(string folder) => Directory
        .EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
        .Where(f => MediaExtensions.Contains(Path.GetExtension(f)))
        .Order(StringComparer.CurrentCultureIgnoreCase);

    [RelayCommand]
    private async Task AddFiles()
    {
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.AddFiles,
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(Strings.FilterVideo) { Patterns = [.. MediaExtensions.Select(e => "*" + e)] },
                new FilePickerFileType(Strings.FilterAll) { Patterns = ["*"] },
            ],
        });
        if (files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() is { Count: > 0 } paths)
        {
            await AddAsync(paths);
        }
    }

    [RelayCommand]
    private async Task AddFolder()
    {
        if (await PickFolderAsync(Strings.AddFolder) is { } folder)
        {
            await AddAsync([folder]);
        }
    }

    [RelayCommand]
    private void Remove()
    {
        if (Selected is not { } file)
        {
            return;
        }

        var index = Files.IndexOf(file);
        Files.RemoveAt(index);
        Selected = HasFiles ? Files[Math.Min(index, Files.Count - 1)] : null;
        Refresh();
        _app.Show(Texts.Fill(Strings.FileRemoved, file.Name), Strings.Undo, () =>
        {
            Files.Insert(Math.Min(index, Files.Count), file);
            Selected = file;
            Refresh();
        });
    }

    [RelayCommand]
    private void Clear()
    {
        var old = Files.ToList();
        Files.Clear();
        Selected = null;
        Refresh();
        _app.Show(Strings.ListCleared, Strings.Undo, () =>
        {
            foreach (var file in old)
            {
                Files.Add(file);
            }

            Selected ??= old[0];
            Refresh();
        });
    }

    [RelayCommand]
    private async Task SavePreset()
    {
        var dialog = new DialogViewModel(Strings.PresetSaveTitle)
        {
            InputLabel = Strings.PresetName,
            Input = Strings.PresetDefaultName,
        };
        dialog.With("cancel", Strings.Cancel);
        dialog.With("ok", Strings.Save, isPrimary: true, () => string.IsNullOrWhiteSpace(dialog.Input) ? Strings.PresetName : null);
        if (await _app.AskAsync(dialog) != "ok")
        {
            return;
        }

        var preset = new Preset(dialog.Input.Trim(), Current);
        try
        {
            _app.Presets.Save(preset);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _app.Show(Texts.Fill(Strings.CannotSave, e.Message));
            return;
        }

        if (Preset.Choices.FirstOrDefault(c => c.Text == preset.Name) is { } same)
        {
            Preset.Choices.Remove(same);
        }

        Preset.Choices.Add(new Choice(preset.Settings, preset.Name));
        Preset.Show(preset.Settings);
        _app.Show(Texts.Fill(Strings.PresetSaved, preset.Name));
    }

    [RelayCommand]
    private void UseMkv() => Change(s => s with { Container = Container.Mkv });

    /// <summary>Вторая кнопка рядом с ошибкой: «Кодек „Авто“» или «Перекодировать».</summary>
    [RelayCommand]
    private void UseOffer()
    {
        if (Selected!.Plan.Tracks.Any(t => t.Note == PlanNote.CodecNotAllowed))
        {
            Change(s => s with { VideoCodec = null });
            return;
        }

        foreach (var track in Selected.Tracks)
        {
            track.ForgetCopy();
        }

        Change(s => s.Mode == ConversionMode.Lossless ? s with { Mode = ConversionMode.Balanced } : s);
    }

    [RelayCommand]
    private void ChooseDefault(TrackViewModel track) => Selected!.ChooseDefault(track);

    [RelayCommand]
    private void OpenEditor(TrackViewModel track) => TrackOpened?.Invoke(Selected!.Media, track.Source);

    [RelayCommand]
    private async Task ChangeFolder()
    {
        var folders = new[] { _app.Settings.OutputFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) }
            .Where(f => !string.IsNullOrEmpty(f)).Distinct();
        var dialog = new DialogViewModel(Strings.OutputFolder)
        {
            Options = new Picker(
                [new Choice(null, Strings.NextToSource), .. folders.Select(f => new Choice(f, f!))],
                _app.Settings.OutputFolder),
        };
        dialog.With("other", Strings.OtherFolder).With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true);
        var folder = await _app.AskAsync(dialog) switch
        {
            "ok" => (string?)dialog.Options.Value,
            "other" => await PickFolderAsync(Strings.OutputFolder) ?? _app.Settings.OutputFolder,
            _ => _app.Settings.OutputFolder,
        };
        if (folder != _app.Settings.OutputFolder)
        {
            _app.Settings.OutputFolder = folder;
            _app.SaveSettings();
            ShowFolder();
        }
    }

    [RelayCommand(CanExecute = nameof(CanQueue))]
    private async Task AddToQueue()
    {
        if (await EnqueueAsync() is { Count: > 0 } added)
        {
            _app.Show(
                Texts.Fill(Strings.QueuedCount, added.Count, Texts.Files(added.Count)),
                Strings.OpenQueue,
                () => _app.GoTo(Section.Queue));
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        if (await EnqueueAsync() is not { } added)
        {
            return;
        }

        _queue.ShowAll(added.FirstOrDefault());
        _app.GoTo(Section.Queue);
        _app.Queue.Start();
    }

    /// <returns>Добавленные задачи; null, если пользователь передумал.</returns>
    private async Task<List<QueueItem>?> EnqueueAsync()
    {
        // До конца проверки видеокарт планы рассчитаны на процессор.
        await _app.Checked;

        var files = Files.Where(f => !f.IsQueued && f.Plan.CanStart).ToList();
        var names = _app.NamesForQueue(Files.SelectMany(f => f.Media.Files));
        string Wanted(FileViewModel file) =>
            OutputNames.Wanted(file.Media.Path, _app.Settings.OutputFolder, ContainerRules.Extension(file.Plan.Container));

        var rule = _app.Settings.IfExists;
        var skipped = new List<FileViewModel>();
        var existing = files.Where(f => names.WouldReplace(Wanted(f))).ToList();
        if (rule == ExistingFile.Ask && existing.Count > 0)
        {
            switch (await _app.AskAboutExistingAsync(Path.GetFileName(Wanted(existing[0])), existing.Count))
            {
                case null:
                    return null;
                case "skip":
                    skipped = existing;
                    break;
                case "replace":
                    rule = ExistingFile.Replace;
                    break;
            }
        }

        var replace = rule == ExistingFile.Replace;
        var ready = files.Except(skipped).Where(Files.Contains)
            .Select(f => (File: f, Path: names.Take(Wanted(f), replace, p => f.Plan.SubtitleFilesFor(p).Select(s => s.Path)))).ToList();
        if (!await CheckSpaceAsync(ready))
        {
            return null;
        }

        var added = new List<QueueItem>();
        foreach (var (file, path) in ready)
        {
            var item = _app.Queue.Add(file.Plan, path, replace);
            _queue.SetImage(item, file.Image);
            file.IsQueued = true;
            added.Add(item);
        }

        Refresh();
        return added;
    }

    /// <summary>Предупреждает, если готовые файлы не поместятся на диск: лучше узнать об этом до многочасовой работы.</summary>
    /// <returns>false, если пользователь передумал.</returns>
    private async Task<bool> CheckSpaceAsync(IReadOnlyList<(FileViewModel File, string Path)> ready)
    {
        foreach (var group in ready.GroupBy(r => Path.GetDirectoryName(r.Path)!)
            .Select(g => (Drive: _app.FindSpace(g.Key), Files: g.ToList()))
            .Where(g => g.Drive is not null)
            .GroupBy(g => g.Drive!.Name, g => g))
        {
            var drive = group.First().Drive!;
            var files = group.SelectMany(g => g.Files).ToList();
            var total = files.Sum(f => f.File.Estimate.Size);
            var large = files.FirstOrDefault(f => f.File.Estimate.Size > drive.LargestFile);
            var text = large.File is not null
                ? Texts.Fill(Strings.SpaceFat32, drive.Name, large.File.Name, Texts.Size(large.File.Estimate.Size))
                : total > drive.Free ? Texts.Fill(Strings.SpaceShort, drive.Name, Texts.Size(drive.Free), Texts.Size(total)) : null;
            if (text is not null && await _app.AskAsync(new DialogViewModel(Strings.SpaceTitle) { Message = text }
                .With("go", Strings.SpaceAnyway).With("cancel", Strings.Cancel, isPrimary: true)) != "go")
            {
                return false;
            }
        }

        return true;
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await _app.Storage!.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    private async Task ChooseBitrateAsync(object? value)
    {
        if (value is not OwnBitrate)
        {
            Change(s => s with { VideoKbps = (int?)value });
            return;
        }

        var dialog = new DialogViewModel(Strings.BitrateTitle)
        {
            InputLabel = Strings.BitrateLabel,
            Input = (Current.VideoKbps ?? DefaultKbps).ToString(CultureInfo.CurrentCulture),
            Hint = Strings.BitrateHint,
        };
        int? kbps = null;
        dialog.With("cancel", Strings.Cancel).With("ok", Strings.Apply, isPrimary: true, () =>
        {
            kbps = int.TryParse(dialog.Input.Replace(" ", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number is >= 100 and <= 200_000 ? number : null;
            return kbps is null ? Strings.BitrateRange : null;
        });
        if (await _app.AskAsync(dialog) == "ok")
        {
            Change(s => s with { VideoKbps = kbps });
        }
        else
        {
            Refresh();
        }
    }

    private void UsePreset(object? value)
    {
        if (value is ConversionSettings settings)
        {
            Change(_ => settings, isPreset: true);
        }
    }

    /// <summary>Меняет общие настройки или настройки выбранного файла и пересчитывает планы.</summary>
    private void Change(Func<ConversionSettings, ConversionSettings> change, bool isPreset = false)
    {
        var settings = change(Current);
        if (Selected?.Own is not null)
        {
            Selected.Own = settings;
            Forget(Selected);
        }
        else
        {
            _common = settings;
            foreach (var file in Files.Where(f => f.Own is null))
            {
                Forget(file);
            }
        }

        if (!isPreset)
        {
            Preset.Show(null);
        }

        Refresh();
    }

    // Настройки поменялись, значит, файл можно поставить в очередь ещё раз.
    private static void Forget(FileViewModel file) => file.IsQueued = false;

    public void OnTracksChanged(FileViewModel file)
    {
        Forget(file);
        Refresh();
    }

    private void Plan(FileViewModel file, int turn) => file.Update(
        new ConversionPlanner(_app.Encoders, _app.Settings.PreferredCard),
        _app.Estimator,
        file.Own ?? _common,
        turn);

    private void Refresh()
    {
        var turn = 0;
        foreach (var file in Files)
        {
            Plan(file, turn);
            turn += file.WillEncodeVideo ? 1 : 0;
        }

        ShowSettings();
        ShowPlan();
        ShowTotal();
        Player.Listen(Selected?.Heard);
    }

    private void ShowSettings()
    {
        var s = Current;
        var isLossless = s.Mode == ConversionMode.Lossless;
        var isAudioOnly = ContainerRules.IsAudioOnly(s.Container);
        var noVideo = isLossless || isAudioOnly;
        var encodes = Files.Any(f => (f.Own ?? _common) == s && f.WillEncodeVideo);

        Scope.Show(Selected?.Own is not null);
        Format.Show(s.Container);
        FormatHint = Texts.Hint(s.Container);
        Mode.Show(s.Mode);
        ModeHint = s.Mode switch
        {
            ConversionMode.Lossless => Strings.ModeLosslessHint,
            ConversionMode.Fast => Strings.ModeFastHint,
            ConversionMode.Balanced => Strings.ModeBalancedHint,
            _ => Strings.ModeBestHint,
        };

        VideoCodec.Show(s.VideoCodec);
        VideoCodec.IsEnabled = !noVideo;
        Device.Show(s.Device);
        Device.IsEnabled = !noVideo && encodes;

        foreach (var old in Bitrate.Choices.Where(c => c.Value is int k && !Bitrates.Contains(k) && k != s.VideoKbps).ToList())
        {
            Bitrate.Choices.Remove(old);
        }

        if (s.VideoKbps is { } own && Bitrate.Choices.All(c => !Equals(c.Value, own)))
        {
            Bitrate.Choices.Insert(1, new Choice(own, Texts.Rate(own)));
        }

        Bitrate.Show(s.VideoKbps);
        Bitrate.IsEnabled = !noVideo;
        FrameSize.Show(s.MaxHeight);
        FrameSize.IsEnabled = !noVideo;
        FrameRate.Show(s.FrameRate);
        FrameRate.IsEnabled = !noVideo;

        CanSetQuality = !noVideo && encodes && s.VideoKbps is null;
        QualityText = s.VideoKbps is not null ? Strings.QualityByBitrate : $"{QualityName(s.Quality)}, CRF {s.Quality}";
        OnPropertyChanged(nameof(Quality));
        VideoHint = isAudioOnly ? Strings.NoVideoHint
            : encodes || !HasFiles ? null
            : s.VideoKbps is not null ? Strings.CopiedByBitrateHint
            : Strings.CopiedHint;

        AudioCodec.Show(s.AudioCodec);
        AudioCodec.IsEnabled = !noVideo;
        AudioBitrate.Show(s.AudioKbps);
        // GIF хранит только картинку, а звук без потерь битрейта не имеет.
        AudioBitrate.IsEnabled = !isLossless && !ContainerRules.IsLossless(ContainerRules.DefaultAudio(s.Container)) && s.Container != Container.Gif;
        Channels.Show(s.Channels);
        Channels.IsEnabled = !isLossless;
        Subtitles.Show(s.Subtitles);
        Subtitles.IsEnabled = !isLossless;
        SubtitlesHint = s.Subtitles == SubtitleHandling.Burn && !isLossless ? Strings.SubtitlesBurnHint : Strings.SubtitlesHint;
    }

    private static string QualityName(int quality) => quality switch
    {
        <= 18 => Strings.QualityHigh,
        <= 23 => Strings.QualityGood,
        <= 27 => Strings.QualityEconomy,
        _ => Strings.QualitySmall,
    };

    /// <summary>Строка под кадром: что будет с видео или почему файл не сделать.</summary>
    private void ShowPlan()
    {
        if (Selected is not { } file)
        {
            return;
        }

        var container = Texts.Name(file.Plan.Container);
        var length = Texts.Length(file.Estimate.Time);
        var video = file.Plan.Tracks.FirstOrDefault(t => t.Source.Kind == TrackKind.Video);
        ResultHeader = Texts.Fill(Strings.InResult, container);

        var problem = file.Plan.Tracks.FirstOrDefault(t => t.Decision == TrackDecision.Impossible);
        OffersMkv = problem is not null && file.Plan.Container != Container.Mkv;
        OfferText = problem?.Note switch
        {
            null => null,
            PlanNote.CodecNotAllowed => Strings.CodecAuto,
            _ => Strings.EncodeTrack,
        };

        if (problem is not null)
        {
            (SayTone, SayIcon) = (Tone.Bad, IconKind.Stopped);
            Say = problem.Note == PlanNote.CodecNotAllowed
                ? Texts.Fill(Strings.SayCodecNotAllowed, file.WantedCodec, container)
                : Texts.Fill(Strings.SayNeedsEncoding, Texts.Codec(problem.Source.Codec), container);
        }
        else if (!file.Plan.CanStart)
        {
            (SayTone, SayIcon, Say) = (Tone.Bad, IconKind.Stopped, Strings.SayNothing);
        }
        else if (video?.Plan is EncodeVideo encode)
        {
            var (from, to) = (Texts.Codec(video.Source.Codec), Texts.Name(encode.Codec));
            var device = encode.Device == VideoDevice.Cpu
                ? Strings.ProcessorWorks
                : _app.Hardware.Cards.GetValueOrDefault(encode.Device, Texts.Name(encode.Device));
            (SayTone, SayIcon) = (Tone.Warn, FileViewModel.DeviceIcon(encode.Device));
            Say = Texts.Fill(Strings.SayEncoded, from == to ? to : $"{from} → {to}", device, length);
        }
        else if (video?.Plan is CopyTrack)
        {
            (SayTone, SayIcon, Say) = (Tone.Good, IconKind.Bolt, Texts.Fill(Strings.SayCopied, length));
        }
        else
        {
            (SayTone, SayIcon) = (Tone.Good, IconKind.Audio);
            Say = Texts.Fill(
                ContainerRules.IsAudioOnly(file.Plan.Container) || video is null ? Strings.SayAudioOnly : Strings.SayNoVideo,
                length);
        }
    }

    private void ShowTotal()
    {
        var left = Files.Where(f => !f.IsQueued).ToList();
        TotalText = !HasFiles ? "" : left.Count == 0 ? Strings.AllQueued : Texts.Fill(
            Strings.FilesTotal,
            left.Count,
            Texts.Files(left.Count),
            Texts.Length(TimeSpan.FromSeconds(left.Sum(f => f.Estimate.Time.TotalSeconds))));
        TotalSizes = left.Count == 0 ? "" : $", {Texts.Size(left.Sum(f => f.Media.Size))} → {Texts.Size(left.Sum(f => f.Estimate.Size))}";

        var canStart = Files.All(f => f.Plan.CanStart);
        CanQueue = left.Count > 0 && canStart;
        CanStart = HasFiles && canStart;
    }

    private void ShowDevices()
    {
        var wanted = new List<Choice> { Device.Find(null) };
        foreach (var card in new[] { VideoDevice.Nvidia, VideoDevice.Amd, VideoDevice.Intel }.Where(_app.Found.IsPresent))
        {
            var isOn = _app.Settings.For(card).IsOn;
            var name = _app.Hardware.Cards.GetValueOrDefault(card, Texts.Name(card));
            wanted.Add(new Choice(card, isOn ? name : $"{name} ({Strings.LimitOff})") { IsEnabled = isOn });
        }

        wanted.Add(new Choice(VideoDevice.Cpu, Strings.Processor));
        while (Device.Choices.Count > 1)
        {
            Device.Choices.RemoveAt(1);
        }

        foreach (var choice in wanted.Skip(1))
        {
            Device.Choices.Add(choice);
        }
    }

    public void ShowFolder() => FolderText = _app.Settings.OutputFolder ?? Strings.NextToSource;

    private async Task LoadImagesAsync()
    {
        foreach (var file in Files.Where(f => f.Image is null).ToList())
        {
            file.Image = await _app.FrameAsync(file.Media, file.Duration * PosterPlace, 320);
            _queue.OfferImage(file.Media, file.Image);
            if (file == Selected && Poster is null)
            {
                Poster = file.Image;
            }
        }
    }

    /// <summary>Открывает выбранный файл в плеере на том месте, где его оставили.</summary>
    private async void OpenVideo()
    {
        Poster = Selected?.Image;
        if (Selected is not { } file)
        {
            Player.Open(null);
            return;
        }

        Player.Open(file.Media, file.Position);
        Player.Listen(file.Heard);
        try
        {
            // У записей из браузера длина в файле не указана.
            var media = await _app.Reader.WithDurationAsync(file.Media);
            if (media.Duration != file.Media.Duration && file == Selected)
            {
                Player.Open(media, file.Position);
                Player.Listen(file.Heard);
            }
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            // Без длины видео всё равно можно преобразовать.
        }

        if (file.Video is not null && file == Selected
            && await _app.FrameAsync(file.Media, file.Duration * PosterPlace, 1280) is { } frame && file == Selected)
        {
            Poster = frame;
        }
    }

    public void Dispose() => Player.Dispose();
}
