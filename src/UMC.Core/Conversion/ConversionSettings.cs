// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Conversion;

public enum ConversionMode
{
    /// <summary>Дорожки только копируются.</summary>
    Lossless,

    /// <summary>Видеокарта на самой высокой скорости.</summary>
    Fast,

    /// <summary>Что можно, копируется; остальное кодирует видеокарта.</summary>
    Balanced,

    /// <summary>Кодирует процессор: дольше, но файл меньше и чище.</summary>
    Best,
}

public enum SubtitleHandling
{
    Keep,

    /// <summary>Нарисовать на кадрах.</summary>
    Burn,

    /// <summary>Сохранить рядом отдельным файлом SRT.</summary>
    SideFile,

    Remove,
}

/// <summary>Правая панель конвертера. Одни настройки могут применяться ко многим файлам.</summary>
public sealed record ConversionSettings
{
    public Container Container { get; init; } = Container.Mp4;
    public ConversionMode Mode { get; init; } = ConversionMode.Balanced;

    /// <summary>null — копировать, если можно.</summary>
    public VideoCodec? VideoCodec { get; init; }

    /// <summary>null — выбрать автоматически.</summary>
    public VideoDevice? Device { get; init; }

    /// <summary>Качество по шкале x264 (CRF).</summary>
    public int Quality { get; init; } = 21;

    /// <summary>Битрейт видео в кбит/с; null — размер определяет <see cref="Quality"/>.</summary>
    public int? VideoKbps { get; init; }

    /// <summary>Вписать кадр в 16:9 такой высоты: 2160, 1080, 720, 480. Маленькое видео не увеличивается.</summary>
    public int? MaxHeight { get; init; }

    public double? FrameRate { get; init; }

    /// <summary>null — копировать, если можно.</summary>
    public AudioCodec? AudioCodec { get; init; }

    public int AudioKbps { get; init; } = 192;

    /// <summary>2 или 6; null — как в исходнике.</summary>
    public int? Channels { get; init; }

    public SubtitleHandling Subtitles { get; init; }
}

public enum TrackAction
{
    Auto,
    Copy,
    Encode,

    /// <summary>Только для субтитров.</summary>
    Burn,

    /// <summary>Только для субтитров.</summary>
    SideFile,
}

/// <summary>Что пользователь выбрал для отдельной дорожки.</summary>
public sealed record TrackChoice(bool Include = true, TrackAction Action = TrackAction.Auto);
