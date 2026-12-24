// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.Core.Conversion;

public enum TrackDecision
{
    Copy,
    Encode,

    /// <summary>Субтитры будут нарисованы на кадрах.</summary>
    Burn,

    /// <summary>Субтитры сохранятся рядом отдельным файлом SRT.</summary>
    SideFile,

    /// <summary>Дорожка не войдёт в результат.</summary>
    Drop,

    /// <summary>С такими настройками файл сделать нельзя.</summary>
    Impossible,
}

/// <summary>Почему решение такое или на что обратить внимание. Текст подбирает интерфейс.</summary>
public enum PlanNote
{
    None,

    /// <summary>Формат файла не принимает эту дорожку без перекодирования.</summary>
    NeedsEncoding,

    /// <summary>Выбранный кодек не бывает в этом формате файла.</summary>
    CodecNotAllowed,

    /// <summary>Записать можно, но откроют не все плееры.</summary>
    FewPlayers,

    /// <summary>Субтитры сохранятся, но без оформления.</summary>
    StylesLost,

    /// <summary>Субтитры в виде картинок сохраняет только MKV; текстом их не записать.</summary>
    ImageSubtitles,

    /// <summary>Вшить в картинку можно только одну дорожку субтитров.</summary>
    OnlyOneBurned,

    /// <summary>В файле такого формата не бывает дорожек этого вида.</summary>
    KindNotAllowed,

    /// <summary>В звуковом файле может быть только одна дорожка.</summary>
    OnlyOneAudio,

    /// <summary>Яркость HDR будет пересчитана для обычного экрана.</summary>
    HdrToSdr,
}

/// <param name="Plan">Что делать; null, если дорожка не войдёт.</param>
public sealed record PlannedTrack(MediaTrack Source, TrackDecision Decision, TrackPlan? Plan, PlanNote Note);

public sealed record ConversionPlan(
    MediaInfo Source,
    Container Container,
    IReadOnlyList<PlannedTrack> Tracks,
    int? DefaultAudio)
{
    /// <summary>Номер дорожки субтитров, которую плеер включит сам; null — как в исходнике.</summary>
    public int? DefaultSubtitle { get; init; }

    /// <summary>
    /// Устройства, на которых можно кодировать видео. Если их несколько, очередь возьмёт то, что освободится первым.
    /// </summary>
    public IReadOnlyList<VideoDevice> Devices { get; init; } = [];

    /// <summary>Из каких кусков собрать файл; null — обычное преобразование. <see cref="Source"/> тогда описывает готовый ролик.</summary>
    public Montage? Montage { get; init; }

    /// <summary>Куски копируются без потерь: начало каждого сдвинется к ключевому кадру.</summary>
    public bool IsMontageCopied { get; init; }

    /// <summary>Все файлы, из которых читает задача.</summary>
    public IEnumerable<string> Files => Montage?.Files ?? Source.Files;

    /// <summary>Есть что записать, и нет дорожек, которые этому мешают.</summary>
    public bool CanStart =>
        Tracks.All(t => t.Decision != TrackDecision.Impossible)
        && Tracks.Any(t => t is { Plan: not null, Source.Kind: not (TrackKind.Cover or TrackKind.Attachment) });

    /// <summary>Устройство, которое будет кодировать видео; null, если видео не перекодируется.</summary>
    public VideoDevice? Device => Tracks.Select(t => t.Plan).OfType<EncodeVideo>().FirstOrDefault()?.Device;

    public ConversionPlan On(VideoDevice device) => this with
    {
        Tracks = [.. Tracks.Select(t => t.Plan is EncodeVideo video ? t with { Plan = video with { Device = device } } : t)],
    };

    /// <summary>Имена файлов SRT рядом с результатом: «Фильм.rus.srt».</summary>
    public IReadOnlyList<SubtitleFile> SubtitleFilesFor(string outputPath)
    {
        var stem = Path.Combine(Path.GetDirectoryName(outputPath) ?? "", Path.GetFileNameWithoutExtension(outputPath));
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. Tracks.Where(t => t.Decision == TrackDecision.SideFile).Select(t =>
            {
                var name = t.Source.Language is { Length: > 0 } language ? $"{stem}.{language}" : stem;
                var free = name;
                for (var n = 2; !used.Add(free); n++)
                {
                    free = $"{name}.{n}";
                }

                return new SubtitleFile(t.Source.Index, free + ".srt");
            }),
        ];
    }

    public ConversionJob ToJob(string outputPath, bool overwrite = false, bool fallBackToCpu = true)
    {
        if (!CanStart)
        {
            throw new InvalidOperationException("The plan has problems.");
        }

        return new ConversionJob
        {
            Source = Source,
            Montage = Montage,
            IsMontageCopied = IsMontageCopied,
            OutputPath = outputPath,
            Container = Container,
            Tracks = [.. Tracks.Select(t => t.Plan).OfType<TrackPlan>()],
            SubtitleFiles = SubtitleFilesFor(outputPath),
            DefaultAudio = DefaultAudio,
            DefaultSubtitle = DefaultSubtitle,
            Overwrite = overwrite,
            FallBackToCpu = fallBackToCpu,
        };
    }
}

