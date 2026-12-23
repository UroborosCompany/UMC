// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace UMC.Core.Playback;

/// <summary>Звук через стандартное устройство Windows.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WaveOutput : IAudioOutput
{
    private const int BufferCount = 6;
    private const uint DefaultDevice = uint.MaxValue;
    private const uint HeaderDone = 1;
    private const uint HeaderPrepared = 2;
    private const uint HeaderQueued = 0x10;
    private const uint TimeInSamples = 2;
    private const uint TimeInBytes = 4;

    private readonly Lock _lock = new();
    private Header* _headers;
    private nint _device;

    private WaveOutput()
    {
        _headers = (Header*)NativeMemory.AllocZeroed(BufferCount, (nuint)sizeof(Header));
        for (var i = 0; i < BufferCount; i++)
        {
            _headers[i].Data = (byte*)NativeMemory.Alloc(IAudioOutput.ChunkSize);
        }
    }

    public TimeSpan Played
    {
        get
        {
            lock (_lock)
            {
                var time = new Time { Type = TimeInSamples };
                if (_device == 0 || waveOutGetPosition(_device, ref time, (uint)sizeof(Time)) != 0)
                {
                    return TimeSpan.Zero;
                }

                // Драйвер вправе ответить в других единицах.
                return time.Type switch
                {
                    TimeInSamples => TimeSpan.FromSeconds((double)time.Value / IAudioOutput.SampleRate),
                    TimeInBytes => TimeSpan.FromSeconds((double)time.Value / IAudioOutput.BytesPerSecond),
                    _ => TimeSpan.FromMilliseconds(time.Value),
                };
            }
        }
    }

    /// <returns>null, если звукового устройства нет или оно занято.</returns>
    public static WaveOutput? Open()
    {
        var output = new WaveOutput();
        var format = new Format
        {
            Tag = 1,
            Channels = 2,
            SampleRate = IAudioOutput.SampleRate,
            BytesPerSecond = IAudioOutput.BytesPerSecond,
            BlockSize = 4,
            BitsPerSample = 16,
        };
        if (waveOutOpen(out output._device, DefaultDevice, in format, 0, 0, 0) != 0)
        {
            output._device = 0;
            output.Dispose();
            return null;
        }

        output.Pause();
        return output;
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_device != 0)
            {
                _ = waveOutPause(_device);
            }
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (_device != 0)
            {
                _ = waveOutRestart(_device);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_device != 0)
            {
                _ = waveOutReset(_device);
                for (var i = 0; i < BufferCount; i++)
                {
                    if ((_headers[i].Flags & HeaderPrepared) != 0)
                    {
                        _ = waveOutUnprepareHeader(_device, _headers + i, (uint)sizeof(Header));
                    }
                }

                _ = waveOutClose(_device);
                _device = 0;
            }

            if (_headers != null)
            {
                for (var i = 0; i < BufferCount; i++)
                {
                    NativeMemory.Free(_headers[i].Data);
                }

                NativeMemory.Free(_headers);
                _headers = null;
            }
        }
    }

    public bool TryWrite(ReadOnlySpan<byte> samples)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_device == 0, this);
            for (var i = 0; i < BufferCount; i++)
            {
                var header = _headers + i;
                if ((header->Flags & HeaderQueued) != 0 || ((header->Flags & HeaderPrepared) != 0 && (header->Flags & HeaderDone) == 0))
                {
                    continue;
                }

                if ((header->Flags & HeaderPrepared) != 0)
                {
                    _ = waveOutUnprepareHeader(_device, header, (uint)sizeof(Header));
                }

                samples.CopyTo(new Span<byte>(header->Data, IAudioOutput.ChunkSize));
                header->Length = (uint)samples.Length;
                header->Flags = 0;
                if (waveOutPrepareHeader(_device, header, (uint)sizeof(Header)) != 0
                    || waveOutWrite(_device, header, (uint)sizeof(Header)) != 0)
                {
                    // Наушники отключили. Без звука плеер продолжит по часам.
                    throw new IOException("The audio device is gone.");
                }

                return true;
            }

            return false;
        }
    }

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutOpen(out nint device, uint id, in Format format, nint callback, nint instance, uint flags);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutPrepareHeader(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutUnprepareHeader(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutWrite(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutPause(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutRestart(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutReset(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutClose(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutGetPosition(nint device, ref Time time, uint size);

    /// <summary>WAVEFORMATEX.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format
    {
        public ushort Tag;
        public ushort Channels;
        public uint SampleRate;
        public uint BytesPerSecond;
        public ushort BlockSize;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    /// <summary>WAVEHDR.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public byte* Data;
        public uint Length;
        public uint Recorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    /// <summary>MMTIME.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Time
    {
        public uint Type;
        public uint Value;
        public uint Rest;
    }
}
