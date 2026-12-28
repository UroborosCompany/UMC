// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Montages;
using Container = UMC.Core.Conversion.Container;

namespace UMC.App.ViewModels;

public enum MontageTab
{
    Cut,
    Effects,
    Whole,
}

/// <summary>Монтаж: обрезать одно видео или склеить несколько.</summary>
public sealed partial class MontageViewModel : ObservableObject, IDisposable
{
    /// <summary>Короче этого кусок сделать нельзя, секунд.</summary>
    private const double Shortest = 0.2;

    // Шкала качества та же, что в конвертере: слева CRF 32, справа CRF 14.
    private const int WorstQuality = 32;

    private readonly AppServices _app;
    private readonly QueueViewModel _queue;
    private readonly List<State> _undo = [];
    private readonly List<State> _redo = [];
    private Montage _montage = Montage.Empty;
    private MontageSettings _settings = new();
    private IReadOnlyList<ConversionPlan> _plans = [];
    private (Montage Montage, MontageFormat Format, bool IsCompared) _shown = (Montage.Empty, default, false);
    private string? _lastChange;
    private State? _beforeDrag;
    private int? _item;
    private bool _isQueued;
    private ExactReason _reason;

    public MontageViewModel(AppServices app, QueueViewModel queue)
    {
        _app = app;
        _queue = queue;
        Player = new PlayerViewModel(app);
        ClipPlayer = new PlayerViewModel(app);
        Files = new ClipFiles(app);
        Timeline = new TimelineViewModel(Player);
        Player.Moved += Timeline.Follow;
        CreateMenu();
        Files.Changed += () =>
        {
            ShowPlan();
            Timeline.Refresh();
            // Волна и ключевые кадры дочитываются потом: без этого уровень звука
            // остался бы пустым до следующего выбора куска.
            ShowSoundLevel();
        };

        Tab = new Picker(
            [new(MontageTab.Cut, Strings.MontageTabCut), new(MontageTab.Effects, Strings.MontageTabEffects), new(MontageTab.Whole, Strings.MontageTabWhole)],
            MontageTab.Cut,
            _ => ShowTab());
        How = new Picker(
            [new(false, Strings.MontageCopy), new(true, Strings.MontageExact)],
            false,
            v => Set(s => s with { IsExact = (bool)v! }));
        Result = new Picker([new(false, Strings.MontageOneFile), new(true, Strings.MontageManyFiles)], false, _ => Set(s => s));
        Format = new Picker(
            new[] { Container.Mp4, Container.Mkv, Container.Mov, Container.WebM }.Select(c => new Choice(c, Texts.Name(c))),
            Container.Mp4,
            v => Set(s => s with { Container = (Container)v! }));
        Lines = new Picker(
            [new(null, ""), new(2160, "4K"), new(1440, "1440p"), new(1080, "1080p"), new(720, "720p"), new(480, "480p")],
            null,
            _ => Set(s => s));
        Shape = new Picker(
            [new(null, Strings.MontageAsFirst), new(16 / 9.0, "16:9"), new(9 / 16.0, "9:16"), new(1.0, "1:1"), new(4 / 3.0, "4:3"), new(21 / 9.0, "21:9")],
            null,
            _ => Set(s => s));
        FrameRate = new Picker(
            [new(null, ""), .. new[] { 60.0, 50, 30, 25, 24 }.Select(r => new Choice(r, r.ToString(CultureInfo.CurrentCulture)))],
            null,
            v => Set(s => s with { FrameRate = (double?)v }));
        Audio = new Picker(
            [new(MontageAudio.All, Strings.MontageAudioAll), new(MontageAudio.Main, Strings.MontageAudioMain), new(MontageAudio.None, Strings.MontageAudioNone)],
            MontageAudio.All,
            v => Set(s => s with { Audio = (MontageAudio)v! }));
        Subtitles = new Picker(
            [new(true, Strings.MontageSubtitlesKeep), new(false, Strings.MontageSubtitlesDrop)],
            true,
            v => Set(s => s with { KeepSubtitles = (bool)v! }));
        CreateEffects();
        CreateColor();
        CreateMotion();
        CreateSound();
        CreateScopes();
        CreateInfo();
        CreatePreviews();
        CreateLayers();
        CreateProject();
        _app.DevicesChanged += Refresh;
        Refresh();
    }

    /// <param name="Selected">Номер выбранного куска главной дорожки.</param>
    /// <param name="Item">Выбранный кусок другой дорожки; тогда он важнее.</param>
    /// <param name="Position">Место в ролике в секундах.</param>
    private sealed record State(Montage Montage, int Selected, int? Item, double Position);

