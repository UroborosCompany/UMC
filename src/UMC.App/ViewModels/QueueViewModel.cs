// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Hardware;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

public enum QueueTab
{
    Speed,
    Tracks,
    Log,
}

/// <summary>Загрузка процессора или видеокарты.</summary>
public sealed partial class MeterViewModel(VideoDevice device) : ObservableObject
{
    private const int Length = 48;
    private readonly List<double> _values = [];

    public VideoDevice Device { get; } = device;
    public string Name => Texts.Name(Device);

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<double> Values { get; private set; } = [];

    public void Add(double percent, bool isOn)
    {
        _values.Add(percent);
        if (_values.Count > Length)
        {
            _values.RemoveAt(0);
        }

        Values = [.. _values];
        Text = isOn ? Texts.Percent(percent / 100) : Strings.DeviceOff;
    }
}

/// <summary>Задача, которую просят поставить в очередь.</summary>
/// <param name="Wanted">Желаемое имя готового файла.</param>
/// <param name="Name">Как назвать задачу в вопросе о свободном месте.</param>
/// <param name="Size">Примерный размер готового файла.</param>
public sealed record NewJob(ConversionPlan Plan, string Wanted, string Name, long Size, Bitmap? Image)
{
    /// <summary>Место в очереди; null, если пользователь решил пропустить этот файл.</summary>
    public QueueItem? Item { get; set; }
}

