// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Buffers.Binary;
using System.Globalization;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Playback;

/// <summary>Звук видео, начиная с заданного места. Он же задаёт время: по нему подстраиваются кадры.</summary>
internal sealed class SoundStream : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly IAudioOutput _output;
    private readonly TimeSpan _from;
    private readonly double _speed;
    private readonly Task _reading;
    private long _written;
    private volatile bool _hasEnded;
    private volatile bool _isBroken;
    private volatile float _volume;

    public SoundStream(FfmpegTools tools, MediaInfo media, MediaTrack track, TimeSpan from, double speed, double volume, IAudioOutput output)
    {
        _output = output;
        _from = from;
        _speed = speed;
        Volume = volume;
        _reading = Task.Run(() => ReadAsync(tools, media, track));
    }

    /// <summary>От 0 до 1.</summary>
    public double Volume
    {
        // Слух воспринимает громкость нелинейно.
        set => _volume = (float)(value * value);
    }

    public bool IsReady => _hasEnded || Interlocked.Read(ref _written) > IAudioOutput.ChunkSize * 2;

    /// <summary>Место в видео, которое сейчас звучит; null, если звук закончился раньше видео или пропал.</summary>
    public TimeSpan? Position
    {
        get
        {
            if (_isBroken)
            {
                return null;
            }

            var played = _output.Played;
            return _hasEnded && played.TotalSeconds * IAudioOutput.BytesPerSecond >= Interlocked.Read(ref _written) - IAudioOutput.ChunkSize
                ? null
                : _from + played * _speed;
        }
    }

    public void Pause() => _output.Pause();

    public void Resume() => _output.Resume();

    public void Dispose()
    {
        _cancellation.Cancel();
        _output.Dispose();
        _ = _reading.Wait(TimeSpan.FromSeconds(2));
    }

    private async Task ReadAsync(FfmpegTools tools, MediaInfo media, MediaTrack track)
    {
        try
        {
            var start = _from - track.Delay;
            var filter = "aresample=async=1:first_pts=0";
            if (Math.Abs(_speed - 1) > 0.001)
            {
                filter += ",atempo=" + _speed.ToString(CultureInfo.InvariantCulture);
            }

            await ExternalProcess.ReadStreamAsync(
                tools.Ffmpeg,
                [
                    "-hide_banner", "-nostdin", "-v", "error",
                    // Дорожка из другого файла может начинаться позже видео: до этого места будет тишина.
                    start < TimeSpan.Zero ? "-itsoffset" : "-ss",
                    start.Duration().TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture),
                    "-i", FfmpegTools.FileUrl(track.External?.Path ?? media.Path),
                    "-map", $"0:{track.External?.StreamIndex ?? track.Index}", "-af", filter,
                    "-ac", "2", "-ar", IAudioOutput.SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1",
                ],
                PlayAsync,
                _cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException or System.ComponentModel.Win32Exception)
        {
            // Плеер закрыли, или устройство отключили: дальше видео идёт по часам.
            _isBroken = true;
        }
        finally
        {
            _hasEnded = true;
        }
    }

    private async Task PlayAsync(Stream stream)
    {
        var buffer = new byte[IAudioOutput.ChunkSize];
        int read;
        do
        {
            read = await stream.ReadAtLeastAsync(buffer, IAudioOutput.ChunkSize, throwOnEndOfStream: false, _cancellation.Token).ConfigureAwait(false);
            read = read / 4 * 4;
            Scale(buffer.AsSpan(0, read), _volume);
            while (read > 0 && !_output.TryWrite(buffer.AsSpan(0, read)))
            {
                await Task.Delay(10, _cancellation.Token).ConfigureAwait(false);
            }

            Interlocked.Add(ref _written, read);
        }
        while (read == IAudioOutput.ChunkSize);
    }

    private static void Scale(Span<byte> samples, float volume)
    {
        for (var i = 0; i < samples.Length; i += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(samples[i..]);
            BinaryPrimitives.WriteInt16LittleEndian(samples[i..], (short)(sample * volume));
        }
    }
}