/// <summary>Решает для каждой дорожки: копировать, перекодировать или убрать. Копирует всё, что можно.</summary>
/// <param name="encoders">Что умеют видеокарты этого компьютера.</param>
/// <param name="preferred">Какую видеокарту брать; null — ту, что свободна.</param>
public sealed class ConversionPlanner(EncoderSupport encoders, VideoDevice? preferred = null)
{
    private static readonly VideoDevice[] Cards = [VideoDevice.Nvidia, VideoDevice.Amd, VideoDevice.Intel];

    /// <param name="choices">Выбор для отдельных дорожек по их номеру в исходнике.</param>
    /// <param name="defaultAudio">Номер звуковой дорожки, которую плеер включит сам.</param>
    /// <param name="turn">Какой по счёту это файл из перекодируемых: разные файлы достаются разным видеокартам.</param>
    public ConversionPlan Plan(
        MediaInfo source,
        ConversionSettings settings,
        IReadOnlyDictionary<int, TrackChoice>? choices = null,
        int? defaultAudio = null,
        int turn = 0)
    {
        TrackChoice Choice(MediaTrack track) => choices?.GetValueOrDefault(track.Index) ?? new TrackChoice();

        var audio = source.Tracks.Where(t => t.Kind == TrackKind.Audio && Choice(t).Include).ToList();
        var chosen = audio.Find(t => t.Index == defaultAudio);
        // В звуковой файл помещается одна дорожка: берём ту, что включена по умолчанию.
        var single = chosen ?? audio.Find(t => t.IsDefault) ?? audio.FirstOrDefault();

        var burned = settings.Mode == ConversionMode.Lossless || ContainerRules.IsAudioOnly(settings.Container)
            ? null
            : source.Tracks.FirstOrDefault(t =>
                t.Kind == TrackKind.Subtitle && Choice(t).Include && WayFor(Choice(t), settings) == SubtitleHandling.Burn);
        IReadOnlyList<VideoDevice> devices = [];

        var tracks = source.Tracks.Select(track =>
        {
            var choice = Choice(track);
            if (!choice.Include)
            {
                return Drop(track);
            }

            return track.Kind switch
            {
                TrackKind.Video => PlanVideo(track, settings, choice.Action, burned, turn, out devices),
                TrackKind.Audio when ContainerRules.IsAudioOnly(settings.Container) && track != single =>
                    Drop(track, PlanNote.OnlyOneAudio),
                TrackKind.Audio when settings.Container == Container.Gif => Drop(track, PlanNote.KindNotAllowed),
                TrackKind.Audio => PlanAudio(track, settings, choice.Action),
                TrackKind.Subtitle => PlanSubtitle(track, settings, WayFor(choice, settings), burned),
                TrackKind.Cover when ContainerRules.HoldsCover(settings.Container) => Copy(track),
                TrackKind.Cover when settings.Container == Container.Mkv && track.Codec is "png" or "mjpeg" => Copy(track),
                // Шрифты для субтитров ASS.
                TrackKind.Attachment when settings.Container == Container.Mkv => Copy(track),
                _ => Drop(track, PlanNote.KindNotAllowed),
            };
        }).ToList();

        if (burned is not null && !tracks.Any(t => t.Plan is EncodeVideo { BurnedSubtitle: not null }))
        {
            // Рисовать не на чем: видео копируется по прямой просьбе или его нет.
            tracks = [.. tracks.Select(t => t.Decision == TrackDecision.Burn ? Drop(t.Source, PlanNote.KindNotAllowed) : t)];
        }

        return new ConversionPlan(source, settings.Container, tracks, chosen?.Index) { Devices = devices };
    }

