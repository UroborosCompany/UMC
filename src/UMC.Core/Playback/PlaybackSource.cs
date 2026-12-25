// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.Core.Playback;

/// <param name="Start">С какого места видео начинаются данные.</param>
internal sealed record PlaybackRun(TimeSpan Start, IReadOnlyList<string> Arguments);

/// <summary>Что показывает плеер: файл или ролик из кусков. Знает, как получить от ffmpeg кадры и звук с любого места.</summary>
internal abstract class PlaybackSource
{
    // Плавнее экран не покажет.
    private const double MaxFrameRate = 60;

    public abstract TimeSpan Duration { get; }
    public abstract bool HasVideo { get; }
    public abstract bool HasAudio { get; }

    /// <summary>Размер кадра с квадратными точками.</summary>
    public abstract (double Width, double Height) Size { get; }
    protected abstract double SourceRate { get; }

    public double FrameRate => Math.Clamp(SourceRate, 1, MaxFrameRate);

    /// <summary>Один или несколько запусков ffmpeg подряд; каждый отдаёт кадры BGRA.</summary>
    public abstract IEnumerable<PlaybackRun> Frames(TimeSpan from, int width, int height);

    /// <summary>То же для звука: 16 бит, стерео, 48 кГц.</summary>
    public abstract IEnumerable<PlaybackRun> Sound(TimeSpan from, double speed);

    protected static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    protected static string[] SoundOutput { get; } = ["-ac", "2", "-ar", Number(IAudioOutput.SampleRate), "-f", "s16le", "pipe:1"];
}

internal sealed class FileSource(MediaInfo media) : PlaybackSource
{
    private readonly MediaTrack? _video = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);

    /// <summary>Дорожка, которая звучит. Она может лежать и в другом файле.</summary>
    public MediaTrack? Audio { get; set; } = media.Tracks.FirstOrDefault(t => t is { Kind: TrackKind.Audio, IsDefault: true })
        ?? media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio);

    public override TimeSpan Duration => media.Duration ?? TimeSpan.Zero;
    public override bool HasVideo => _video is not null;
    public override bool HasAudio => Audio is not null;
    public override (double Width, double Height) Size => ((_video?.Width ?? 640) * (_video?.PixelRatio ?? 1), _video?.Height ?? 360);
    protected override double SourceRate => _video?.FrameRate ?? 25;

    public override IEnumerable<PlaybackRun> Frames(TimeSpan from, int width, int height)
    {
        // Большие кадры быстрее распаковывает видеокарта, у маленьких дольше её запуск.
        var isLarge = (_video!.Width ?? 0) * (double)(_video.Height ?? 0) * FrameRate > 1920.0 * 1088 * 31;
        var filter = $"fps={Number(FrameRate)}:start_time=0,scale={width}:{height}:flags=bilinear,setsar=1";
        if (_video.IsInterlaced)
        {
            filter = "bwdif=mode=send_frame:deint=interlaced," + filter;
        }

        if (_video.IsHdr)
        {
            filter += "," + FfmpegCommand.HdrToSdr;
        }

        yield return new PlaybackRun(from,
        [
            "-hide_banner", "-nostdin", "-v", "error",
            .. isLarge ? (string[])["-hwaccel", "auto"] : [],
            "-ss", Number(from.TotalSeconds), "-i", FfmpegTools.FileUrl(media.Path),
            "-map", $"0:{_video.Index}", "-vf", filter, "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1",
        ]);
    }

    public override IEnumerable<PlaybackRun> Sound(TimeSpan from, double speed)
    {
        var start = from - Audio!.Delay;
        var filter = "aresample=async=1:first_pts=0";
        if (Math.Abs(speed - 1) > 0.001)
        {
            filter += ",atempo=" + Number(speed);
        }

        yield return new PlaybackRun(from,
        [
            "-hide_banner", "-nostdin", "-v", "error",
            // Дорожка из другого файла может начинаться позже видео: до этого места будет тишина.
            start < TimeSpan.Zero ? "-itsoffset" : "-ss", Number(start.Duration().TotalSeconds),
            "-i", FfmpegTools.FileUrl(Audio.External?.Path ?? media.Path),
            "-map", $"0:{Audio.External?.StreamIndex ?? Audio.Index}", "-af", filter, .. SoundOutput,
        ]);
    }
}

/// <summary>Ролик, который ещё не сделан. Отрезки те же, что и в готовом файле, только кадры мельче.</summary>
internal sealed class MontageSource : PlaybackSource
{
    // Звук из нескольких дорожек сводится такими участками: длиннее пришлось бы открывать слишком много файлов сразу.
    private const double SoundPart = 60;

    private readonly Montage _montage;
    private readonly Montage _pictures;
    private readonly MontageFormat _format;
    private readonly bool _isCompared;
    private readonly IReadOnlyList<MontagePart> _parts;
    private readonly IReadOnlyList<MediaTrack?> _audio;

