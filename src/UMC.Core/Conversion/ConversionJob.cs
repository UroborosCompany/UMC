// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Media;

namespace UMC.Core.Conversion;

public enum Container
{
    Mp4,
    Mkv,
    Mov,
    WebM,
    Avi,
    Ts,

    /// <summary>Только звук.</summary>
    Mp3,

    /// <summary>Только звук, без потерь.</summary>
    Flac,
}

public enum VideoCodec
{
    H264,
    H265,
    Av1,
    Vp9,
}

/// <summary>Чем кодировать видео.</summary>
public enum VideoDevice
{
    Cpu,

    /// <summary>NVENC.</summary>
    Nvidia,

    /// <summary>AMF.</summary>
    Amd,

    /// <summary>Quick Sync.</summary>
    Intel,
}

public enum AudioCodec
{
    Aac,
    Opus,
    Ac3,
    Mp3,
    Flac,
}

public enum SubtitleCodec
{
    /// <summary>Текст для MP4 и MOV.</summary>
    MovText,
    Srt,
    Ass,
    WebVtt,
}

public enum EncodingSpeed
{
    Fast,
    Balanced,
    Best,
}

/// <summary>Чем управляет пользователь: качеством картинки или размером файла.</summary>
public abstract record RateControl
{
    private RateControl()
    {
    }

    /// <summary>
    /// Постоянное качество по шкале CRF кодировщика x264: чем меньше число, тем лучше картинка и больше файл.
    /// Для других кодеков и видеокарт число пересчитывается в их шкалу.
    /// </summary>
    public sealed record Quality(int Value) : RateControl;

    /// <summary>Средний битрейт в кбит/с: размер файла известен заранее.</summary>
    public sealed record Bitrate(int Kbps) : RateControl;
}

public readonly record struct FrameSize(int Width, int Height);

/// <summary>Что сделать с одной дорожкой исходника. Дорожки без плана в результат не попадают.</summary>
public abstract record TrackPlan(int SourceIndex);

public sealed record CopyTrack(int SourceIndex) : TrackPlan(SourceIndex);

public sealed record EncodeVideo(
    int SourceIndex,
    VideoCodec Codec,
    RateControl Rate,
    EncodingSpeed Speed = EncodingSpeed.Balanced,
    VideoDevice Device = VideoDevice.Cpu) : TrackPlan(SourceIndex)
{
    /// <summary>Новый размер кадра; null — как в исходнике.</summary>
    public FrameSize? Size { get; init; }

    /// <summary>Новая частота кадров; null — как в исходнике.</summary>
    public double? FrameRate { get; init; }

    /// <summary>Номер дорожки субтитров исходника, которую нужно нарисовать на кадрах.</summary>
    public int? BurnedSubtitle { get; init; }
}

/// <param name="Kbps">Для FLAC не используется.</param>
/// <param name="Channels">Число каналов; null — как в исходнике.</param>
public sealed record EncodeAudio(int SourceIndex, AudioCodec Codec, int Kbps, int? Channels = null)
    : TrackPlan(SourceIndex);

public sealed record EncodeSubtitle(int SourceIndex, SubtitleCodec Codec) : TrackPlan(SourceIndex);

/// <summary>Субтитры, которые сохраняются отдельным файлом SRT.</summary>
public sealed record SubtitleFile(int SourceIndex, string Path);

public sealed record ConversionJob
{
    public required MediaInfo Source { get; init; }
    public required string OutputPath { get; init; }
    public required Container Container { get; init; }

    /// <summary>Дорожки результата в нужном порядке.</summary>
    public required IReadOnlyList<TrackPlan> Tracks { get; init; }

    public IReadOnlyList<SubtitleFile> SubtitleFiles { get; init; } = [];

    /// <summary>Номер звуковой дорожки исходника, которую плеер включит сам; null — как в исходнике.</summary>
    public int? DefaultAudio { get; init; }

    /// <summary>Номер дорожки субтитров, которую плеер включит сам; null — как в исходнике.</summary>
    public int? DefaultSubtitle { get; init; }

    /// <summary>Заменить файл, если он уже есть.</summary>
    public bool Overwrite { get; init; }

    /// <summary>Если видеокарта не справилась, повторить на процессоре.</summary>
    public bool FallBackToCpu { get; init; } = true;
}

/// <param name="Fraction">Доля готового от 0 до 1; null, если длительность исходника неизвестна.</param>
/// <param name="Speed">Во сколько раз быстрее воспроизведения.</param>
/// <param name="Size">Записано байт.</param>
public sealed record ConversionProgress(
    TimeSpan Position,
    double? Fraction,
    double? Speed,
    TimeSpan? Remaining,
    long? Size)
{
    /// <summary>Сколько кадров уже закодировано; null, если видео копируется или его нет.</summary>
    public long? Frame { get; init; }

    public double? FramesPerSecond { get; init; }

    /// <summary>Видеокарта не справилась, работу продолжает процессор.</summary>
    public bool FellBackToCpu { get; init; }
}

/// <param name="IsShorterThanSource">Результат заметно короче исходника: скорее всего, исходник обрывается.</param>
/// <param name="IsSourceDamaged">Часть исходника не прочиталась: в этих местах возможны рывки и помехи.</param>
/// <param name="FellBackToCpu">Видеокарта не справилась, видео закодировал процессор.</param>
/// <param name="Log">Предупреждения FFmpeg.</param>
/// <param name="OutputPath">Отличается от заказанного, если тот файл оказался занят или появился во время работы.</param>
public sealed record ConversionResult(
    string OutputPath,
    long Size,
    bool IsShorterThanSource,
    bool IsSourceDamaged,
    bool FellBackToCpu,
    string Log);

public enum ConversionError
{
    Unknown,
    InputNotFound,
    InputDamaged,

    /// <summary>Результат совпадает с исходником.</summary>
    OutputIsInput,
    OutputExists,
    AccessDenied,
    DiskFull,

    /// <summary>Кодировщик недоступен или не принял настройки.</summary>
    EncoderFailed,

    /// <summary>Дорожку такого вида нельзя положить в выбранный формат файла.</summary>
    TrackNotSupported,
}

/// <summary>Текст для пользователя подбирает интерфейс по <see cref="Error"/>.</summary>
public sealed class ConversionException(ConversionError error, string log = "", Exception? inner = null)
    : Exception($"Conversion failed: {error}", inner)
{
    public ConversionError Error { get; } = error;
    public string Log { get; } = log;
}
