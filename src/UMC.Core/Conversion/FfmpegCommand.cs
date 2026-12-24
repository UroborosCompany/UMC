// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Conversion;

/// <summary>Превращает задание в аргументы ffmpeg.</summary>
public static class FfmpegCommand
{
    /// <summary>HDR без пересчёта яркости на обычном экране выглядит серым и блёклым.</summary>
    internal const string HdrToSdr = "zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,"
        + "zscale=t=bt709:m=bt709:r=tv,format=yuv420p";

    // Своя палитра у каждого кадра: общую ffmpeg подбирал бы, держа всё видео в памяти.
    private const string Palette = "split[gif1][gif2];[gif1]palettegen=stats_mode=single:reserve_transparent=0[colors];[gif2][colors]paletteuse=new=1";

    /// <param name="subtitlePaths">Куда писать <see cref="ConversionJob.SubtitleFiles"/>, в том же порядке.</param>
    /// <param name="extraFiles">Где лежат добавленные субтитры, обложки для MKV и шрифты: номер дорожки и путь.</param>
    public static IReadOnlyList<string> Build(
        ConversionJob job,
        string outputPath,
        IReadOnlyList<string>? subtitlePaths = null,
        IReadOnlyDictionary<int, string>? extraFiles = null)
    {
        ArgumentOutOfRangeException.ThrowIfZero(job.Tracks.Count);

        // Вшитый текст фильтр читает сам, остальные дорожки из других файлов — отдельные входы после видео.
        var inputs = job.Source.Tracks
            .Where(t => t.IsForeign
                && (job.Tracks.Any(p => p.SourceIndex == t.Index) || job.SubtitleFiles.Any(f => f.SourceIndex == t.Index)
                    || (t.External is not null && t == BurnedTrack(job))))
            .ToList();
        string Stream(int index) => inputs.FindIndex(t => t.Index == index) is >= 0 and var n
            ? $"{Number(n + 1)}:{Number(inputs[n].External?.StreamIndex ?? 0)}"
            : $"0:{index}";

        // Обложку в MKV кладут вложением. Обычным копированием она стала бы ещё одной видеодорожкой.
        var covers = CoversToAttach(job).ToList();
        var mapped = job.Tracks.Where(p => !covers.Exists(c => c.Index == p.SourceIndex)).ToList();

        List<string> args =
        [
            "-hide_banner", "-nostdin", "-y", "-loglevel", "level+warning",
            "-nostats", "-progress", "pipe:1",
            // В AVI нет времени показа кадров; без этого копирование в MKV и MP4 невозможно.
            "-fflags", "+genpts",
            "-i", FfmpegTools.FileUrl(job.Source.Path),
        ];
        foreach (var track in inputs)
        {
            args.AddRange(track.External is { } external
                ? [.. Shift(track.Delay), "-fflags", "+genpts", "-i", FfmpegTools.FileUrl(external.Path)]
                : ["-f", track.Added!.HasStyles ? "ass" : "srt", "-i", FfmpegTools.FileUrl(extraFiles![track.Index])]);
        }

        var imageBurn = ImageBurnGraph(job, Stream);
        if (imageBurn is not null)
        {
            args.AddRange(["-filter_complex", imageBurn]);
        }

        foreach (var plan in mapped)
        {
            args.AddRange(["-map", imageBurn is not null && plan is EncodeVideo ? "[burned]" : Stream(plan.SourceIndex)]);
        }

        for (var i = 0; i < mapped.Count; i++)
        {
            var source = job.Source.Tracks.Single(t => t.Index == mapped[i].SourceIndex);
            args.AddRange(TrackArguments(mapped[i], source, i, job, extraFiles));
            if (job.DefaultAudio is { } chosen && source.Kind == TrackKind.Audio)
            {
                args.AddRange([$"-disposition:{i}", source.Index == chosen ? "default" : "0"]);
            }
            else if (source is { Kind: TrackKind.Audio, External: not null })
            {
                // В своём файле она включалась сама, а здесь такая дорожка уже есть.
                args.AddRange([$"-disposition:{i}", "-default"]);
            }

            if (source.IsRenamed || (source.IsForeign && source.Kind != TrackKind.Attachment))
            {
                args.AddRange([$"-metadata:s:{i}", $"language={source.Language ?? "und"}", $"-metadata:s:{i}", $"title={source.Title}"]);
            }

            if (source.Kind == TrackKind.Subtitle && (job.DefaultSubtitle is not null || source.IsForeign))
            {
                // Со знаком меняется только этот признак: пометка «форсированные» остаётся.
                args.AddRange([$"-disposition:{i}", source.Index == job.DefaultSubtitle ? "+default" : "-default"]);
            }
        }

        for (var i = 0; i < covers.Count; i++)
        {
            var isPng = covers[i].Codec == "png";
            args.AddRange(
            [
                "-attach", FfmpegTools.FileUrl(extraFiles![covers[i].Index]),
                $"-metadata:s:{mapped.Count + i}", isPng ? "mimetype=image/png" : "mimetype=image/jpeg",
                $"-metadata:s:{mapped.Count + i}", isPng ? "filename=cover.png" : "filename=cover.jpg",
            ]);
        }

        if (inputs.Count > 0)
        {
            // Главы – только из самого видео, иначе ffmpeg возьмёт их из файла со звуком.
            args.AddRange(["-map_chapters", "0"]);
        }

        args.AddRange(job.Container switch
        {
            // Оглавление в начале файла: видео начинает играть до полной загрузки.
            _ when ContainerRules.IsMp4Family(job.Container) => ["-movflags", "+faststart"],
            Container.M2ts => ["-mpegts_m2ts_mode", "1"],
            // Обычный WAV не бывает больше 4 ГБ.
            Container.Wav => ["-rf64", "auto"],
            _ => [],
        });

        args.AddRange(["-f", FormatName(job.Container), FfmpegTools.FileUrl(outputPath)]);

        for (var i = 0; i < job.SubtitleFiles.Count; i++)
        {
            args.AddRange(
            [
                "-map", Stream(job.SubtitleFiles[i].SourceIndex), "-c", "srt",
                "-f", "srt", FfmpegTools.FileUrl((subtitlePaths ?? [.. job.SubtitleFiles.Select(f => f.Path)])[i]),
            ]);
        }

        return args;
    }