    /// <param name="isCompared">Показать слева кадр без эффектов.</param>
    /// <param name="pictures">Тот же ролик, где вместо тяжёлых видео стоят их лёгкие копии.</param>
    public MontageSource(Montage montage, MontageFormat format, bool isCompared, Montage? pictures = null)
    {
        _montage = montage;
        _pictures = pictures ?? montage;
        _format = format;
        _isCompared = isCompared;
        _parts = MontageGraph.Split(montage, FrameRate);
        _audio = [.. montage.Clips.Select(c => MontagePlanner.Chosen(c, MontageAudio.Main).FirstOrDefault())];
    }

    public override TimeSpan Duration => _montage.Length;
    public override bool HasVideo => true;
    public override bool HasAudio => _audio.Any(t => t is not null) || _montage.Layers.Any(l => l.IsHeard);
    public override (double Width, double Height) Size => (_format.Size.Width, _format.Size.Height);
    protected override double SourceRate => _format.Rate;

    public override IEnumerable<PlaybackRun> Frames(TimeSpan from, int width, int height)
    {
        var picture = new MontagePicture(new FrameSize(width, height), "yuv420p", IsPreview: true, IsCompared: _isCompared);
        return Parts(from).Select(p =>
        {
            var (inputs, graph) = MontageGraph.Build(_pictures, p.Part, p.Skip, FrameRate, picture, []);
            return new PlaybackRun(
                TimeSpan.FromSeconds((p.Part.First + p.Skip) / FrameRate),
                ["-hide_banner", "-nostdin", "-v", "error", .. inputs, "-filter_complex", graph, "-map", "[v]", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        });
    }

    public override IEnumerable<PlaybackRun> Sound(TimeSpan from, double speed) => _montage.IsLayered ? Mix(from, speed) : Parts(from).Select(p =>
    {
        var (inputs, graph) = MontageGraph.Build(_montage, p.Part, p.Skip, FrameRate, null, [new MontageSound("stereo", _audio)]);
        var map = "[a0]";
        if (Math.Abs(speed - 1) > 0.001)
        {
            // Без точной длины ошибки округления накапливались бы от куска к куску.
            graph += $";[a0]atempo={Number(speed)},{MontageGraph.Lasting((p.Part.Frames - p.Skip) / FrameRate / speed)}[out]";
            map = "[out]";
        }

        return new PlaybackRun(
            TimeSpan.FromSeconds((p.Part.First + p.Skip) / FrameRate),
            ["-hide_banner", "-nostdin", "-v", "error", .. inputs, "-filter_complex", graph, "-map", map, .. SoundOutput]);
    });

    private IEnumerable<PlaybackRun> Mix(TimeSpan from, double speed)
    {
        var pieces = SoundMix.Pieces(_montage, c => MontagePlanner.Chosen(c, MontageAudio.Main).FirstOrDefault());
        for (var start = from.TotalSeconds; start < Duration.TotalSeconds - 0.001;)
        {
            var length = Math.Min(SoundPart, Duration.TotalSeconds - start);
            // Много коротких звуков: берём участок покороче.
            while (length > 5 && pieces.Count(p => p.At < start + length && p.At + p.Length > start) > SoundMix.Most)
            {
                length /= 2;
            }

            var (inputs, graph) = SoundMix.Build(pieces, _montage, start, length, "stereo", _montage.Duck);
            if (Math.Abs(speed - 1) > 0.001)
            {
                graph += $";[a]atempo={Number(speed)},{MontageGraph.Lasting(length / speed)}[out]";
            }

            yield return new PlaybackRun(
                TimeSpan.FromSeconds(start),
                ["-hide_banner", "-nostdin", "-v", "error", .. inputs, "-filter_complex", graph, "-map", Math.Abs(speed - 1) > 0.001 ? "[out]" : "[a]", .. SoundOutput]);
            start += length;
        }
    }

    private IEnumerable<(MontagePart Part, int Skip)> Parts(TimeSpan from)
    {
        var frame = (int)Math.Floor((from.TotalSeconds * FrameRate) + 0.01);
        return _parts.Where(p => p.First + p.Frames > frame).Select(p => (p, Math.Max(0, frame - p.First)));
    }
}

internal static class PlaybackRuns
{
    /// <summary>Читает запуски по очереди. Следующий ffmpeg запускается заранее и ждёт, поэтому на стыке нет паузы.</summary>
    public static async Task ReadAsync(FfmpegTools tools, IEnumerable<PlaybackRun> runs, Func<PlaybackRun, Stream, Task> read, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var active = new Queue<Task>();
        var turn = Task.CompletedTask;
        try
        {
            foreach (var run in runs)
            {
                var mine = turn;
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                turn = done.Task;
                active.Enqueue(ExternalProcess.ReadStreamAsync(
                    tools.Ffmpeg,
                    run.Arguments,
                    async stream =>
                    {
                        await mine.WaitAsync(stop.Token).ConfigureAwait(false);
                        await read(run, stream).ConfigureAwait(false);
                        done.SetResult();
                    },
                    stop.Token));
                if (active.Count == 2)
                {
                    await active.Dequeue().ConfigureAwait(false);
                }
            }

            while (active.TryDequeue(out var last))
            {
                await last.ConfigureAwait(false);
            }
        }
        finally
        {
            // Пока процесс жив, Windows не даст удалить видео, поэтому дожидаемся каждого.
            await stop.CancelAsync().ConfigureAwait(false);
            foreach (var task in active)
            {
                await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}
