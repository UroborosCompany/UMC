// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Playback;

/// <summary>Звуковое устройство: 48 кГц, два канала, 16 бит. Открывается на паузе.</summary>
public interface IAudioOutput : IDisposable
{
    const int SampleRate = 48_000;
    const int BytesPerSecond = SampleRate * 4;

    /// <summary>Наибольший кусок звука, 40 мс.</summary>
    const int ChunkSize = BytesPerSecond / 25;

    /// <summary>Сколько уже прозвучало.</summary>
    TimeSpan Played { get; }

    /// <summary>Ставит звук в очередь.</summary>
    /// <param name="samples">Не больше <see cref="ChunkSize"/>.</param>
    /// <returns>false, если очередь заполнена.</returns>
    /// <exception cref="IOException">Устройство отключили.</exception>
    bool TryWrite(ReadOnlySpan<byte> samples);

    void Pause();

    void Resume();
}
