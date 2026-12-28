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
    // У моно дорожки каналы одинаковые, второй массив был бы копией первого.
    private (sbyte High, sbyte Low)[]? _left;
    private (sbyte High, sbyte Low)[]? _right;
    private readonly int[] _levels = new int[129];
    private volatile int _count;
    private int _heard;

    /// <summary>Сколько отрезков уже прочитано.</summary>
    public int Count => _count;

    /// <summary>В дорожке два разных канала: уровень звука можно рисовать по отдельности.</summary>
    public bool IsStereo => _left is not null;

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
    /// <param name="channel">0 — громче из каналов, 1 — левый, 2 — правый.</param>
    public (double High, double Low) Between(double fromSeconds, double toSeconds, int channel = 0)
    {
        var peaks = channel switch
        {
            1 => _left ?? _peaks,
            2 => _right ?? _peaks,
            _ => _peaks,
        };
        var from = Math.Max(0, (int)(fromSeconds * PeaksPerSecond));
        var to = Math.Min(Math.Min(_count, peaks.Length), Math.Max(from + 1, (int)Math.Ceiling(toSeconds * PeaksPerSecond)));
        from = Math.Min(from, to);
        int high = 0, low = 0;
        for (var i = from; i < to; i++)
        {
            high = Math.Max(high, peaks[i].High);
            low = Math.Min(low, peaks[i].Low);
        }

        return (high / 127.0, low / -128.0);
    }

    /// <summary>Моно: оба канала одинаковые.</summary>
    internal void Add(short high, short low) => Add(high, low, high, low);

    /// <summary>Отрезок звука: наибольшее отклонение каждого канала.</summary>
    internal void Add(short high, short low, short rightHigh, short rightLow)
    {
        if (_count == _peaks.Length)
        {
            // Длительность в файле была меньше настоящей.
            var larger = new (sbyte, sbyte)[_peaks.Length * 2];
            _peaks.CopyTo(larger, 0);
            _peaks = larger;

            if (_left is not null)
            {
                Array.Resize(ref _left, _peaks.Length);
            }

            if (_right is not null)
            {
                Array.Resize(ref _right, _peaks.Length);
            }
        }

        if (_left is null && (rightHigh != high || rightLow != low))
        {
            // Первый отрезок, где каналы разошлись: дальше храним их по отдельности.
            _left = new (sbyte, sbyte)[_peaks.Length];
            _right = new (sbyte, sbyte)[_peaks.Length];
            for (var i = 0; i < _count; i++)
            {
                (_left[i], _right[i]) = (_peaks[i], _peaks[i]);
            }
        }

        if (_left is not null && _right is not null)
        {
            _left[_count] = ((sbyte)(high >> 8), (sbyte)(low >> 8));
            _right[_count] = ((sbyte)(rightHigh >> 8), (sbyte)(rightLow >> 8));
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
        // У стерео читаются оба канала: по ним рисуется уровень звука L и R. Моно не раздваивается —
        // иначе ffmpeg убавил бы каждый канал на 3 дБ и волна стала бы тише, чем есть.
        var channels = track.Channels is > 1 ? 2 : 1;
        await ExternalProcess.ReadStreamAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error", "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-ac", channels.ToString(CultureInfo.InvariantCulture), "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
                // Дорожка может начинаться позже видео, а внутри неё бывают пропуски.
                "-af", "aresample=async=1:first_pts=0", "-f", "s16le", "pipe:1",
            ],
            stream => FillAsync(stream, waveform, channels, cancellationToken),
            cancellationToken,
            // Чтение уступает процессор плееру и конвертеру.
            new PauseSwitch()).ConfigureAwait(false);
    }

    private static async Task FillAsync(Stream stream, Waveform waveform, int channels, CancellationToken cancellationToken)
    {
        // Кадр — столько каналов по два байта.
        var Frame = channels * sizeof(short);
        var buffer = ArrayPool<byte>.Shared.Rent(SamplesPerPeak * Frame * 256);
        try
        {
            var size = SamplesPerPeak * Frame;
            var length = buffer.Length / size * size;
            int read;
            do
            {
                read = await stream.ReadAtLeastAsync(buffer.AsMemory(0, length), length, throwOnEndOfStream: false, cancellationToken)
                    .ConfigureAwait(false);
                for (var i = 0; i + size <= read; i += size)
                {
                    AddPeak(buffer.AsSpan(i, size), waveform, channels);
                }
            }
            while (read == length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void AddPeak(ReadOnlySpan<byte> bytes, Waveform waveform, int channels)
    {
        var samples = MemoryMarshal.Cast<byte, short>(bytes);
        if (channels == 1)
        {
            short one = 0, low = 0;
            foreach (var sample in samples)
            {
                one = Math.Max(one, sample);
                low = Math.Min(low, sample);
            }

            waveform.Add(one, low);
            return;
        }

        short high = 0, quiet = 0, rightHigh = 0, rightLow = 0;
        for (var i = 0; i + 1 < samples.Length; i += 2)
        {
            high = Math.Max(high, samples[i]);
            quiet = Math.Min(quiet, samples[i]);
            rightHigh = Math.Max(rightHigh, samples[i + 1]);
            rightLow = Math.Min(rightLow, samples[i + 1]);
        }

        waveform.Add(high, quiet, rightHigh, rightLow);
    }
}