    public AppServices App => _app;
    public PlayerViewModel Player { get; }

    /// <summary>Второй монитор: в нём файл из списка, а не ролик. Посмотреть исходник, не ставя его на дорожку.</summary>
    public PlayerViewModel ClipPlayer { get; }

    /// <summary>Монитор клипа показан: файл открыт и включён расширенный режим.</summary>
    public bool IsClipMonitorSeen => IsExtended && ClipPlayer.HasMedia;

    /// <summary>Имя файла в мониторе клипа.</summary>
    [ObservableProperty]
    public partial string ClipName { get; set; } = "";
    public ClipFiles Files { get; }
    public TimelineViewModel Timeline { get; }

    public Picker Tab { get; }
    public Picker How { get; }
    public Picker Result { get; }
    public Picker Format { get; }
    public Picker Lines { get; }
    public Picker Shape { get; }
    public Picker FrameRate { get; }
    public Picker Audio { get; }
    public Picker Subtitles { get; }

    public bool IsCutTab => Tab.Value is MontageTab.Cut;
    public bool IsEffectsTab => Tab.Value is MontageTab.Effects;
    public bool IsWholeTab => Tab.Value is MontageTab.Whole;

    public bool HasClips => _montage.Clips.Count > 0;

    /// <summary>Ролик, который виден на дорожке. Если каждый кусок сохраняется отдельно, переходов между ними нет.</summary>
    public Montage Shown => _shown.Montage;

    /// <summary>Выбранный кусок главной дорожки.</summary>
    public int Selected { get; private set; }

    /// <summary>Кусок, который сейчас настраивают; null, если его нет или выбран текст.</summary>
    public MontageClip? Clip => Item is { } item ? item.Clip : HasClips ? _montage.Clips[Selected] : null;

    /// <summary>Видео копируется, и начать кусок можно только с ключевого кадра.</summary>
    public bool IsCopied { get; private set; }

    /// <summary>Несколько дорожек по кускам не разделить.</summary>
    public bool CanSeparate => HasSeveralClips && !_montage.IsLayered;

    private bool IsSeparate => Result.Value is true && !_montage.IsLayered;

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = Strings.MontageEmpty;

    [ObservableProperty]
    public partial string ClipTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string ClipInfo { get; private set; } = "";

    [ObservableProperty]
    public partial string StartText { get; private set; } = "";

    [ObservableProperty]
    public partial string EndText { get; private set; } = "";

    [ObservableProperty]
    public partial string HowHint { get; private set; } = "";

    [ObservableProperty]
    public partial string ResultHint { get; private set; } = "";

    /// <summary>Видны настройки нового видео: качество, размер, частота.</summary>
    [ObservableProperty]
    public partial bool IsEncoded { get; private set; }

    [ObservableProperty]
    public partial string QualityText { get; private set; } = "";

    [ObservableProperty]
    public partial string Say { get; private set; } = "";

    [ObservableProperty]
    public partial Tone SayTone { get; private set; }

    [ObservableProperty]
    public partial IconKind SayIcon { get; private set; }

    [ObservableProperty]
    public partial bool CanSnap { get; private set; }

    [ObservableProperty]
    public partial string TotalText { get; private set; } = "";

    public double Quality
    {
        get => WorstQuality - _settings.Quality;
        set
        {
            var quality = WorstQuality - (int)Math.Round(value);
            if (quality != _settings.Quality)
            {
                Set(s => s with { Quality = quality });
            }
        }
    }

    private bool CanMoveLeft => Item is null && Selected > 0;
    private bool CanMoveRight => Item is null && Selected < _montage.Clips.Count - 1;
    private bool CanUndo => _undo.Count > 0;
    private bool CanRedo => _redo.Count > 0;
    private bool CanStart => HasClips && _plans.All(p => p.CanStart);
    private bool CanQueue => CanStart && !_isQueued;

