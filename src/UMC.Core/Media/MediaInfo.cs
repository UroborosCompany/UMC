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

/// <summary>Дорожка лежит в другом файле. Текстовые субтитры сюда не попадают: их хранит <see cref="AddedSubtitle"/>.</summary>
/// <param name="StreamIndex">Номер потока в том файле.</param>
public sealed record ExternalTrack(string Path, int StreamIndex);

/// <summary>Дорожка файла. Поля, которых нет у данного вида дорожки или нет в файле, равны null.</summary>
public sealed record MediaTrack
{
    /// <summary>Номер потока в исходном файле. У дорожек из других файлов – следующий свободный.</summary>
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

    /// <summary>Поворот, записанный в файле: на столько градусов плеер поворачивает кадр сам.</summary>
    public int Turn { get; init; }

    /// <summary>Как цвет переведён в яркость и цветность, например «bt709»; null, если в файле не записано.</summary>
    public string? ColorSpace { get; init; }

    /// <summary>На сколько кадров порядок хранения может отличаться от порядка показа.</summary>
    public int ReorderedFrames { get; init; }

    /// <summary>Отпечаток настроек кодировщика: дорожки с разными настройками склеить копированием нельзя.</summary>
    public string? SetupHash { get; init; }

    public int? Channels { get; init; }
    public string? ChannelLayout { get; init; }
    public int? SampleRate { get; init; }

    /// <summary>Сколько в дорожке субтитров строк; null, если в файле это не записано.</summary>
    public int? LineCount { get; init; }

    /// <summary>Свои субтитры, которых в исходном файле нет; null у обычных дорожек.</summary>
    public AddedSubtitle? Added { get; init; }

    /// <summary>Где взять дорожку, если она не из исходного файла; null у обычных.</summary>
    public ExternalTrack? External { get; init; }

    /// <summary>На сколько позже начинать дорожку из другого файла; меньше нуля – раньше.</summary>
    public TimeSpan Delay { get; init; }

    /// <summary>Язык или название изменил пользователь, их нужно записать в результат.</summary>
    public bool IsRenamed { get; init; }

    /// <summary>В исходном файле этой дорожки нет.</summary>
    public bool IsForeign => Added is not null || External is not null;

    /// <summary>Имя файла, из которого добавлена дорожка; null у обычных.</summary>
    public string? ForeignName => Added?.Name ?? (External is { } external ? System.IO.Path.GetFileName(external.Path) : null);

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

    /// <summary>Время первого кадра по часам файла. У записей эфира и камер оно не равно нулю.</summary>
    public TimeSpan StartTime { get; init; }

    /// <summary>Общий битрейт файла в битах в секунду.</summary>
    public long? BitRate { get; init; }

    public required IReadOnlyList<MediaTrack> Tracks { get; init; }

    /// <summary>Файл и все другие файлы, из которых взяты дорожки.</summary>
    public IEnumerable<string> Files => Tracks.Select(t => t.External?.Path).OfType<string>().Prepend(Path).Distinct();

    /// <summary>Тот же файл, к которому последней дорожкой добавлены свои субтитры.</summary>
    /// <param name="language">Код языка из трёх букв; null — не указан.</param>
    public MediaInfo With(AddedSubtitle subtitle, string? language) =>
        With(new MediaTrack { Index = 0, Kind = TrackKind.Subtitle, Codec = subtitle.Codec, Language = language, Added = subtitle });

    /// <summary>Тот же файл, где дорожка с таким же номером заменена.</summary>
    public MediaInfo Change(MediaTrack track) => this with { Tracks = [.. Tracks.Select(t => t.Index == track.Index ? track : t)] };

    public MediaInfo Without(int index) => this with { Tracks = [.. Tracks.Where(t => t.Index != index)] };

    /// <summary>Тот же файл с ещё одной дорожкой.</summary>
    /// <param name="track">Номер ей даётся новый.</param>
    /// <param name="after">После дорожки с каким номером её поставить; null – в конец.</param>
    public MediaInfo With(MediaTrack track, int? after = null)
    {
        var tracks = Tracks.ToList();
        var place = after is null ? tracks.Count : tracks.FindIndex(t => t.Index == after) + 1;
        tracks.Insert(place, track with { Index = tracks.Max(t => t.Index) + 1 });
        return this with { Tracks = tracks };
    }
}

/// <summary>Файл не удалось прочитать как видео или звук.</summary>
public sealed class MediaReadException(string path, string log)
    : Exception($"Cannot read media file: {path}")
{
    public string Path { get; } = path;

    /// <summary>Что ответил ffprobe.</summary>
    public string Log { get; } = log;
}
