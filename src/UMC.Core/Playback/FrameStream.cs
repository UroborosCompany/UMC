// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Playback;

/// <summary>Кадр для показа: BGRA, строки идут подряд без промежутков.</summary>
public sealed record VideoFrame(TimeSpan Time, int Width, int Height, byte[] Pixels);

/// <summary>Кадры видео, начиная с заданного места. FFmpeg останавливается сам, когда очередь заполнена.</summary>
internal sealed class FrameStream : IDisposable
{
    private const int Capacity = 8;

    // Плавнее экран не покажет.
    private const double MaxFrameRate = 60;

    private readonly CancellationTokenSource _cancellation = new();
    private readonly Channel<VideoFrame> _frames = Channel.CreateBounded<VideoFrame>(Capacity);
    private readonly ConcurrentBag<byte[]> _spare = [];
    private readonly Task _reading;
    private volatile bool _hasEnded;

    public FrameStream(FfmpegTools tools, MediaInfo media, MediaTrack track, TimeSpan from, int width, int height)
    {
        Width = width;
        Height = height;
        var rate = Math.Clamp(track.FrameRate ?? 25, 1, MaxFrameRate);
        _reading = Task.Run(() => ReadAsync(tools, media, track, from, rate));
    }

    public int Width { get; }
    public int Height { get; }

    public bool HasEnded => _hasEnded;

    /// <summary>Кадров достаточно, чтобы начать показ без рывков.</summary>
    public bool IsReady => HasEnded || _frames.Reader.Count >= Capacity / 2;

    public bool IsEmpty => _frames.Reader.Count == 0;

    /// <summary>Самый поздний из кадров, которым пора быть на экране; null, если новых нет.</summary>
    public VideoFrame? Take(TimeSpan time)
    {
        VideoFrame? latest = null;
        while (_frames.Reader.TryPeek(out var next) && (next.Time <= time || latest is null && next.Time <= time + TimeSpan.FromMilliseconds(5)))
        {
            Recycle(latest);
            latest = TakeFirst();
        }

        return latest;
    }

    /// <summary>Первый кадр, каким бы ни было его время.</summary>
    public VideoFrame? TakeFirst() => _frames.Reader.TryRead(out var frame) ? frame : null;

    /// <summary>Отдаёт память показанного кадра для следующих.</summary>
    public void Recycle(VideoFrame? frame)
    {
        if (frame?.Pixels.Length == Width * Height * 4)
        {
            _spare.Add(frame.Pixels);
        }
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        // Пока процесс жив, Windows не даст удалить или заменить видео.
        _ = _reading.Wait(TimeSpan.FromSeconds(2));
    }

    private async Task ReadAsync(FfmpegTools tools, MediaInfo media, MediaTrack track, TimeSpan from, double rate)
    {
        try
        {
            // Большие кадры быстрее распаковывает видеокарта, у маленьких дольше её запуск.
            var isLarge = (track.Width ?? 0) * (double)(track.Height ?? 0) * rate > 1920.0 * 1088 * 31;
            var filter = $"fps={Number(rate)}:start_time=0,scale={Width}:{Height}:flags=bilinear,setsar=1";
            if (track.IsInterlaced)
            {
                filter = "bwdif=mode=send_frame:deint=interlaced," + filter;
            }

            if (track.IsHdr)
            {
                filter += "," + FfmpegCommand.HdrToSdr;
            }

            await ExternalProcess.ReadStreamAsync(
                tools.Ffmpeg,
                [
                    "-hide_banner", "-nostdin", "-v", "error",
                    .. isLarge ? (string[])["-hwaccel", "auto"] : [],
                    "-ss", Number(from.TotalSeconds), "-i", FfmpegTools.FileUrl(media.Path),
                    "-map", $"0:{track.Index}", "-vf", filter, "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1",
                ],
                stream => FillAsync(stream, from, rate),
                _cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or System.ComponentModel.Win32Exception)
        {
            // Видео закрыли, перемотали или файл пропал: просто больше нет кадров.
        }
        finally
        {
            _hasEnded = true;
        }
    }

    private async Task FillAsync(Stream stream, TimeSpan from, double rate)
    {
        var size = Width * Height * 4;
        for (var i = 0; ; i++)
        {
            var pixels = _spare.TryTake(out var used) ? used : GC.AllocateUninitializedArray<byte>(size);
            if (await stream.ReadAtLeastAsync(pixels, size, throwOnEndOfStream: false, _cancellation.Token).ConfigureAwait(false) < size)
            {
                return;
            }

            var frame = new VideoFrame(from + TimeSpan.FromSeconds(i / rate), Width, Height, pixels);
            await _frames.Writer.WriteAsync(frame, _cancellation.Token).ConfigureAwait(false);
        }
    }

    private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
