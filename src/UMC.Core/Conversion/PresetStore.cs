// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Conversion;

public sealed record Preset(string Name, ConversionSettings Settings);

/// <summary>Готовые наборы настроек. Названия встроенных переводит интерфейс.</summary>
public static class BuiltInPresets
{
    public static ConversionSettings Tv { get; } =
        new() { VideoCodec = VideoCodec.H265, MaxHeight = 2160 };

    public static ConversionSettings Phone { get; } =
        new() { Mode = ConversionMode.Fast, VideoCodec = VideoCodec.H264, MaxHeight = 1080 };

    public static ConversionSettings Archive { get; } =
        new() { Container = Container.Mkv, Mode = ConversionMode.Lossless };

    public static ConversionSettings Web { get; } = new()
    {
        Container = Container.WebM,
        VideoCodec = VideoCodec.Av1,
        MaxHeight = 1080,
        AudioCodec = AudioCodec.Opus,
        AudioKbps = 128,
    };

    public static ConversionSettings Mp3 { get; } = new() { Container = Container.Mp3 };
}

/// <summary>Пресеты пользователя в одном файле JSON.</summary>
public sealed class PresetStore(string path)
{
    private readonly JsonFile<List<Preset>> _file = new(path);

    public IReadOnlyList<Preset> Load() => _file.Load();

    /// <summary>Добавляет пресет или заменяет пресет с тем же именем.</summary>
    public void Save(Preset preset) => _file.Save([.. Load().Where(p => p.Name != preset.Name), preset]);

    public void Delete(string name) => _file.Save([.. Load().Where(p => p.Name != name)]);
}