public sealed partial class QueueViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan FrameEvery = TimeSpan.FromSeconds(6);

    private readonly AppServices _app;
    private readonly ConversionQueue _queue;
    private readonly LoadMonitor _load = new();
    private readonly DispatcherTimer _timer;
    private readonly List<JobViewModel> _jobs = [];
    private JobViewModel? _selected;
    private bool _openedLog;
    private bool _isGrabbing;
    private DateTime _grabbed;
    private int _nextFrame;

    public QueueViewModel(AppServices app)
    {
        _app = app;
        _queue = app.Queue;
        Filter = new Picker(
            [
                new(null, ""), new(QueueItemState.Running, ""), new(QueueItemState.Waiting, ""), new(QueueItemState.Done, ""),
                new(QueueItemState.Failed, ""),
            ],
            null,
            _ => Refresh());
        Tab = new Picker(
            [new(QueueTab.Speed, Strings.TabSpeed), new(QueueTab.Tracks, Strings.TabTracks), new(QueueTab.Log, Strings.TabLog)],
            QueueTab.Speed,
            _ =>
            {
                _openedLog = false;
                ShowTab();
            });
        After = new Picker(
            [
                new(AfterQueue.Nothing, Strings.AfterNothing), new(AfterQueue.OpenFolder, Strings.AfterFolder),
                new(AfterQueue.Sleep, Strings.AfterSleep), new(AfterQueue.Shutdown, Strings.AfterShutdown),
            ],
            AfterQueue.Nothing);

        _queue.ListChanged += OnListChanged;
        _queue.ItemChanged += OnItemChanged;
        _queue.Finished += OnFinished;
        _app.DevicesChanged += ShowDevices;
        ShowDevices();
        Refresh();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Start();
    }

    /// <summary>Задачи, которые проходят фильтр.</summary>
    public ObservableCollection<JobViewModel> Jobs { get; } = [];

    public ObservableCollection<MeterViewModel> Meters { get; } = [];
    public Picker Filter { get; }
    public Picker Tab { get; }
    public Picker After { get; }

    public bool IsSpeedTab => Tab.Value is QueueTab.Speed;
    public bool IsTracksTab => Tab.Value is QueueTab.Tracks;
    public bool IsLogTab => Tab.Value is QueueTab.Log;

    /// <summary>Просьба прокрутить таблицу к выбранной задаче.</summary>
    public event Action? SelectionNeedsView;

    public JobViewModel? Selected
    {
        get => _selected;
        set
        {
            // null приходит от списка, когда строки меняются местами.
            if (value is null || value == _selected)
            {
                return;
            }

            _selected = value;
            if (value.IsFailed)
            {
                OpenLog();
            }
            else if (_openedLog)
            {
                Tab.Show(QueueTab.Speed);
                _openedLog = false;
            }

            ShowTab();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
            ShowStrip();
        }
    }

    public bool HasSelected => _selected is not null;

    [ObservableProperty]
    public partial int Unfinished { get; private set; }

    [ObservableProperty]
    public partial bool HasUnfinished { get; private set; }

    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PauseCommand), nameof(StopCommand))]
    public partial bool CanControl { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryAllCommand))]
    public partial bool HasFailed { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveDoneCommand))]
    public partial bool HasDone { get; private set; }

    [ObservableProperty]
    public partial string PercentText { get; private set; } = "";

    [ObservableProperty]
    public partial string LeftText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<StripPart> Strip { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Задачи есть, но фильтр их не пропускает.</summary>
    [ObservableProperty]
    public partial bool IsFiltered { get; private set; }

    [ObservableProperty]
    public partial string LimitsText { get; private set; } = "";

    [ObservableProperty]
    public partial string? SpaceText { get; private set; }

    public string PauseText => !IsPaused ? Strings.Pause : _jobs.Any(j => j.IsRunning) ? Strings.Resume : Strings.StartQueue;
    public IconKind PauseIcon => IsPaused ? IconKind.Play : IconKind.Pause;

    /// <summary>Ставит задачи в очередь. Если такие файлы уже есть или на диске мало места, сначала спрашивает.</summary>
    /// <param name="sources">Другие файлы, которые нельзя заменять.</param>
    /// <returns>false, если пользователь передумал.</returns>
    public async Task<bool> AddAsync(IReadOnlyList<NewJob> jobs, IEnumerable<string> sources)
    {
        var names = _app.NamesForQueue(sources);
        var rule = _app.Settings.IfExists;
        var existing = jobs.Where(j => names.WouldReplace(j.Wanted)).ToList();
        if (rule == ExistingFile.Ask && existing.Count > 0)
        {
            switch (await _app.AskAboutExistingAsync(Path.GetFileName(existing[0].Wanted), existing.Count))
            {
                case null:
                    return false;
                case "skip":
                    jobs = [.. jobs.Except(existing)];
                    break;
                case "replace":
                    rule = ExistingFile.Replace;
                    break;
            }
        }

        var replace = rule == ExistingFile.Replace;
        var ready = jobs.Select(j => (Job: j, Path: names.Take(j.Wanted, replace, p => j.Plan.SubtitleFilesFor(p).Select(s => s.Path)))).ToList();
        if (!await CheckSpaceAsync(ready))
        {
            return false;
        }

        foreach (var (job, path) in ready)
        {
            job.Item = _queue.Add(job.Plan, path, replace);
            Find(job.Item).Image = job.Image;
        }

        return true;
    }

    /// <summary>Предупреждает, если готовые файлы не поместятся на диск: лучше узнать об этом до многочасовой работы.</summary>
    /// <returns>false, если пользователь передумал.</returns>
    private async Task<bool> CheckSpaceAsync(IReadOnlyList<(NewJob Job, string Path)> ready)
    {
        foreach (var group in ready.GroupBy(r => Path.GetDirectoryName(r.Path)!)
            .Select(g => (Drive: _app.FindSpace(g.Key), Jobs: g.Select(r => r.Job).ToList()))
            .Where(g => g.Drive is not null)
            .GroupBy(g => g.Drive!.Name, g => g))
        {
            var drive = group.First().Drive!;
            var jobs = group.SelectMany(g => g.Jobs).ToList();
            var total = jobs.Sum(j => j.Size);
            var text = jobs.Find(j => j.Size > drive.LargestFile) is { } large
                ? Texts.Fill(Strings.SpaceFat32, drive.Name, large.Name, Texts.Size(large.Size))
                : total > drive.Free ? Texts.Fill(Strings.SpaceShort, drive.Name, Texts.Size(drive.Free), Texts.Size(total)) : null;
            if (text is not null && await _app.AskAsync(new DialogViewModel(Strings.SpaceTitle) { Message = text }
                .With("go", Strings.SpaceAnyway).With("cancel", Strings.Cancel, isPrimary: true)) != "go")
            {
                return false;
            }
        }

        return true;
    }

    public void SetImage(QueueItem item, Bitmap? image) => Find(item).Image = image;

    /// <summary>Кадр готов уже после того, как файл попал в очередь.</summary>
    public void OfferImage(MediaInfo media, Bitmap? image)
    {
        foreach (var job in _jobs.Where(j => j.Item.Plan.Source == media))
        {
            job.Image ??= image;
        }
    }

    /// <summary>Показывает все задачи и выбирает нужную.</summary>
    public void ShowAll(QueueItem? item)
    {
        Filter.Show(null);
        Refresh();
        if (item is not null)
        {
            Selected = Find(item);
            SelectionNeedsView?.Invoke();
        }
    }

    public void SelectPart(int index)
    {
        if (index < _jobs.Count)
        {
            ShowAll(_jobs[index].Item);
        }
    }

    /// <summary>Перетаскивание: задача встаёт на место другой.</summary>
    public void Move(JobViewModel job, JobViewModel place) => _queue.Move(job.Item, place.Item);

    public void Dispose()
    {
        _timer.Stop();
        _load.Dispose();
    }

    [RelayCommand(CanExecute = nameof(CanControl))]
    private void Pause()
    {
        if (_queue.IsPaused)
        {
            _queue.Start();
        }
        else
        {
            _queue.PauseAll();
        }
    }

    [RelayCommand(CanExecute = nameof(CanControl))]
    private void Stop()
    {
        _queue.StopAll();
        _app.Show(Strings.StoppedToast, Strings.StartQueue, _queue.Start);
    }

    [RelayCommand(CanExecute = nameof(HasFailed))]
    private void RetryAll()
    {
        foreach (var job in _jobs.Where(j => j.IsFailed).ToList())
        {
            _queue.Retry(job.Item);
        }

        _queue.Start();
    }

    [RelayCommand(CanExecute = nameof(HasDone))]
    private void RemoveDone()
    {
        var done = _jobs.Where(j => j.IsDone).ToList();
        foreach (var job in done)
        {
            _queue.Remove(job.Item);
        }

        _app.Show(Texts.Fill(Strings.RemovedDone, done.Count));
    }

    [RelayCommand]
    private void Hold(JobViewModel job) => _queue.Hold(job.Item, !job.IsHeld);

    [RelayCommand]
    private void Retry(JobViewModel job)
    {
        _queue.Retry(job.Item);
        Selected = job;
        // Если работу приостановили, задача подождёт вместе с остальными.
        if (!_jobs.Any(j => j.IsRunning))
        {
            _queue.Start();
        }
    }

    [RelayCommand]
    private void Remove(JobViewModel job) => _queue.Remove(job.Item);

    [RelayCommand]
    private void RemoveSelected()
    {
        if (Selected is { } job)
        {
            _queue.Remove(job.Item);
        }
    }

    [RelayCommand]
    private void ShowFolder(JobViewModel job) => SystemActions.ShowInFolder(job.Item.OutputPath);

    [RelayCommand]
    private void GoUp(JobViewModel job) => Step(job, -1);

    [RelayCommand]
    private void GoDown(JobViewModel job) => Step(job, 1);

    [RelayCommand]
    private void OpenConverter() => _app.GoTo(Section.Converter);

    [RelayCommand]
    private void ChangeLimits() => _app.GoTo(Section.Settings, SettingsTab.Cards);

    private void Step(JobViewModel job, int step)
    {
        var waiting = _jobs.Where(j => j.IsWaiting).ToList();
        var place = waiting.IndexOf(job) + step;
        if (place >= 0 && place < waiting.Count)
        {
            _queue.Move(job.Item, waiting[place].Item);
        }
    }

    private JobViewModel Find(QueueItem item) => _jobs.First(j => j.Item == item);

    private void OnListChanged()
    {
        var known = _jobs.ToDictionary(j => j.Item);
        var place = _selected is null ? 0 : _jobs.IndexOf(_selected);
        _jobs.Clear();
        _jobs.AddRange(_queue.Items.Select(i => known.GetValueOrDefault(i) ?? new JobViewModel(i, _app)));
        foreach (var job in _jobs)
        {
            job.Update();
        }

        Refresh();
        if (_selected is null || !_jobs.Contains(_selected))
        {
            _selected = null;
            Selected = _jobs.Count == 0 ? null : _jobs[Math.Clamp(place, 0, _jobs.Count - 1)];
            OnPropertyChanged(nameof(Selected));
            OnPropertyChanged(nameof(HasSelected));
        }
    }

    private void OnItemChanged(QueueItem item)
    {
        if (_jobs.Find(j => j.Item == item) is not { } job)
        {
            return;
        }

        job.Update();
        // Монтаж не в счёт: эффекты и переходы замедляют кодирование.
        if (item is { State: QueueItemState.Done, Plan.Montage: null } && item.Plan.Tracks.FirstOrDefault(t => t.Plan is EncodeVideo) is { } track)
        {
            // Настоящая скорость этого компьютера сделает следующие оценки точнее.
            var video = (EncodeVideo)track.Plan!;
            var frames = job.Duration.TotalSeconds * (video.FrameRate ?? track.Source.FrameRate ?? 25);
            if (item.Elapsed.TotalSeconds > 3)
            {
                _app.Estimator.Learn(video, track.Source, frames / item.Elapsed.TotalSeconds);
                _app.SaveSettings();
            }
        }

        Refresh();
        if (job.IsFailed && job == _selected)
        {
            OpenLog();
        }

        if (item.State is QueueItemState.Done or QueueItemState.Failed)
        {
            Ended?.Invoke(job);
        }
    }

    /// <summary>У задачи с ошибкой сразу полезен журнал.</summary>
    private void OpenLog()
    {
        Tab.Show(QueueTab.Log);
        _openedLog = true;
        ShowTab();
    }

    /// <summary>Задача закончилась, удачно или с ошибкой.</summary>
    public event Action<JobViewModel>? Ended;

    /// <summary>Вся очередь закончилась.</summary>
    public event Action? AllEnded;

    private void OnFinished()
    {
        var failed = _jobs.Count(j => j.IsFailed);
        if (_app.Settings.NotifyWhenFinished)
        {
            _app.Show(failed == 0 ? Strings.QueueFinished : Texts.Fill(Strings.QueueFinishedErrors, failed));
            AllEnded?.Invoke();
        }

        var after = (AfterQueue)After.Value!;
        // Просьба действует один раз: следующая очередь не должна внезапно выключить компьютер.
        After.Show(AfterQueue.Nothing);
        if (after == AfterQueue.OpenFolder && _jobs.LastOrDefault(j => j.IsDone) is { } last)
        {
            SystemActions.ShowInFolder(last.Item.OutputPath);
        }
        else if (after is AfterQueue.Sleep or AfterQueue.Shutdown)
        {
            _ = PowerOffAsync(after);
        }
    }

    /// <summary>Перед сном и выключением даёт полминуты передумать.</summary>
    private async Task PowerOffAsync(AfterQueue after)
    {
        var text = after == AfterQueue.Sleep ? Strings.SleepSoon : Strings.ShutdownSoon;
        var dialog = new DialogViewModel(Strings.QueueFinished) { Message = Texts.Fill(text, 30) }
            .With("cancel", Strings.Cancel, isPrimary: true);
        var seconds = 30;
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) =>
        {
            dialog.Message = Texts.Fill(text, --seconds);
            if (seconds <= 0)
            {
                dialog.Finish("now");
            }
        });
        timer.Start();
        var answer = await _app.AskAsync(dialog);
        timer.Stop();
        if (answer != "now")
        {
            return;
        }

        if (after == AfterQueue.Sleep)
        {
            SystemActions.Sleep();
        }
        else
        {
            SystemActions.ShutDown();
        }
    }

    private void Tick()
    {
        var load = _load.Read();
        foreach (var meter in Meters)
        {
            meter.Add(load.GetValueOrDefault(meter.Device), meter.Device == VideoDevice.Cpu || _app.Settings.For(meter.Device).IsOn);
        }

        foreach (var job in _jobs.Where(j => j.IsRunning))
        {
            job.Tick();
            job.Update();
        }

        if (_jobs.Any(j => j.IsRunning))
        {
            ShowSummary();
        }

        ShowSpace();
        _ = GrabFrameAsync();
    }

    /// <summary>Кадр в таблице идёт вслед за работой. По одному за раз, чтобы не мешать кодированию.</summary>
    private async Task GrabFrameAsync()
    {
        var running = _jobs.Where(j => j is { IsRunning: true, IsHeld: false, Item.Progress.Position.Ticks: > 0 }).ToList();
        if (_isGrabbing || _queue.IsPaused || running.Count == 0 || DateTime.UtcNow - _grabbed < FrameEvery / running.Count)
        {
            return;
        }

        _isGrabbing = true;
        var job = running[_nextFrame++ % running.Count];
        var (media, position) = (job.Item.Plan.Source, job.Item.Progress!.Position);
        if (job.Item.Plan.Montage is { } montage)
        {
            // Ролик ещё не готов: показываем то место исходного видео, до которого дошла работа.
            (var clip, position) = montage.At(position);
            media = montage.Clips[clip].Source;
        }

        if (await _app.FrameAsync(media, position, 480) is { } frame)
        {
            job.Image = frame;
        }

        _grabbed = DateTime.UtcNow;
        _isGrabbing = false;
    }

    private void Refresh()
    {
        int Count(QueueItemState state) => _jobs.Count(j => j.Item.State == state);
        string[] names = [Strings.FilterAllTasks, Strings.FilterRunning, Strings.FilterWaiting, Strings.FilterDone, Strings.FilterFailed];
        for (var i = 0; i < names.Length; i++)
        {
            var state = (QueueItemState?)Filter.Choices[i].Value;
            Filter.Choices[i].Text = $"{names[i]} {(state is null ? _jobs.Count : Count(state.Value))}";
        }

        Synchronize([.. _jobs.Where(j => Filter.Value is null || Equals(Filter.Value, j.Item.State))]);
        // Строки могли переехать, и список сбросил выделение.
        OnPropertyChanged(nameof(Selected));

        var waiting = _jobs.Where(j => j.IsWaiting).ToList();
        foreach (var job in waiting)
        {
            job.CanGoUp = job != waiting[0];
            job.CanGoDown = job != waiting[^1];
        }

        Unfinished = waiting.Count + Count(QueueItemState.Running);
        HasUnfinished = Unfinished > 0;
        CanControl = HasUnfinished;
        HasFailed = Count(QueueItemState.Failed) > 0;
        HasDone = Count(QueueItemState.Done) > 0;
        IsPaused = _queue.IsPaused;
        IsEmpty = _jobs.Count == 0;
        IsFiltered = !IsEmpty && Jobs.Count == 0;
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(PauseIcon));
        ShowSummary();
    }

    private void Synchronize(List<JobViewModel> wanted)
    {
        foreach (var gone in Jobs.Except(wanted).ToList())
        {
            Jobs.Remove(gone);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Jobs.Count && Jobs[i] == wanted[i])
            {
                continue;
            }

            if (Jobs.IndexOf(wanted[i]) is >= 0 and var from)
            {
                Jobs.Move(from, i);
            }
            else
            {
                Jobs.Insert(i, wanted[i]);
            }
        }
    }

    private void ShowSummary()
    {
        var weights = _jobs.Select(Weight).ToList();
        var all = weights.Sum();
        PercentText = Texts.Percent(all == 0 ? 0 : _jobs.Zip(weights, (j, w) => (j.IsFailed ? 1 : j.Fraction) * w).Sum() / all);

        // Устройства работают одновременно, поэтому ждать придётся самое медленное.
        var left = TimeSpan.FromSeconds(_jobs.Where(j => j.IsRunning || j.IsWaiting)
            .GroupBy(j => j.Item.Plan.Device)
            .Select(g => g.Sum(j => j.Left.TotalSeconds) / Math.Min(g.Count(), g.Key is { } d ? Math.Max(1, _app.Settings.For(d).Jobs) : 1))
            .DefaultIfEmpty()
            .Max());
        LeftText = _jobs.Count == 0 ? Strings.NoTasks
            : !HasUnfinished ? Strings.AllFinished
            : IsPaused ? Texts.Fill(_jobs.Any(j => j.IsRunning) ? Strings.PausedLeft : Strings.NotStarted, Texts.Length(left))
            : Texts.Fill(Strings.LeftUntil, Texts.Length(left), (DateTime.Now + left).ToString("HH:mm"));
        ShowStrip();
    }

    private static double Weight(JobViewModel job) =>
        Math.Max(1, job.IsDone ? job.Item.Elapsed.TotalSeconds : job.Estimate.Time.TotalSeconds);

    // Корень сглаживает разницу: иначе короткие задачи рядом с длинными не видно.
    private void ShowStrip() =>
        Strip = [.. _jobs.Select(j => new StripPart(j.Name, Math.Sqrt(Weight(j)), j.Fraction, j.IsFailed, j == _selected))];

    private void ShowTab()
    {
        OnPropertyChanged(nameof(IsSpeedTab));
        OnPropertyChanged(nameof(IsTracksTab));
        OnPropertyChanged(nameof(IsLogTab));
    }

    private void ShowDevices()
    {
        var cards = new[] { VideoDevice.Nvidia, VideoDevice.Amd, VideoDevice.Intel }.Where(_app.Found.IsPresent).ToList();
        var wanted = cards.Prepend(VideoDevice.Cpu).ToList();
        if (!wanted.SequenceEqual(Meters.Select(m => m.Device)))
        {
            Meters.Clear();
            foreach (var device in wanted)
            {
                Meters.Add(new MeterViewModel(device));
            }
        }

        LimitsText = Texts.Fill(Strings.Limits, Texts.Join(
        [
            Texts.Fill(Strings.LimitProcessor, _app.Settings.For(VideoDevice.Cpu).Jobs),
            .. cards.Select(c => $"{Texts.Name(c)} {(_app.Settings.For(c) is { IsOn: true } s ? s.Jobs : Strings.LimitOff)}"),
        ]));
    }

    private void ShowSpace()
    {
        var path = Selected?.Item.OutputPath ?? _app.Settings.OutputFolder;
        SpaceText = path is not null && _app.FindSpace(path) is { } drive
            ? Texts.Fill(Strings.FreeSpace, drive.Name, Texts.Size(drive.Free))
            : null;
    }
}
