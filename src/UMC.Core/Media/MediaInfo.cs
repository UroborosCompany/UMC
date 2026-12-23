// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Media;

public enum TrackKind
{
    Video,
    Audio,
    Subtitle,

    /// <summary>Обложка: формально видео из одного кадра, перекодировать её нельзя.</summary>
    Cover,

    /// <summary>Вложение, например шрифт для субтитров ASS.</summary>
    Attachment,

    /// <summary>Служебные данные (таймкод, телеметрия камеры).</summary>
    Data,
}

/// <summary>Дорожка файла. Поля, которых нет у данного вида дорожки или нет в файле, равны null.</summary>
public sealed record MediaTrack
{
    /// <summary>Номер потока в исходном файле.</summary>
    public required int Index { get; init; }

    public required TrackKind Kind { get; init; }

    /// <summary>Имя кодека в FFmpeg: h264, hevc, aac, ass…</summary>
    public required string Codec { get; init; }

    public string? Language { get; init; }
    public string? Title { get; init; }
    public bool IsDefault { get; init; }
    public bool IsForced { get; init; }
    public TimeSpan? Duration { get; init; }

    /// <summary>Битрейт в битах в секунду.</summary>
    public long? BitRate { get; init; }

    /// <summary>Битрейт в файле не записан и вычислен по общему битрейту файла.</summary>
    public bool IsBitRateEstimated { get; init; }

    /// <summary>Ширина на экране: поворот видео с телефона уже учтён.</summary>
    public int? Width { get; init; }

    /// <inheritdoc cref="Width"/>
    public int? Height { get; init; }

    /// <summary>Ширина точки к её высоте. У DVD и DV точки не квадратные.</summary>
    public double PixelRatio { get; init; } = 1;
    public double? FrameRate { get; init; }
    public int? BitDepth { get; init; }

    /// <summary>Чересстрочное видео (DVD, DV, эфир): при перекодировании полосы нужно убрать.</summary>
    public bool IsInterlaced { get; init; }

    public bool IsHdr { get; init; }

    public int? Channels { get; init; }
    public string? ChannelLayout { get; init; }
    public int? SampleRate { get; init; }

    /// <summary>Сколько в дорожке субтитров строк; null, если в файле это не записано.</summary>
    public int? LineCount { get; init; }

    /// <summary>Свои субтитры, которых в исходном файле нет; null у обычных дорожек.</summary>
    public AddedSubtitle? Added { get; init; }

    public bool IsTextSubtitle => Kind == TrackKind.Subtitle && Codec is "subrip" or "ass" or "ssa" or "webvtt" or "mov_text" or "text";

    /// <summary>Субтитры-картинки с дисков и из эфира.</summary>
    public bool IsImageSubtitle => Kind == TrackKind.Subtitle && Codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle" or "xsub";
}

public sealed record MediaInfo
{
    public required string Path { get; init; }

    /// <summary>Имя формата в FFmpeg, например «matroska,webm».</summary>
    public required string Format { get; init; }

    public required long Size { get; init; }
    public TimeSpan? Duration { get; init; }

    /// <summary>Общий битрейт файла в битах в секунду.</summary>
    public long? BitRate { get; init; }

    public required IReadOnlyList<MediaTrack> Tracks { get; init; }

    /// <summary>Тот же файл, к которому последней дорожкой добавлены свои субтитры.</summary>
    /// <param name="language">Код языка из трёх букв; null — не указан.</param>
    public MediaInfo With(AddedSubtitle subtitle, string? language) => this with
    {
        Tracks =
        [
            .. Tracks,
            new MediaTrack
            {
                Index = Tracks.Max(t => t.Index) + 1,
                Kind = TrackKind.Subtitle,
                Codec = subtitle.HasStyles ? "ass" : "subrip",
                Language = language,
                Added = subtitle,
            },
        ],
    };
}

/// <summary>Файл не удалось прочитать как видео или звук.</summary>
public sealed class MediaReadException(string path, string log)
    : Exception($"Cannot read media file: {path}")
{
    public string Path { get; } = path;

    /// <summary>Что ответил ffprobe.</summary>
    public string Log { get; } = log;
}