    private PlannedTrack PlanVideo(
        MediaTrack track,
        ConversionSettings settings,
        TrackAction action,
        MediaTrack? burned,
        int turn,
        out IReadOnlyList<VideoDevice> devices)
    {
        devices = [];
        var container = settings.Container;
        if (ContainerRules.IsAudioOnly(container))
        {
            return Drop(track, PlanNote.KindNotAllowed);
        }

        if (settings.Mode == ConversionMode.Lossless || action == TrackAction.Copy)
        {
            return CopyOrFail(
                track,
                ContainerRules.PlaysVideo(container, track.Codec),
                ContainerRules.AcceptsVideo(container, track.Codec));
        }

        // GIF размером с фильм занял бы гигабайты.
        var isGif = container == Container.Gif;
        var size = FitInto(track, settings.MaxHeight ?? (isGif ? 480 : null));
        // 23,976 и 24 считаем одной частотой.
        var rate = (settings.FrameRate ?? (isGif && !(track.FrameRate <= 15) ? 15 : null)) is { } wanted
            && !(Math.Abs(wanted - (track.FrameRate ?? 0)) < 0.05)
            ? wanted
            : (double?)null;
        // Если исходник и так не больше заданного битрейта, перекодирование только испортит картинку.
        var tooBig = settings.VideoKbps is { } limit && !(track.BitRate <= limit * 1000L);

        if (action == TrackAction.Auto
            && size is null && rate is null && !tooBig && burned is null
            && ContainerRules.PlaysVideo(container, track.Codec)
            && (settings.VideoCodec is null || ContainerRules.SourceName(settings.VideoCodec.Value) == track.Codec))
        {
            return Copy(track);
        }

        var codec = settings.VideoCodec ?? DefaultVideo(track, container);
        var plays = ContainerRules.PlaysVideo(container, ContainerRules.SourceName(codec));
        // Старый MPEG-4 в MP4 откроют не все, но если его просят, значит, есть кому открыть.
        if (!plays && !(codec is VideoCodec.Mpeg4 or VideoCodec.Mpeg2 && ContainerRules.AcceptsVideo(container, ContainerRules.SourceName(codec))))
        {
            return new PlannedTrack(track, TrackDecision.Impossible, null, PlanNote.CodecNotAllowed);
        }

        devices = DevicesFor(codec, settings);
        return new PlannedTrack(
            track,
            TrackDecision.Encode,
            new EncodeVideo(
                track.Index,
                codec,
                settings.VideoKbps is { } kbps ? new RateControl.Bitrate(kbps) : new RateControl.Quality(settings.Quality),
                settings.Mode switch
                {
                    ConversionMode.Fast => EncodingSpeed.Fast,
                    ConversionMode.Best => EncodingSpeed.Best,
                    _ => EncodingSpeed.Balanced,
                },
                devices[turn % devices.Count])
            {
                BurnedSubtitle = burned?.Index,
                Size = size,
                FrameRate = rate,
            },
            track.IsHdr && !ContainerRules.HoldsHdr(codec) ? PlanNote.HdrToSdr
                : plays ? PlanNote.None
                : PlanNote.FewPlayers);
    }

    private static PlannedTrack PlanAudio(MediaTrack track, ConversionSettings settings, TrackAction action)
    {
        var container = settings.Container;
        if (settings.Mode == ConversionMode.Lossless || action == TrackAction.Copy)
        {
            return CopyOrFail(
                track,
                ContainerRules.PlaysAudio(container, track.Codec),
                ContainerRules.AcceptsAudio(container, track.Codec));
        }

        // Каналы только убавляем: из стерео настоящие 5.1 не получить.
        var channels = settings.Channels < track.Channels ? settings.Channels : null;
        if (action == TrackAction.Auto
            && channels is null
            && ContainerRules.PlaysAudio(container, track.Codec)
            && (settings.AudioCodec is null || ContainerRules.SourceName(settings.AudioCodec.Value) == track.Codec))
        {
            return Copy(track);
        }

        var codec = settings.AudioCodec is { } wanted
            && ContainerRules.PlaysAudio(container, ContainerRules.SourceName(wanted))
                ? wanted
                : ContainerRules.DefaultAudio(container);
        var most = codec switch
        {
            AudioCodec.Mp3 or AudioCodec.Mp2 or AudioCodec.Wma => 2,
            AudioCodec.Ac3 => 6,
            _ => 8,
        };
        if ((channels ?? track.Channels) > most)
        {
            channels = most;
        }

        return new PlannedTrack(
            track,
            TrackDecision.Encode,
            new EncodeAudio(track.Index, codec, settings.AudioKbps, channels),
            PlanNote.None);
    }

    private static SubtitleHandling WayFor(TrackChoice choice, ConversionSettings settings) => choice.Action switch
    {
        TrackAction.Burn => SubtitleHandling.Burn,
        TrackAction.SideFile => SubtitleHandling.SideFile,
        TrackAction.Copy or TrackAction.Encode => SubtitleHandling.Keep,
        _ => settings.Subtitles,
    };

