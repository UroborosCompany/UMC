// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Ключевые кадры видео по порядку. Заполняется постепенно.</summary>
public sealed class Keyframes
{
    private readonly Lock _lock = new();
    private readonly List<double> _times = [];

    /// <summary>До какого места, в секундах, файл уже прочитан.</summary>
    public double ReadUntil { get; private set; }

    /// <summary>Ключевые кадры на участке, в секундах от начала видео.</summary>
    public IReadOnlyList<double> Between(double from, double to)
    {
        lock (_lock)
        {
            var start = _times.BinarySearch(from);
            start = start < 0 ? ~start : start;
            var end = _times.BinarySearch(to);
            end = end < 0 ? ~end : end + 1;
            return end > start ? _times.GetRange(start, end - start) : [];
        }
    }

    internal void Add(double time, bool isKey)
    {
        lock (_lock)
        {
            ReadUntil = Math.Max(ReadUntil, time);
            if (isKey && (_times.Count == 0 || time > _times[^1]))
            {
                _times.Add(time);
            }
        }
    }

    internal void Finish()
    {
        lock (_lock)
        {
            ReadUntil = double.PositiveInfinity;
        }
    }
}

/// <param name="Next">Время первого ненужного кадра в порядке хранения.</param>
/// <param name="Shown">Когда кончается показ последнего нужного.</param>
internal sealed record PieceEnd(double Next, double Shown);

/// <summary>Ищет ключевые кадры: только с них можно начать видео, не кодируя его заново.</summary>
public sealed class KeyframeReader(FfmpegTools tools)
{
    // Кадр, время которого совпало с нужным с точностью до округления, считаем подходящим.
    private const double Tolerance = 0.002;

    /// <summary>Читает все ключевые кадры файла.</summary>
    public async Task ReadAsync(MediaInfo media, Keyframes keyframes, CancellationToken cancellationToken = default)
    {
        await RunAsync(media, null, (at, _, isKey) => keyframes.Add(at, isKey), new PauseSwitch(), cancellationToken).ConfigureAwait(false);
        keyframes.Finish();
    }

    /// <summary>Последний ключевой кадр не позже этого места.</summary>
    public async Task<TimeSpan> BeforeAsync(MediaInfo media, TimeSpan time, CancellationToken cancellationToken = default)
    {
        if (time <= TimeSpan.FromSeconds(Tolerance))
        {
            return TimeSpan.Zero;
        }

        // Обычно ключевые кадры идут чаще. Если нет, читаем всё, что раньше.
        foreach (var span in (double[])[15, 120, double.PositiveInfinity])
        {
            double? found = null;
            var from = Math.Max(0, time.TotalSeconds - span);
            await RunAsync(media, (from, time.TotalSeconds + 1), (at, _, isKey) =>
            {
                if (isKey && at <= time.TotalSeconds + Tolerance)
                {
                    found = Math.Max(found ?? 0, at);
                }
            }, null, cancellationToken).ConfigureAwait(false);
            if (found is { } seconds)
            {
                return TimeSpan.FromSeconds(Math.Max(0, seconds));
            }

            if (from == 0)
            {
                break;
            }
        }

        return TimeSpan.Zero;
    }

    /// <summary>Где закончить чтение, чтобы показать всё до этого места. Кадры, от которых зависят нужные, могут идти в показе позже.</summary>
    /// <returns>null, если до этого места видео не доходит или в файле нет времени кадров.</returns>
    internal async Task<PieceEnd?> EndAsync(MediaInfo media, TimeSpan end, CancellationToken cancellationToken)
    {
        List<(double Shown, double Stored)> packets = [];
        var from = Math.Max(0, end.TotalSeconds - 1);
        await RunAsync(media, (from, end.TotalSeconds + 3), (shown, stored, _) => packets.Add((shown, stored)), null, cancellationToken).ConfigureAwait(false);
        var last = packets.FindLastIndex(p => p.Shown < end.TotalSeconds - Tolerance);
        if (last < 0 || last == packets.Count - 1 || double.IsNaN(packets[last + 1].Stored))
        {
            return null;
        }

        var frame = 1 / (media.Tracks.First(t => t.Kind == TrackKind.Video).FrameRate ?? 25);
        return new PieceEnd(packets[last + 1].Stored, packets.Take(last + 1).Max(p => p.Shown) + frame);
    }

    private async Task RunAsync(
        MediaInfo media,
        (double From, double To)? range,
        Action<double, double, bool> found,
        PauseSwitch? pause,
        CancellationToken cancellationToken)
    {
        var video = media.Tracks.First(t => t.Kind == TrackKind.Video);
        var start = media.StartTime.TotalSeconds;
        string[] part = range is { } r ? ["-read_intervals", $"{Number(Math.Max(0, r.From) + start)}%{Number(r.To + start)}"] : [];
        await ExternalProcess.RunAsync(
            tools.Ffprobe,
            [
                "-v", "error", .. part, "-select_streams", video.Index.ToString(CultureInfo.InvariantCulture),
                "-show_entries", "packet=pts_time,dts_time,flags", "-of", "csv=p=0", FfmpegTools.FileUrl(media.Path),
            ],
            line =>
            {
                var parts = line.Split(',');
                if (parts.Length >= 3 && Parse(parts[0]) is var shown && !double.IsNaN(shown))
                {
                    found(shown - start, Parse(parts[1]) - start, parts[2].StartsWith('K'));
                }
            },
            cancellationToken,
            pause).ConfigureAwait(false);
    }

    private static double Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