    /// <summary>Добавляет видео в конец ролика, каждое одним куском.</summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        EmptyText = Strings.Reading;
        try
        {
            var files = await Task.Run(() => paths.SelectMany(p => Directory.Exists(p) ? ConverterViewModel.MediaIn(p) : [p]).ToList());
            if (files.Count == 0)
            {
                _app.Show(Strings.FolderEmpty);
                return;
            }

            List<MontageClip> clips = [];
            List<string> broken = [];
            List<string> onlySound = [];
            List<string> withoutVideo = [];
            await foreach (var (path, media) in _app.ReadFilesAsync(files))
            {
                if (media is null)
                {
                    broken.Add(Path.GetFileName(path));
                }
                else if (!MontagePlanner.Accepts(media))
                {
                    (MontagePlanner.HasSound(media) ? onlySound : withoutVideo).Add(Path.GetFileName(path));
                    Keep(media);
                }
                else
                {
                    clips.Add(new MontageClip(media, TimeSpan.Zero, media.Duration!.Value));
                    Keep(media);
                }
            }

            ShowBin();
            if (clips.Count > 0 && (!IsExtended || !HasClips))
            {
                var first = _montage.Clips.Count;
                EditMain(m => m with { Clips = [.. m.Clips, .. clips] }, first, m => EdgeOf(m, first, isStart: true));
                if (first > 0)
                {
                    _app.Show(Texts.Fill(Strings.MontageAdded, Texts.Names([.. clips.Select(c => Path.GetFileName(c.Source.Path))])));
                }
            }

            if (broken.Count > 0)
            {
                _app.Show(Texts.Fill(Strings.CannotRead, Texts.Names(broken)));
            }

            if (withoutVideo.Count > 0)
            {
                _app.Show(Texts.Fill(IsExtended ? Strings.MontageNothingFits : Strings.MontageNoVideo, Texts.Names(withoutVideo)));
            }

            if (onlySound.Count > 0 && (!IsExtended || !HasClips))
            {
                _app.Show(IsExtended ? Strings.MontageVideoFirst : Texts.Fill(Strings.MontageSoundInPro, Texts.Names(onlySound)));
            }
        }
        finally
        {
            EmptyText = Strings.MontageEmpty;
        }
    }

    /// <summary>Ставит указатель и выбирает кусок главной дорожки под ним, если не выбрано что-то на другой дорожке.</summary>
    public void Seek(double seconds)
    {
        if (!HasClips)
        {
            return;
        }

        _playUntil = null;
        Player.Seek(Math.Clamp(seconds, 0, Player.Length));
        if (Item is null && Mark is null)
        {
            Select(At(Player.Position).Index);
        }

        Timeline.Show(Player.Position);
        ShowTiles();
    }

    public void Select(int index)
    {
        if ((index != Selected || _item is not null || _mark is not null) && index >= 0 && index < _montage.Clips.Count)
        {
            Selected = index;
            (_item, _mark) = (null, null);
            _lastChange = null;
            ShowClip();
            Timeline.Refresh();
            ShowTiles();
        }
    }

    /// <summary>Щёлкнули по переходу: открывает его настройки.</summary>
    public void OpenTransition(int index)
    {
        Select(index);
        Tab.Show(MontageTab.Effects);
        _isJointOpened = true;
        Part.Show(EffectsPart.Transition);
        ShowTab();
        ShowPart();
    }

    /// <summary>Меняет куски местами.</summary>
    /// <param name="to">Каким по счёту станет кусок.</param>
    public void Move(int from, int to)
    {
        to = Math.Clamp(to, 0, _montage.Clips.Count - 1);
        if (from != to)
        {
            EditMain(
                m =>
                {
                    var clips = m.Clips.ToList();
                    var clip = clips[from];
                    clips.RemoveAt(from);
                    clips.Insert(to, clip);
                    return m with { Clips = clips };
                },
                to,
                m => EdgeOf(m, to, isStart: true));
        }
    }

    public void StartDrag(int index)
    {
        if (IsLocked(0))
        {
            return;
        }

        Player.Pause();
        Selected = index;
        (_item, _mark) = (null, null);
        _beforeDrag = new State(_montage, Selected, null, Player.Position);
        Timeline.Hold();
    }

    /// <summary>Тянут край куска. Отмена потом вернёт всё одним шагом.</summary>
    /// <param name="by">На сколько секунд ролика край ушёл от прежнего места.</param>
    public void Drag(bool isStart, double by)
    {
        if (_beforeDrag is not { } before)
        {
            return;
        }

        if (before.Item is { } item)
        {
            _montage = TrimItem(before.Montage, item, isStart, by);
            Refresh(m => EdgeOf(m.Find(item)!, isStart));
            return;
        }

        var clip = before.Montage.Clips[Selected];
        var wanted = (isStart ? clip.Start : clip.End).TotalSeconds + (by * clip.Speed);
        if (isStart && IsCopied)
        {
            // Без потерь кусок всё равно начнётся с ключевого кадра, поэтому край к ним прилипает.
            var near = 8 / Timeline.PixelsPerSecond;
            var keys = Files.KeyframesBetween(clip.Source, wanted - near, wanted + near);
            wanted = keys.Count > 0 ? keys.MinBy(k => Math.Abs(k - wanted)) : wanted;
        }

        _montage = Trim(before.Montage, Selected, isStart, wanted);
        Refresh(m => EdgeOf(m, Selected, isStart));
    }

    public void EndDrag()
    {
        if (_beforeDrag is { } before)
        {
            _beforeDrag = null;
            if (_montage != before.Montage)
            {
                Remember(before);
            }

            Timeline.Drop();
            Refresh();
        }
    }

    /// <summary>Ввели время начала или конца.</summary>
    public void SetEdge(bool isStart, string text)
    {
        if (Clip is { } clip && Texts.ParseTime(text) is { } time && Texts.TimeCode(time) != (isStart ? StartText : EndText))
        {
            if (Item is { } item)
            {
                SetItemEdge(item.Id, isStart, (time - (isStart ? clip.Start : clip.End)).TotalSeconds / clip.Speed);
            }
            else
            {
                SetEdge(Selected, isStart, time.TotalSeconds);
            }
        }

        // Неверный текст заменяем настоящим временем.
        OnPropertyChanged(nameof(StartText));
        OnPropertyChanged(nameof(EndText));
    }

    public void Dispose()
    {
        _transitionTiles.Dispose();
        _styleTiles.Dispose();
        CloseProject();
        Files.Dispose();
        ClipPlayer.Dispose();
        Player.Dispose();
    }

    /// <summary>Открыть файл из списка в мониторе клипа.</summary>
    [RelayCommand]
    private void ShowSource(BinFile? file)
    {
        if (file is null)
        {
            return;
        }

        ClipName = file.Name;
        ClipPlayer.Open(file.Media);
        OnPropertyChanged(nameof(IsClipMonitorSeen));
    }

    [RelayCommand]
    private async Task AddFiles()
    {
        var extensions = IsExtended ? ConverterViewModel.MediaExtensions : (IEnumerable<string>)ConverterViewModel.VideoExtensions;
        if (await _app.PickFilesAsync(Strings.AddFiles, IsExtended ? Strings.FilterVideo : Strings.KindVideo, extensions) is { Count: > 0 } paths)
        {
            await AddAsync(paths);
        }
    }

    [RelayCommand(CanExecute = nameof(HasClips))]
    private void Cut()
    {
        if (Item is { } item && Player.Position > item.At.TotalSeconds && Player.Position < item.End.TotalSeconds)
        {
            CutItem(item);
            return;
        }

        var (index, time) = At(Player.Position);
        var clip = _montage.Clips[index];
        if (time - clip.Start < TimeSpan.FromSeconds(Shortest) || clip.End - time < TimeSpan.FromSeconds(Shortest))
        {
            _app.Show(Strings.MontageCannotCut);
            return;
        }

        EditMain(
            m => m with
            {
                Clips =
                [
                    .. m.Clips.Take(index), clip with { End = time, Transition = TransitionKind.Cut }, clip with { Start = time, Gap = TimeSpan.Zero, Note = "" },
                    .. m.Clips.Skip(index + 1),
                ],
            },
            index + 1,
            m => m.StartOf(index + 1).TotalSeconds);
    }

    [RelayCommand(CanExecute = nameof(HasClips))]
    private void Delete() => Delete(isClosed: !IsExtended || IsRipple);

    /// <summary>Удаляет кусок и сдвигает остальное на его место, даже если этот режим выключен.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void DeleteAndClose() => Delete(isClosed: true);

    private void Delete(bool isClosed)
    {
        if (Mark is not null)
        {
            RemoveMark();
            return;
        }

        if (Item is { } item)
        {
            EditItem(item.Id, m => m.Without(item.Id), select: null);
            return;
        }

        if (_montage.Clips.Count == 1 && _montage.Layers.Any(l => l.Items.Count > 0))
        {
            _app.Show(Strings.MontageLastClip);
            return;
        }

        var index = Selected;
        EditMain(
            m => m.Take(index, isClosed),
            index,
            m => m.Clips.Count == 0 ? 0 : EdgeOf(m, Math.Min(index, m.Clips.Count - 1), isStart: true));
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Return(_undo, _redo);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Return(_redo, _undo);

    /// <summary>Начать кусок там, где стоит указатель.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void StartHere() => EdgeHere(isStart: true);

    /// <summary>Закончить кусок там, где стоит указатель.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void EndHere() => EdgeHere(isStart: false);

    [RelayCommand(CanExecute = nameof(CanMoveLeft))]
    private void MoveLeft() => Move(Selected, Selected - 1);

    [RelayCommand(CanExecute = nameof(CanMoveRight))]
    private void MoveRight() => Move(Selected, Selected + 1);

    [RelayCommand(CanExecute = nameof(HasClips))]
    private void StepBack() => Step(-1);

    [RelayCommand(CanExecute = nameof(HasClips))]
    private void StepForward() => Step(1);

    /// <summary>Сразу сдвигает начала кусков к ключевым кадрам, чтобы увидеть, что получится.</summary>
    [RelayCommand]
    private void Snap() => EditMain(
        m => m with
        {
            Clips = [.. m.Clips.Select(c => Files.KeyframeBefore(c.Source, c.Start.TotalSeconds) is { } key ? c with { Start = TimeSpan.FromSeconds(key) } : c)],
        },
        Selected,
        m => EdgeOf(m, Selected, isStart: true));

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
        IReadOnlyList<QueueItem> added = [];
        if (!_isQueued)
        {
            if (await EnqueueAsync() is not { } items)
            {
                return;
            }

            added = items;
        }

        _queue.ShowAll(added.Count > 0 ? added[0] : null);
        _app.GoTo(Section.Queue);
        _app.Queue.Start();
    }

    private async Task<IReadOnlyList<QueueItem>?> EnqueueAsync()
    {
        // До конца проверки видеокарт планы рассчитаны на процессор.
        await _app.Checked;
        var jobs = new List<NewJob>();
        for (var i = 0; i < _plans.Count; i++)
        {
            var plan = _plans[i];
            var clip = plan.Montage!.Clips[0];
            var wanted = OutputNames.Wanted(NameOf(i), _app.Settings.OutputFolder, ContainerRules.Extension(plan.Container));
            var image = await _app.FrameAsync(clip.Source, clip.Start + ((clip.End - clip.Start) * 0.38), 320);
            jobs.Add(new NewJob(plan, wanted, Path.GetFileName(wanted), _app.Estimator.Estimate(plan).Size, image));
        }

        if (!await _queue.AddAsync(jobs, _montage.Files))
        {
            return null;
        }

        _isQueued = true;
        ShowCommands();
        return [.. jobs.Select(j => j.Item).OfType<QueueItem>()];
    }

    /// <summary>Имя будущего файла без расширения, рядом с первым видео.</summary>
    private string NameOf(int index)
    {
        // Запас на добавку к имени: Windows разрешает 255 знаков.
        const int LongestStem = 180;
        var source = _montage.Clips[0].Source.Path;
        var stem = Path.GetFileNameWithoutExtension(source);
        stem = stem.Length > LongestStem ? stem[..LongestStem] : stem;
        // OutputNames заменит расширение, поэтому точка в имени не должна им показаться.
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, $"{stem} – {(IsSeparate ? index + 1 : Strings.MontageSuffix)}.x");
    }

    private void Step(int by)
    {
        Player.Pause();
        Seek(Player.Position + (by / Math.Max(1, _shown.Format.Rate)));
    }

    private void EdgeHere(bool isStart)
    {
        if (Item is { } item)
        {
            SetItemEdge(item.Id, isStart, Player.Position - (isStart ? item.At : item.End).TotalSeconds);
            return;
        }

        var (index, time) = At(Player.Position);
        SetEdge(index, isStart, time.TotalSeconds);
    }

    private void SetEdge(int index, bool isStart, double seconds)
    {
        var clip = _montage.Clips[index];
        if (WithEdge(clip, isStart, seconds) != clip)
        {
            EditMain(m => Trim(m, index, isStart, seconds), index, m => EdgeOf(m, index, isStart), isSettled: true);
        }
    }

    private static MontageClip WithEdge(MontageClip clip, bool isStart, double seconds)
    {
        var length = clip.Source.Duration!.Value.TotalSeconds;
        return isStart
            ? clip with { Start = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, clip.End.TotalSeconds - Shortest))) }
            : clip with { End = seconds >= length - 0.001 ? clip.Source.Duration.Value : TimeSpan.FromSeconds(Math.Max(seconds, clip.Start.TotalSeconds + Shortest)) };
    }

    /// <summary>Место, где виден первый или последний кадр куска.</summary>
    private static double EdgeOf(Montage montage, int index, bool isStart) => isStart
        ? (montage.StartOf(index) + montage.Overlap(index - 1)).TotalSeconds
        : Math.Max(0, (montage.StartOf(index) + montage.Clips[index].Length - montage.Overlap(index)).TotalSeconds - 0.04);

    private (int Index, TimeSpan Time) At(double position)
    {
        // Место на стыке из-за округления не должно попасть в предыдущий кусок.
        const double Nudge = 0.0005;
        var (index, time) = Shown.At(TimeSpan.FromSeconds(position + Nudge));
        var clip = Shown.Clips[index];
        time -= TimeSpan.FromSeconds(Nudge * clip.Speed);
        return (index, time < clip.Start ? clip.Start : time);
    }

    /// <summary>Правка, которую можно отменить.</summary>
    /// <param name="position">Куда потом поставить указатель; null – оставить на месте.</param>
    /// <param name="key">Правки с одинаковым ключом подряд отменяются вместе: движение ползунка, набор текста.</param>
    private void Edit(Func<Montage, Montage> change, int select, Func<Montage, double>? position = null, string? key = null) =>
        Apply(change, select, _item, position, key);

    /// <param name="item">Какой кусок другой дорожки потом выбран; null – выбран кусок главной.</param>
    private void Apply(Func<Montage, Montage> change, int select, int? item, Func<Montage, double>? position = null, string? key = null)
    {
        var changed = change(_montage);
        if (changed == _montage)
        {
            return;
        }

        if (key is null || key != _lastChange)
        {
            Remember(new State(_montage, Selected, _item, Player.Position));
        }

        _lastChange = key;
        _montage = changed;
        _item = item is { } id && changed.Find(id) is not null ? id : null;
        Selected = Math.Clamp(select, 0, Math.Max(0, changed.Clips.Count - 1));
        Refresh(position);
        if (position is not null)
        {
            Timeline.Show(Player.Position);
        }
    }

    private void Remember(State before)
    {
        _undo.Add(before);
        _redo.Clear();
        _lastChange = null;
        _isQueued = false;
    }

    private void Return(List<State> from, List<State> to)
    {
        to.Add(new State(_montage, Selected, _item, Player.Position));
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        _lastChange = null;
        _isQueued = false;
        (_montage, Selected, _item) = (state.Montage, state.Selected, IsExtended ? state.Item : null);
        Refresh(_ => state.Position);
        Timeline.Show(Player.Position);
    }

    private void Set(Func<MontageSettings, MontageSettings> change)
    {
        _settings = change(_settings);
        _isQueued = false;
        Refresh();
    }

    private void Refresh() => Refresh(null);

    /// <summary>Пересчитывает планы и показывает всё заново.</summary>
    /// <param name="position">Куда поставить указатель; null – оставить на месте.</param>
    private void Refresh(Func<Montage, double>? position)
    {
        var planner = new MontagePlanner(_app.Encoders, _app.Settings.PreferredCard);
        IReadOnlyList<Montage> montages = !HasClips ? []
            : IsSeparate ? [.. _montage.Clips.Select(c => _montage with { Clips = [c with { Transition = TransitionKind.Cut }] })]
            : [_montage];
        List<ConversionPlan> plans = [];
        List<ExactReason> reasons = [];
        foreach (var montage in montages)
        {
            var settings = _settings with { Size = SizeOf(montage) };
            plans.Add(planner.Plan(montage, settings, plans.Count(p => !p.IsMontageCopied)));
            reasons.Add(planner.WhyExact(montage, settings with { IsExact = false }));
        }

        _plans = plans;
        _reason = reasons.Find(r => r != ExactReason.None);
        IsCopied = plans.Any(p => p.IsMontageCopied);
        IsEncoded = plans.Any(p => !p.IsMontageCopied);
        How.Show(HasClips ? !IsCopied : _settings.IsExact);
        How.Find(false).IsEnabled = !HasClips || reasons.Contains(ExactReason.None);
        HowHint = !HasClips || How.Find(false).IsEnabled
            ? (How.Value is true ? Strings.MontageExactHint : Strings.MontageCopyHint)
            : Texts.Fill(Strings.MontageCannotCopy, Reason());

        Preview(position);
        ShowBin();
        Files.Use(_montage, _bin);
        // Справа остаётся свободное место, чтобы было куда тащить.
        Timeline.Length = IsExtended && HasClips ? _montage.FullLength.TotalSeconds * 1.06 : Shown.Length.TotalSeconds;
        OnPropertyChanged(nameof(HasClips));
        ShowRows();
        MakeLight();
        ShowClip();
        ShowSettings();
        ShowPlan();
        ShowCommands();
        Timeline.Refresh();
        ShowTiles();
    }

    private string Reason() => _reason switch
    {
        ExactReason.Effects => Strings.MontageWhyEffects,
        ExactReason.Codec => Strings.MontageWhyCodec,
        ExactReason.FrameSize => Strings.MontageWhySize,
        ExactReason.FrameRate => Strings.MontageWhyRate,
        ExactReason.Picture => Strings.MontageWhyPicture,
        ExactReason.Audio => Strings.MontageWhyAudio,
        ExactReason.Layers => Strings.MontageWhyLayers,
        _ => Texts.Fill(Strings.MontageWhyFormat, Texts.Name(_settings.Container)),
    };

    /// <summary>Показывает ролик в плеере, если он изменился или нужно другое место.</summary>
    private void Preview(Func<Montage, double>? position)
    {
        var montage = IsSeparate ? _montage with { Clips = [.. _montage.Clips.Select(c => c with { Transition = TransitionKind.Cut })] } : _montage;
        var format = HasClips ? MontageFormat.Of(montage, _settings with { Size = SizeOf(montage) }) : default;
        var isSame = !_isStale && montage.LooksLike(_shown.Montage);
        var place = position?.Invoke(montage) ?? Player.Position;
        Player.MaxLines = ViewLines(montage);
        if (!isSame || format != _shown.Format || IsComparing != _shown.IsCompared)
        {
            _isStale = false;
            _shown = (montage, format, IsComparing);
            Player.Open(montage, format, Math.Min(place, montage.Length.TotalSeconds), IsComparing, UsesLight ? _light.Apply(montage) : null);
        }
        else
        {
            // Пометки и имена видны на дорожках, но не в плеере.
            _shown.Montage = montage;
            if (position is not null)
            {
                Player.Seek(place);
            }
        }

        ShowCompare();
    }

    /// <summary>Размер кадра по выбранным размеру и форме; null – как у первого куска.</summary>
    private FrameSize? SizeOf(Montage montage)
    {
        var (lines, shape) = ((int?)Lines.Value, (double?)Shape.Value);
        if (lines is null && shape is null)
        {
            return null;
        }

        var own = MontageFormat.Of(montage, _settings with { Size = null }).Size;
        var wide = Math.Max(own.Width, own.Height);
        var narrow = Math.Min(own.Width, own.Height);
        // Широкое кино 1920×800 – это тоже 1080p.
        double height = lines ?? Math.Max(narrow, wide * 9 / 16.0);
        var ratio = shape ?? (double)own.Width / own.Height;
        var longer = Math.Min(height * Math.Max(ratio, 1 / ratio), height * 16 / 9);
        var shorter = longer / Math.Max(ratio, 1 / ratio);
        var (first, second) = ((int)Math.Round(longer / 2) * 2, (int)Math.Round(shorter / 2) * 2);
        return ratio >= 1 ? new FrameSize(first, second) : new FrameSize(second, first);
    }

    private void ShowTab()
    {
        // Вкладка «Список эффектов» открывается стопкой эффектов, а не переходами:
        // переход показывается, только когда по стыку кусков щёлкнули.
        if (IsEffectsTab && IsTransitionPart && !_isJointOpened && Clip is not null)
        {
            Part.Show(EffectsPart.Picture);
        }

        OnPropertyChanged(nameof(IsCutTab));
        OnPropertyChanged(nameof(IsEffectsTab));
        OnPropertyChanged(nameof(IsWholeTab));
        ShowPanels();
        PreviewClip();
        ShowTiles();
    }

    private void ShowClip()
    {
        if (!HasClips)
        {
            return;
        }

        if (Clip is { } clip)
        {
            ClipTitle = Item is { } item ? _montage.LayerOf(item.Id)!.Name : Texts.Fill(Strings.MontageClipTitle, Selected + 1, _montage.Clips.Count);
            var video = clip.Source.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);
            ClipInfo = Texts.Join(
                Path.GetFileName(clip.Source.Path),
                video is { Width: { } width, Height: { } height } ? Texts.Resolution(width, height) : null,
                video?.FrameRate is { } rate ? Texts.Fill(Strings.Fps, Texts.FrameRate(rate)) : null);
            StartText = Texts.TimeCode(clip.Start);
            EndText = Texts.TimeCode(clip.End);
            ShowInfo();
        }

        MoveLeftCommand.NotifyCanExecuteChanged();
        MoveRightCommand.NotifyCanExecuteChanged();
        ShowItem();
        ShowEffects();
    }

    private void ShowSettings()
    {
        Format.Show(_settings.Container);
        QualityText = $"{ConverterViewModel.QualityName(_settings.Quality)}, CRF {_settings.Quality}";
        OnPropertyChanged(nameof(Quality));
        if (!HasClips)
        {
            return;
        }

        var own = MontageFormat.Of(_montage, new MontageSettings());
        var asFirst = _montage.Clips.Select(c => c.Source.Path).Distinct().Count() > 1 && !IsSeparate ? Strings.MontageLikeFirst : Strings.MontageLikeSource;
        Lines.Find(null).Text = Texts.Fill(asFirst, Texts.Resolution(own.Size.Width, own.Size.Height));
        FrameRate.Find(null).Text = Texts.Fill(asFirst, Texts.FrameRate(own.Rate));
        ResultHint = IsSeparate && _montage.Clips.Count > 1
            ? Texts.Fill(Strings.MontageNames, FileNameOf(0), FileNameOf(_montage.Clips.Count - 1))
            : FileNameOf(0);

        string FileNameOf(int index) => $"{Path.GetFileNameWithoutExtension(NameOf(index))}.{ContainerRules.Extension(_settings.Container).TrimStart('.')}";
    }

    /// <summary>Строка над дорожкой и итог внизу: что будет с видео, сколько это займёт.</summary>
    private void ShowPlan()
    {
        if (!HasClips)
        {
            TotalText = "";
            return;
        }

        var estimates = _plans.Select(_app.Estimator.Estimate).ToList();
        var time = Texts.Length(TimeSpan.FromSeconds(estimates.Sum(e => e.Time.TotalSeconds)));
        var copied = _plans.Where(p => p.IsMontageCopied).SelectMany(p => p.Montage!.Clips).ToList();
        var shifts = copied.Select(c => Files.KeyframeBefore(c.Source, c.Start.TotalSeconds) is { } key ? c.Start.TotalSeconds - key : 0)
            .Where(s => s > 0.05).ToList();
        CanSnap = shifts.Count > 0;
        (SayTone, SayIcon) = IsEncoded ? (Tone.Warn, FileViewModel.DeviceIcon(_plans.First(p => !p.IsMontageCopied).Device ?? VideoDevice.Cpu))
            : (CanSnap ? Tone.Warn : Tone.Good, IconKind.Bolt);
        var encoded = _plans.Count(p => !p.IsMontageCopied);
        if (!_plans.All(p => p.CanStart))
        {
            (SayTone, SayIcon) = (Tone.Bad, IconKind.Stopped);
        }

        OnPropertyChanged(nameof(IsSaySeen));
        Say = SayTone == Tone.Bad ? Strings.SayNothing
            : encoded == 0
            ? CanSnap
                ? Texts.Fill(Strings.MontageSayShift, Texts.Form(Strings.MontageShiftForms, shifts.Count), shifts.Max().ToString("0.0#", CultureInfo.CurrentCulture), time)
                : Texts.Fill(Strings.SayCopied, time)
            : encoded < _plans.Count ? Texts.Fill(Strings.MontageSayMixed, encoded, _plans.Count, time)
            : _reason == ExactReason.None ? Texts.Fill(Strings.MontageSayExact, time)
            : Texts.Fill(Strings.MontageSayForced, Reason(), time);
        var tracks = _montage.Layers.Count + 1;
        TotalText = Texts.Join(
            IsExtended ? $"{tracks} {Texts.Form(Strings.MontageTrackForms, tracks)}" : $"{_montage.Clips.Count} {Texts.Form(Strings.MontageClipForms, _montage.Clips.Count)}",
            Texts.Clock(Shown.Length),
            Texts.Fill(Strings.MontageAbout, Texts.Size(estimates.Sum(e => e.Size))));
    }

    private void ShowCommands()
    {
        foreach (var command in new IRelayCommand[]
        {
            CutCommand, DeleteCommand, UndoCommand, RedoCommand, StartHereCommand, EndHereCommand, MoveLeftCommand, MoveRightCommand,
            StepBackCommand, StepForwardCommand, AddToQueueCommand, StartCommand, DeleteAndCloseCommand, DuplicateCommand, AddTextCommand, ToggleMarkCommand,
            SaveProjectCommand, SaveProjectAsCommand,
        })
        {
            command.NotifyCanExecuteChanged();
        }
    }
}