    private static PlannedTrack PlanSubtitle(
        MediaTrack track,
        ConversionSettings settings,
        SubtitleHandling way,
        MediaTrack? burned)
    {
        var isText = track.IsTextSubtitle;
        var isImage = track.IsImageSubtitle;
        var hasStyles = track.Codec is "ass" or "ssa";
        var sideFile = isText
            ? new PlannedTrack(track, TrackDecision.SideFile, null, hasStyles ? PlanNote.StylesLost : PlanNote.None)
            : Drop(track, isImage ? PlanNote.ImageSubtitles : PlanNote.KindNotAllowed);

        // В звуковой файл и в режиме «Без потерь» рисовать не на чем.
        if (way == SubtitleHandling.Burn && settings.Mode != ConversionMode.Lossless && !ContainerRules.IsAudioOnly(settings.Container))
        {
            return track == burned
                ? new PlannedTrack(track, TrackDecision.Burn, null, PlanNote.None)
                : Drop(track, PlanNote.OnlyOneBurned);
        }

        switch (way)
        {
            case SubtitleHandling.Remove:
                return Drop(track);
            case SubtitleHandling.SideFile:
                return sideFile;
        }

        switch (settings.Container)
        {
            case Container.Mkv when track.Codec is "mov_text" or "text":
                return Encode(SubtitleCodec.Srt);

            case Container.Mkv when isText || track.Codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle":
                return Copy(track);

            case var c when ContainerRules.HoldsMovText(c) && track.Codec == "mov_text":
                return Copy(track);

            case var c when ContainerRules.HoldsMovText(c) && isText:
                return Encode(SubtitleCodec.MovText);

            case Container.WebM when track.Codec == "webvtt":
                return Copy(track);

            case Container.WebM when isText:
                return Encode(SubtitleCodec.WebVtt);

            // AVI, TS, WMV, звуковые и другие файлы субтитры не хранят. Картинки туда тоже не попадут.
            default:
                return sideFile;
        }

        PlannedTrack Encode(SubtitleCodec codec) => new(
            track,
            TrackDecision.Encode,
            new EncodeSubtitle(track.Index, codec),
            hasStyles ? PlanNote.StylesLost : PlanNote.None);
    }

    private IReadOnlyList<VideoDevice> DevicesFor(VideoCodec codec, ConversionSettings settings)
    {
        if (settings.Device is { } wanted)
        {
            return [encoders.Supports(wanted, codec) ? wanted : VideoDevice.Cpu];
        }

        var able = settings.Mode == ConversionMode.Best ? [] : Cards.Where(card => encoders.Supports(card, codec)).ToList();
        return able.Count == 0 ? [VideoDevice.Cpu]
            : preferred is { } first && able.Contains(first) ? [first]
            : able;
    }

    // H.264 на обычных устройствах бывает только 8-битным, поэтому HDR по умолчанию отдаём H.265.
    private static VideoCodec DefaultVideo(MediaTrack track, Container container) =>
        track.IsHdr && container != Container.M2ts && ContainerRules.PlaysVideo(container, "hevc")
            ? VideoCodec.H265
            : ContainerRules.DefaultVideo(container);

    /// <summary>Вписывает кадр в 16:9 заданной высоты (вертикальный — в 9:16). null, если он и так помещается.</summary>
    private static FrameSize? FitInto(MediaTrack track, int? maxHeight)
    {
        if (maxHeight is not { } shortBox || track is not { Width: { } width, Height: { } height })
        {
            return null;
        }

        var longBox = shortBox * 16.0 / 9;
        var scale = Math.Min(longBox / Math.Max(width, height), (double)shortBox / Math.Min(width, height));
        return scale >= 1 ? null : new FrameSize(Even(width * scale), Even(height * scale));

        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
    }

    private static PlannedTrack CopyOrFail(MediaTrack track, bool plays, bool accepts) =>
        plays ? Copy(track)
        : accepts ? new PlannedTrack(track, TrackDecision.Copy, new CopyTrack(track.Index), PlanNote.FewPlayers)
        : new PlannedTrack(track, TrackDecision.Impossible, null, PlanNote.NeedsEncoding);

    private static PlannedTrack Copy(MediaTrack track) =>
        new(track, TrackDecision.Copy, new CopyTrack(track.Index), PlanNote.None);

    private static PlannedTrack Drop(MediaTrack track, PlanNote note = PlanNote.None) =>
        new(track, TrackDecision.Drop, null, note);
}