    /// <summary>Сдвигает другой файл относительно видео: добавляет паузу или пропускает начало.</summary>
    private static string[] Shift(TimeSpan delay) => delay == TimeSpan.Zero ? []
        : [delay > TimeSpan.Zero ? "-itsoffset" : "-ss", delay.Duration().TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)];

    /// <summary>Обложки, которые перед работой нужно сохранить в отдельные файлы.</summary>
    internal static IEnumerable<MediaTrack> CoversToAttach(ConversionJob job) => job.Container != Container.Mkv
        ? []
        : job.Source.Tracks.Where(t => t.Kind == TrackKind.Cover && job.Tracks.Any(p => p.SourceIndex == t.Index));

    /// <summary>
    /// Шрифты из исходника для вшивания своих субтитров со стилями. Дорожкам самого видео это не нужно:
    /// для них фильтр находит шрифты сам.
    /// </summary>
    internal static IEnumerable<MediaTrack> FontsToBurn(ConversionJob job) => BurnedTrack(job)?.Added is { HasStyles: true }
        ? job.Source.Tracks.Where(t => t.Kind == TrackKind.Attachment)
        : [];

    /// <param name="n">Номер дорожки в результате.</param>
    internal static IEnumerable<string> TrackArguments(
        TrackPlan plan,
        MediaTrack source,
        int n,
        ConversionJob job,
        IReadOnlyDictionary<int, string>? extraFiles)
    {
        var container = job.Container;
        // Плееры Apple открывают H.265 только с меткой hvc1.
        var isHevc = plan is EncodeVideo { Codec: VideoCodec.H265 } || (plan is CopyTrack && source.Codec == "hevc");
        string[] tag = isHevc && container is (Container.Mp4 or Container.M4v or Container.Mov) ? [$"-tag:{n}", "hvc1"]
            // Старые плееры узнают MPEG-4 в AVI только по этой метке.
            : container == Container.Avi && plan is EncodeVideo { Codec: VideoCodec.Mpeg4 } ? [$"-tag:{n}", "XVID"]
            : [];

        return plan switch
        {
            // В MP4 и MKV поток H.264 хранится без разделителей кадров, а AVI их требует.
            CopyTrack when container == Container.Avi && source.Codec == "h264" =>
                [$"-c:{n}", "copy", $"-bsf:{n}", "h264_mp4toannexb"],
            CopyTrack => [$"-c:{n}", "copy", .. tag],
            EncodeVideo video => [.. VideoArguments(video, source, n, job, extraFiles), .. tag],
            EncodeAudio audio => AudioArguments(audio, source, n),
            EncodeSubtitle subtitle => [$"-c:{n}", subtitle.Codec switch
            {
                SubtitleCodec.MovText => "mov_text",
                SubtitleCodec.Srt => "srt",
                SubtitleCodec.Ass => "ass",
                SubtitleCodec.WebVtt => "webvtt",
                _ => throw new ArgumentOutOfRangeException(nameof(plan)),
            }],
            _ => throw new ArgumentOutOfRangeException(nameof(plan)),
        };
    }

    private static List<string> VideoArguments(
        EncodeVideo plan,
        MediaTrack source,
        int n,
        ConversionJob job,
        IReadOnlyDictionary<int, string>? extraFiles)
    {
        // Субтитры-картинки накладывает общий граф, там же стоят и остальные фильтры.
        var filters = BurnedTrack(job) is { } burned && burned.IsImageSubtitle ? [] : Filters(plan, source, job, extraFiles);
        string[] filter = filters.Count > 0 ? [$"-filter:{n}", string.Join(',', filters)] : [];
        string[] color = TurnsToSdr(plan, source) && plan.Codec != VideoCodec.Gif
            ? [$"-colorspace:{n}", "bt709", $"-color_primaries:{n}", "bt709", $"-color_trc:{n}", "bt709"]
            : [];
        return [.. VideoEncoders.Arguments(plan, n, source.BitDepth > 8), .. filter, .. color];
    }

    private static bool TurnsToSdr(EncodeVideo plan, MediaTrack source) => source.IsHdr && !ContainerRules.HoldsHdr(plan.Codec);

    private static MediaTrack? BurnedTrack(ConversionJob job) =>
        job.Tracks.OfType<EncodeVideo>().FirstOrDefault(v => v.BurnedSubtitle is not null) is { BurnedSubtitle: { } index }
            ? job.Source.Tracks.Single(t => t.Index == index)
            : null;

    /// <param name="stream">Вход и поток по номеру дорожки.</param>
    private static string? ImageBurnGraph(ConversionJob job, Func<int, string> stream)
    {
        if (BurnedTrack(job) is not { } subtitle || !subtitle.IsImageSubtitle)
        {
            return null;
        }

        var plan = job.Tracks.OfType<EncodeVideo>().Single(v => v.BurnedSubtitle == subtitle.Index);
        var source = job.Source.Tracks.Single(t => t.Index == plan.SourceIndex);
        var size = plan.Size ?? new FrameSize(source.Width!.Value / 2 * 2, source.Height!.Value / 2 * 2);
        var filters = Filters(plan, source, job, extraFiles: null);
        return $"[0:{plan.SourceIndex}]{(filters.Count > 0 ? string.Join(',', filters) : "null")}[video];"
            + $"[{stream(subtitle.Index)}]scale={Number(size.Width)}:{Number(size.Height)}[text];"
            + $"[video][text]overlay=format=auto:eof_action=pass{(plan.Codec == VideoCodec.Gif ? "," + Palette : "")}[burned]";
    }

    private static List<string> Filters(
        EncodeVideo plan,
        MediaTrack source,
        ConversionJob job,
        IReadOnlyDictionary<int, string>? extraFiles)
    {
        var filters = PictureFilters(plan, source, job, extraFiles);
        // Когда рисуются субтитры-картинки, палитру подбирают после них.
        if (plan.Codec == VideoCodec.Gif && BurnedTrack(job)?.IsImageSubtitle != true)
        {
            filters.Add(Palette);
        }

        return filters;
    }

    private static List<string> PictureFilters(
        EncodeVideo plan,
        MediaTrack source,
        ConversionJob job,
        IReadOnlyDictionary<int, string>? extraFiles)
    {
        List<string> filters = [];
        if (source.IsInterlaced)
        {
            filters.Add("bwdif=mode=send_frame:deint=interlaced");
        }

        if (plan.Size is { } size)
        {
            filters.Add($"scale={Number(size.Width)}:{Number(size.Height)}:flags=lanczos");
        }
        else if (source.Width % 2 == 1 || source.Height % 2 == 1)
        {
            // Кодеки с цветом 4:2:0 требуют чётных сторон.
            filters.Add("crop=trunc(iw/2)*2:trunc(ih/2)*2");
        }

        if (plan.FrameRate is { } rate)
        {
            filters.Add($"fps={rate.ToString(CultureInfo.InvariantCulture)}");
        }

        if (TurnsToSdr(plan, source))
        {
            filters.Add(HdrToSdr);
        }

        if (BurnedTrack(job) is { } subtitle && !subtitle.IsImageSubtitle)
        {
            // Фильтры изменения размера стоят раньше: буквы остаются чёткими.
            if (subtitle.Added is { } added)
            {
                var style = added.FontSize is { } points ? $":force_style=Fontsize={Number(points)}" : "";
                var font = FontsToBurn(job).FirstOrDefault(f => extraFiles!.ContainsKey(f.Index));
                var fonts = font is null ? "" : $":fontsdir={EscapeForFilter(Path.GetDirectoryName(extraFiles![font.Index])!)}";
                filters.Add($"subtitles=filename={EscapeForFilter(extraFiles![subtitle.Index])}{fonts}{style}");
                return filters;
            }

            // Фильтру нужен номер среди субтитров, а не среди всех дорожек.
            var number = job.Source.Tracks.Where(t => t is { Kind: TrackKind.Subtitle, IsForeign: false }).TakeWhile(t => t != subtitle).Count();
            filters.Add($"subtitles=filename={EscapeForFilter(job.Source.Path)}:stream_index={Number(number)}");
        }

        return filters;
    }

    /// <summary>Экранирует путь дважды: для списка параметров фильтра и для всей строки фильтров.</summary>
    internal static string EscapeForFilter(string path, bool isPath = true)
    {
        var value = isPath && OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;
        return Escape(Escape(value, @"\':"), @"\'[],;");

        static string Escape(string text, string special) =>
            string.Concat(text.Select(c => special.Contains(c) ? $"\\{c}" : c.ToString()));
    }

    private static List<string> AudioArguments(EncodeAudio plan, MediaTrack source, int n)
    {
        List<string> args =
        [
            $"-c:{n}", plan.Codec switch
            {
                AudioCodec.Aac => "aac",
                AudioCodec.Opus => "libopus",
                AudioCodec.Ac3 => "ac3",
                AudioCodec.Mp3 => "libmp3lame",
                AudioCodec.Flac => "flac",
                AudioCodec.Mp2 => "mp2",
                AudioCodec.Wma => "wmav2",
                AudioCodec.Vorbis => "libvorbis",
                AudioCodec.Pcm => "pcm_s16le",
                _ => throw new ArgumentOutOfRangeException(nameof(plan)),
            },
        ];

        if (!ContainerRules.IsLossless(plan.Codec))
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plan.Kbps);
            args.AddRange(plan.Codec switch
            {
                // Заданный битрейт Vorbis принимает не для всякого звука, а качество – для любого.
                AudioCodec.Vorbis => [$"-q:{n}", plan.Kbps switch { <= 128 => "4", <= 192 => "6", <= 256 => "8", _ => "9" }],
                AudioCodec.Opus => [$"-b:{n}", $"{Number(Math.Min(plan.Kbps, 256L * (plan.Channels ?? source.Channels ?? 2)))}k"],
                AudioCodec.Mp2 when (plan.Channels ?? source.Channels) == 1 => [$"-b:{n}", $"{Number(Math.Min(plan.Kbps, 192))}k"],
                _ => [$"-b:{n}", $"{Number(plan.Kbps)}k"],
            });
        }

        if (plan.Codec == AudioCodec.Aac)
        {
            // Новый способ, который FFmpeg 9 берёт сам, иногда зависает навсегда: например, на тоне после тишины в одном канале.
            args.AddRange([$"-aac_coder:{n}", "twoloop"]);
        }

        if (plan.Codec is AudioCodec.Mp2 or AudioCodec.Wma && source.SampleRate < 32000)
        {
            // Для звука с низкой частотой у них нет обычных битрейтов.
            args.AddRange([$"-ar:{n}", "48000"]);
        }

        if (plan.Channels is { } channels)
        {
            args.AddRange([$"-ac:{n}", Number(channels)]);
        }
        else if (plan.Codec == AudioCodec.Opus && source.ChannelLayout is "5.1(side)")
        {
            // libopus не знает раскладку с боковыми колонками, хотя каналы те же.
            args.AddRange([$"-filter:{n}", "aformat=channel_layouts=5.1"]);
        }

        return args;
    }

    internal static string FormatName(Container container) => container switch
    {
        Container.Mp4 => "mp4",
        Container.Mkv => "matroska",
        Container.Mov => "mov",
        Container.WebM => "webm",
        Container.Avi => "avi",
        Container.Ts => "mpegts",
        Container.M4v => "mp4",
        Container.Wmv or Container.Wma => "asf",
        Container.Mpg or Container.Vob => "vob",
        Container.M2ts => "mpegts",
        Container.Flv => "flv",
        Container.F4v => "f4v",
        Container.ThreeGp => "3gp",
        Container.Ogv => "ogv",
        Container.Gif => "gif",
        Container.Mp3 => "mp3",
        Container.M4a => "ipod",
        Container.Flac => "flac",
        Container.Wav => "wav",
        Container.Ogg => "ogg",
        Container.Opus => "opus",
        Container.Ac3 => "ac3",
        _ => throw new ArgumentOutOfRangeException(nameof(container)),
    };

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
