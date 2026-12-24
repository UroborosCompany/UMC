// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Строка «название — значение» в подробностях задачи.</summary>
public sealed record Fact(string Name, string Value);

public sealed record LogLine(string Time, string Text, Tone Tone);

public sealed record TrackLine(IconKind Icon, string Source, string Result, Tone Tone);

/// <summary>Задача в таблице очереди.</summary>
public sealed partial class JobViewModel : ObservableObject
{
    private const int HistoryLength = 80;
    private const string Nothing = "–";

    private readonly AppServices _app;
    private readonly List<double> _history = [];
    private readonly MediaTrack? _video;
    private QueueItemState _state;
    private bool _toldFallback;
    private (TimeSpan Elapsed, long Size) _measured;
    private double _copySpeed;

    public JobViewModel(QueueItem item, AppServices app)
    {
        Item = item;
        _app = app;
        var source = item.Plan.Source;
        _video = source.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);
        Name = Path.GetFileName(item.Plan.Montage is null ? source.Path : item.OutputPath);
        Route = Texts.Join(
            $"{Texts.FileKind(source.Path)} → {Texts.Name(item.Plan.Container)}",
            _video is { Width: { } width, Height: { } height } ? Texts.Resolution(width, height) : null,
            Texts.Clock(Duration));
        Tracks = [.. item.Plan.Tracks.Where(t => t.Source.Kind is TrackKind.Video or TrackKind.Audio or TrackKind.Subtitle).Select(Line)];
        Update();
    }

    public QueueItem Item { get; }
    public string Name { get; }
    public string Route { get; }
    public IReadOnlyList<TrackLine> Tracks { get; }
    public ObservableCollection<LogLine> Log { get; } = [];
    public TimeSpan Duration => Item.Plan.Source.Duration ?? TimeSpan.Zero;

    public bool IsWaiting => Item.State == QueueItemState.Waiting;
    public bool IsRunning => Item.State == QueueItemState.Running;
    public bool IsDone => Item.State == QueueItemState.Done;
    public bool IsFailed => Item.State == QueueItemState.Failed;
    public bool IsHeld => Item.IsHeld;
    public bool HasLog => Log.Count > 0;
    public bool HasHistory => _history.Count > 1;
    public string HoldTip => IsHeld ? Strings.ResumeTip : Strings.HoldTip;
    public IconKind HoldIcon => IsHeld ? IconKind.Play : IconKind.Pause;
    public string RemoveTip => IsRunning ? Strings.CancelTip : IsWaiting ? Strings.RemoveFromQueueTip : Strings.RemoveFromListTip;

    private bool IsMoving => IsRunning && !IsHeld && !_app.Queue.IsPaused;
    private EncodeVideo? Encoding => Item.Plan.Tracks.Select(t => t.Plan).OfType<EncodeVideo>().FirstOrDefault();

    /// <summary>Готово от 0 до 1.</summary>
    public double Fraction => IsDone ? 1 : IsWaiting ? 0 : Item.Progress?.Fraction ?? 0;

    public ConversionEstimate Estimate => _app.Estimator.Estimate(Item.Plan);

    /// <summary>Сколько ещё работать.</summary>
    public TimeSpan Left => IsDone || IsFailed ? TimeSpan.Zero
        : Item.Progress?.Remaining ?? (Estimate.Time * (1 - Fraction));

    [ObservableProperty]
    public partial Bitmap? Image { get; set; }

    [ObservableProperty]
    public partial string TimeText { get; private set; } = "";

    [ObservableProperty]
    public partial string TaskText { get; private set; } = "";

    [ObservableProperty]
    public partial string DeviceText { get; private set; } = "";

    [ObservableProperty]
    public partial VideoDevice? Device { get; private set; }

    /// <summary>Чего ждёт, чем закончилась.</summary>
    [ObservableProperty]
    public partial string StateText { get; private set; } = "";

    [ObservableProperty]
    public partial Tone StateTone { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string PercentText { get; private set; } = "";

    [ObservableProperty]
    public partial string FrameText { get; private set; } = "";

    [ObservableProperty]
    public partial string SpeedText { get; private set; } = Nothing;

    [ObservableProperty]
    public partial string? SpeedNote { get; private set; }

    [ObservableProperty]
    public partial string LeftText { get; private set; } = Nothing;

    [ObservableProperty]
    public partial string SizeText { get; private set; } = "";

    [ObservableProperty]
    public partial string SizeNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanGoUp { get; set; }

    [ObservableProperty]
    public partial bool CanGoDown { get; set; }

    // Подробности внизу окна.

    [ObservableProperty]
    public partial string FrameTime { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<double> History { get; private set; } = [];

    [ObservableProperty]
    public partial string HistoryText { get; private set; } = "";

    /// <summary>Записывает новую точку графика. Вызывается раз в секунду.</summary>
    public void Tick()
    {
        if (!IsMoving || Item.Progress is not { } progress)
        {
            return;
        }

        if (Encoding is null && progress.Size is { } size)
        {
            var seconds = (Item.Elapsed - _measured.Elapsed).TotalSeconds;
            _copySpeed = seconds > 0 ? Math.Max(0, size - _measured.Size) / seconds / 1048576 : 0;
            _measured = (Item.Elapsed, size);
        }

        var speed = Encoding is null ? _copySpeed : progress.FramesPerSecond ?? 0;
        if (speed > 0)
        {
            _history.Add(speed);
            if (_history.Count > HistoryLength)
            {
                _history.RemoveAt(0);
            }

            History = [.. _history];
        }
    }

    /// <summary>Перечитывает состояние задачи и дописывает журнал.</summary>
    public void Update()
    {
        if (_state != Item.State)
        {
            OnStateChanged(_state);
            _state = Item.State;
        }

        if (!_toldFallback && (Item.Progress?.FellBackToCpu ?? Item.Result?.FellBackToCpu) == true)
        {
            _toldFallback = true;
            Write(Strings.LogFallback, Tone.Warn);
            WriteEncoder();
        }

        ShowTask();
        ShowProgress();
        ShowDetails();
        OnPropertyChanged(nameof(IsWaiting));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(HasLog));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HoldTip));
        OnPropertyChanged(nameof(HoldIcon));
        OnPropertyChanged(nameof(RemoveTip));
    }

    private static TrackLine Line(PlannedTrack track)
    {
        var icon = track.Source.Kind switch
        {
            TrackKind.Video => IconKind.Video,
            TrackKind.Audio => IconKind.Audio,
            _ => IconKind.Subtitles,
        };
        var source = track.Source.ForeignName is { } name ? name
            : track.Source.Kind == TrackKind.Video
            ? Texts.Join(Texts.Codec(track.Source.Codec), Texts.Details(track.Source))
            : Texts.Join(Texts.Language(track.Source.Language), Texts.Details(track.Source));
        var result = (track.Decision, track.Plan) switch
        {
            (TrackDecision.Burn, _) => Strings.TracksInPicture,
            (TrackDecision.SideFile, _) => Strings.TracksSideFile,
            (_, CopyTrack or EncodeSubtitle) when track.Source.IsForeign => Strings.TracksNew,
            (_, CopyTrack) => Strings.TracksCopy,
            (_, EncodeVideo video) => Texts.Name(video.Codec),
            (_, EncodeAudio audio) => $"{Texts.Name(audio.Codec)} {Texts.Channels(audio.Channels ?? track.Source.Channels)}",
            (_, EncodeSubtitle { Codec: SubtitleCodec.MovText }) => Strings.TracksText,
            (_, EncodeSubtitle subtitle) => subtitle.Codec == SubtitleCodec.WebVtt ? "WebVTT" : subtitle.Codec.ToString().ToUpperInvariant(),
            _ => Strings.WillNotEnter.ToLower(CultureInfo.CurrentCulture),
        };
        return new TrackLine(icon, source, result, track.Plan is CopyTrack ? Tone.Good : track.Decision == TrackDecision.Drop ? Tone.Dim : Tone.Warn);
    }

    private void OnStateChanged(QueueItemState before)
    {
        switch (Item.State)
        {
            case QueueItemState.Running:
                _history.Clear();
                History = [];
                _measured = default;
                _toldFallback = false;
                Log.Clear();
                Write(Texts.Fill(Strings.LogSource, SourceText()));
                Write(Texts.Fill(Strings.LogPlan, PlanText()));
                if (Encoding is not null)
                {
                    WriteEncoder();
                }

                break;

            case QueueItemState.Waiting when before == QueueItemState.Running:
                Write(Strings.LogStopped);
                break;

            case QueueItemState.Done:
                WriteDetails(Item.Result!.Log, Tone.Dim);
                Write(DoneText(), HasWarning ? Tone.Warn : Tone.None);
                Write(Texts.Fill(Strings.LogDone, Texts.Length(Item.Elapsed), Item.OutputPath));
                break;

            case QueueItemState.Failed:
                WriteDetails(Item.Error!.Log, Tone.Dim);
                Write(Texts.Error(Item.Error.Error), Tone.Bad);
                Write(Strings.LogCleaned);
                break;
        }
    }

    private void Write(string text, Tone tone = Tone.None) =>
        Log.Add(new LogLine(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), text, tone));

    /// <summary>Последние строки из ответа FFmpeg: обычно причина именно в них.</summary>
    private void WriteDetails(string log, Tone tone)
    {
        foreach (var line in log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(12))
        {
            Write(line, tone);
        }
    }

    private void WriteEncoder()
    {
        var device = Encoding!.Device;
        var hardware = device == VideoDevice.Cpu ? _app.Hardware.Processor : _app.Hardware.Cards.GetValueOrDefault(device);
        Write(Texts.Fill(Strings.LogEncoder, EncoderName(), hardware ?? Texts.Name(device)));
    }

    private string EncoderName() => Encoding is { } video
        ? VideoEncoders.Name(video.Codec, video.Device) ?? ""
        : Strings.EncoderCopy;

    private string SourceText() => Texts.Join(
        Texts.FileKind(Item.Plan.Source.Path),
        _video is null ? null : Texts.Codec(_video.Codec),
        _video is null ? null : Texts.Details(_video),
        Texts.Clock(Duration));

    private string PlanText() => string.Join("; ", Tracks.Zip(
        Item.Plan.Tracks.Where(t => t.Source.Kind is TrackKind.Video or TrackKind.Audio or TrackKind.Subtitle),
        (line, track) => $"{line.Source} → {line.Result}"));

    private bool HasWarning => Item.Result is { IsShorterThanSource: true } or { IsSourceDamaged: true } || Item.IsRenamed;

    private string DoneText() => Item switch
    {
        { Result.IsShorterThanSource: true, Progress: { } progress } => Texts.Fill(Strings.DoneTruncated, Texts.Clock(progress.Position)),
        { Result.IsSourceDamaged: true } => Strings.DoneDamaged,
        { IsRenamed: true } => Texts.Fill(Strings.DoneRenamed, Path.GetFileName(Item.OutputPath)),
        _ => Texts.Fill(Strings.DoneIn, Texts.Length(Item.Elapsed)),
    };

    private void ShowTask()
    {
        Device = Item.Plan.Device;
        if (Encoding is { } video && _video is not null)
        {
            TaskText = $"{Texts.Codec(_video.Codec)} → {Texts.Name(video.Codec)}";
            DeviceText = Texts.Name(video.Device) + (video.BurnedSubtitle is null ? "" : Strings.BurnSuffix);
            return;
        }

        var hasVideo = Item.Plan.Tracks.Any(t => t is { Source.Kind: TrackKind.Video, Plan: not null });
        TaskText = hasVideo ? Strings.NoEncoding : Strings.AudioOnlyTask;
        if (!hasVideo && Item.Plan.Tracks.Any(t => t.Plan is EncodeAudio))
        {
            Device = VideoDevice.Cpu;
            DeviceText = Strings.Processor;
        }
        else
        {
            DeviceText = Strings.DiskOnly;
        }
    }

    private void ShowProgress()
    {
        var progress = Item.Progress;
        TimeText = Texts.Clock(IsRunning || IsFailed ? progress?.Position ?? TimeSpan.Zero : Duration);
        Percent = Fraction * 100;
        PercentText = Texts.Percent(Fraction);
        FrameText = IsHeld ? Strings.Held
            : _app.Queue.IsPaused ? Strings.QueuePausedShort
            : progress?.Frame is { } frame && _video is not null
                ? Texts.Fill(
                    Strings.FrameOf,
                    Texts.Number(frame),
                    Texts.Number(Math.Max(frame, Duration.TotalSeconds * (Encoding?.FrameRate ?? _video.FrameRate ?? 25))))
            : "";

        (StateText, StateTone) = Item.State switch
        {
            QueueItemState.Done => (DoneText(), HasWarning ? Tone.Warn : Tone.Good),
            QueueItemState.Failed => (Texts.Error(Item.Error!.Error), Tone.Bad),
            _ => (_app.Queue.IsPaused ? Strings.QueuePaused
                : Item.Plan.Device switch
                {
                    null => Strings.WaitTurn,
                    VideoDevice.Cpu => Strings.WaitProcessor,
                    { } card => Texts.Fill(Strings.WaitCard, Texts.Name(card)),
                }, Tone.Dim),
        };

        SpeedText = !IsMoving ? Nothing
            : progress?.FramesPerSecond is { } fps && Encoding is not null ? Texts.Fill(Strings.Fps, Texts.Number(fps))
            : _copySpeed > 0 ? Texts.Fill(Strings.MbPerSecond, Texts.Number(_copySpeed))
            : Nothing;
        SpeedNote = IsMoving && progress?.Speed is { } speed ? "×" + speed.ToString("0.0", CultureInfo.CurrentCulture) : null;
        LeftText = IsDone || IsFailed ? Nothing : Texts.Length(Left);

        SizeText = Texts.Size(Item.Plan.Source.Size);
        SizeNote = IsDone ? Texts.Fill(Strings.Became, Texts.Size(Item.Result!.Size))
            : IsFailed ? Strings.NotWritten
            : Texts.Fill(Strings.WillBe, Texts.Size(ExpectedSize()));
    }

    // После первых процентов настоящий размер надёжнее прикидки.
    private double ExpectedSize() => IsRunning && Fraction > 0.05 && Item.Progress?.Size is { } size
        ? size / Fraction
        : Estimate.Size;

    private void ShowDetails()
    {
        var progress = Item.Progress;
        var position = IsDone ? Duration : progress?.Position ?? TimeSpan.Zero;
        FrameTime = Texts.Fill(Strings.TimeOf, Texts.Clock(position), Texts.Clock(Duration));

        var folder = Path.GetDirectoryName(Item.OutputPath) ?? "";
        List<Fact> facts = [new(Strings.Encoder, EncoderName())];
        switch (Item.State)
        {
            case QueueItemState.Waiting:
                facts.Add(new(Strings.WillTake, "≈ " + Texts.Length(Left)));
                facts.Add(new(Strings.SourceFile, SizeText));
                facts.Add(new(Strings.ResultFile, "≈ " + Texts.Size(Estimate.Size)));
                facts.Add(new(Strings.SavedTo, folder));
                break;

            case QueueItemState.Running:
                facts.Add(new(Strings.Elapsed, Texts.Clock(Item.Elapsed)));
                facts.Add(new(Strings.ColumnLeft, Texts.Clock(Left)));
                facts.Add(new(Strings.Written, Texts.Fill(Strings.WrittenOf, Texts.Size(progress?.Size ?? 0), Texts.Size(ExpectedSize()))));
                if (progress?.Size is { } size && position > TimeSpan.Zero)
                {
                    facts.Add(new(Strings.Bitrate, Texts.Rate(size * 8 / 1000.0 / position.TotalSeconds)));
                }

                break;

            case QueueItemState.Done:
                facts.Add(new(Strings.Took, Texts.Length(Item.Elapsed)));
                facts.Add(new(Strings.AverageSpeed, AverageText()));
                facts.Add(new(Strings.ColumnSize, $"{SizeText} → {Texts.Size(Item.Result!.Size)}"));
                facts.Add(new(Strings.SavedIn, folder));
                break;

            default:
                facts.Add(new(Strings.StoppedAt, Texts.Clock(position)));
                facts.Add(new(Strings.SourceFile, SizeText));
                facts.Add(new(Strings.Written, Strings.Nothing));
                break;
        }

        Facts = facts;
        if (Encoding is null)
        {
            HistoryText = Strings.CopySpeed;
        }
        else if (_history.Count > 0)
        {
            var average = _history.Average();
            var rate = Encoding.FrameRate ?? _video?.FrameRate ?? 25;
            HistoryText = Texts.Fill(
                Strings.AverageFps, Texts.Number(average), (average / rate).ToString("0.0", CultureInfo.CurrentCulture));
        }
    }

    private string AverageText()
    {
        var seconds = Math.Max(0.1, Item.Elapsed.TotalSeconds);
        return Encoding is { } video
            ? Texts.Fill(Strings.Fps, Texts.Number(Duration.TotalSeconds * (video.FrameRate ?? _video?.FrameRate ?? 25) / seconds))
            : Texts.Fill(Strings.MbPerSecond, Texts.Number(Item.Result!.Size / 1048576.0 / seconds));
    }
}
