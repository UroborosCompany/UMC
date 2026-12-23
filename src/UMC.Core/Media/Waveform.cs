// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Громкость звука по времени. Заполняется постепенно, рисовать готовую часть можно сразу.</summary>
public sealed class Waveform(TimeSpan duration)
{
    public const int PeaksPerSecond = 400;

    private (sbyte High, sbyte Low)[] _peaks = new (sbyte, sbyte)[(int)(duration.TotalSeconds * PeaksPerSecond) + PeaksPerSecond];
    private readonly int[] _levels = new int[129];
    private volatile int _count;
    private int _heard;

    /// <summary>Сколько отрезков уже прочитано.</summary>
    public int Count => _count;

    /// <summary>
    /// Громкость, от 0 до 1, выше которой только два процента звука. Мерить по самому громкому месту нельзя:
    /// после одного взрыва разговоры превратились бы в тонкую полоску.
    /// </summary>
    public double Loudness
    {
        get
        {
            var level = _levels.Length - 1;
            for (var louder = 0; level > 0 && (louder += _levels[level]) <= _heard * 0.02; level--)
            {
            }

            return level / 128.0;
        }
    }

    /// <summary>Наибольшее отклонение вверх и вниз на участке, от 0 до 1.</summary>
    public (double High, double Low) Between(double fromSeconds, double toSeconds)
    {
        var peaks = _peaks;
        var from = Math.Max(0, (int)(fromSeconds * PeaksPerSecond));
        var to = Math.Min(Math.Min(_count, peaks.Length), Math.Max(from + 1, (int)Math.Ceiling(toSeconds * PeaksPerSecond)));
        int high = 0, low = 0;
        for (var i = from; i < to; i++)
        {
            high = Math.Max(high, peaks[i].High);
            low = Math.Min(low, peaks[i].Low);
        }

        return (high / 127.0, low / -128.0);
    }

    internal void Add(short high, short low)
    {
        if (_count == _peaks.Length)
        {
            // Длительность в файле была меньше настоящей.
            var larger = new (sbyte, sbyte)[_peaks.Length * 2];
            _peaks.CopyTo(larger, 0);
            _peaks = larger;
        }

        var peak = _peaks[_count] = ((sbyte)(high >> 8), (sbyte)(low >> 8));
        var level = Math.Max(peak.High, -peak.Low);
        _levels[level]++;
        // Полная тишина не считается: её бывает больше половины дорожки.
        _heard += level > 1 ? 1 : 0;
        _count++;
    }
}

/// <summary>Читает звуковую дорожку и строит по ней волну.</summary>
public sealed class WaveformReader(FfmpegTools tools)
{
    private const int SampleRate = 8000;
    private const int SamplesPerPeak = SampleRate / Waveform.PeaksPerSecond;

    /// <summary>Заполняет волну. Часовой фильм читается около минуты.</summary>
    public async Task ReadAsync(MediaInfo media, MediaTrack track, Waveform waveform, CancellationToken cancellationToken = default)
    {
        await ExternalProcess.ReadStreamAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error", "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
                // Дорожка может начинаться позже видео, а внутри неё бывают пропуски.
                "-af", "aresample=async=1:first_pts=0", "-f", "s16le", "pipe:1",
            ],
            stream => FillAsync(stream, waveform, cancellationToken),
            cancellationToken,
            // Чтение уступает процессор плееру и конвертеру.
            new PauseSwitch()).ConfigureAwait(false);
    }

    private static async Task FillAsync(Stream stream, Waveform waveform, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(SamplesPerPeak * sizeof(short) * 256);
        try
        {
            var size = SamplesPerPeak * sizeof(short);
            var length = buffer.Length / size * size;
            int read;
            do
            {
                read = await stream.ReadAtLeastAsync(buffer.AsMemory(0, length), length, throwOnEndOfStream: false, cancellationToken)
                    .ConfigureAwait(false);
                for (var i = 0; i + size <= read; i += size)
                {
                    AddPeak(buffer.AsSpan(i, size), waveform);
                }
            }
            while (read == length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void AddPeak(ReadOnlySpan<byte> bytes, Waveform waveform)
    {
        short high = 0, low = 0;
        foreach (var sample in MemoryMarshal.Cast<byte, short>(bytes))
        {
            high = Math.Max(high, sample);
            low = Math.Min(low, sample);
        }

        waveform.Add(high, low);
    }
}
