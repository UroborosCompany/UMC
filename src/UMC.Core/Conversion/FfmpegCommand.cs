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

    /// <param name="subtitlePaths">Куда писать <see cref="ConversionJob.SubtitleFiles"/>, в том же порядке.</param>
    /// <param name="extraFiles">Где лежат добавленные субтитры, обложки для MKV и шрифты: номер дорожки и путь.</param>
    public static IReadOnlyList<string> Build(
        ConversionJob job,
        string outputPath,
        IReadOnlyList<string>? subtitlePaths = null,
        IReadOnlyDictionary<int, string>? extraFiles = null)
    {
        ArgumentOutOfRangeException.ThrowIfZero(job.Tracks.Count);

        // Вшитые субтитры фильтр читает сам, остальные добавленные — отдельные входы после видео.
        var inputs = job.Source.Tracks
            .Where(t => t.Added is not null
                && (job.Tracks.Any(p => p.SourceIndex == t.Index) || job.SubtitleFiles.Any(f => f.SourceIndex == t.Index)))
            .ToList();
        string Stream(int index) => inputs.FindIndex(t => t.Index == index) is >= 0 and var n ? $"{n + 1}:0" : $"0:{index}";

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
            args.AddRange(["-f", track.Added!.HasStyles ? "ass" : "srt", "-i", FfmpegTools.FileUrl(extraFiles![track.Index])]);
        }

        var imageBurn = ImageBurnGraph(job);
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

            if (source.Added is not null)
            {
                args.AddRange([$"-metadata:s:{i}", $"language={source.Language ?? "und"}"]);
            }

            if (source.Kind == TrackKind.Subtitle && (job.DefaultSubtitle is not null || source.Added is not null))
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

        if (job.Container is Container.Mp4 or Container.Mov)
        {
            // Оглавление в начале файла: видео начинает играть до полной загрузки.
            args.AddRange(["-movflags", "+faststart"]);
        }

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
    private static IEnumerable<string> TrackArguments(
        TrackPlan plan,
        MediaTrack source,
        int n,
        ConversionJob job,
        IReadOnlyDictionary<int, string>? extraFiles)
    {
        var container = job.Container;
        // Плееры Apple открывают H.265 только с меткой hvc1.
        var isHevc = plan is EncodeVideo { Codec: VideoCodec.H265 } || (plan is CopyTrack && source.Codec == "hevc");
        string[] tag = isHevc && container is (Container.Mp4 or Container.Mov) ? [$"-tag:{n}", "hvc1"] : [];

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
        string[] color = TurnsToSdr(plan, source)
            ? [$"-colorspace:{n}", "bt709", $"-color_primaries:{n}", "bt709", $"-color_trc:{n}", "bt709"]
            : [];
        return [.. VideoEncoders.Arguments(plan, n, source.BitDepth > 8), .. filter, .. color];
    }

    private static bool TurnsToSdr(EncodeVideo plan, MediaTrack source) => source.IsHdr && plan.Codec == VideoCodec.H264;

    private static MediaTrack? BurnedTrack(ConversionJob job) =>
        job.Tracks.OfType<EncodeVideo>().FirstOrDefault(v => v.BurnedSubtitle is not null) is { BurnedSubtitle: { } index }
            ? job.Source.Tracks.Single(t => t.Index == index)
            : null;

    private static string? ImageBurnGraph(ConversionJob job)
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
            + $"[0:{subtitle.Index}]scale={Number(size.Width)}:{Number(size.Height)}[text];"
            + "[video][text]overlay=format=auto:eof_action=pass[burned]";
    }

    private static List<string> Filters(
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
            var number = job.Source.Tracks.Where(t => t.Kind == TrackKind.Subtitle).TakeWhile(t => t != subtitle).Count();
            filters.Add($"subtitles=filename={EscapeForFilter(job.Source.Path)}:stream_index={Number(number)}");
        }

        return filters;
    }

    /// <summary>Экранирует путь дважды: для списка параметров фильтра и для всей строки фильтров.</summary>
    internal static string EscapeForFilter(string path)
    {
        var value = OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;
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
                _ => throw new ArgumentOutOfRangeException(nameof(plan)),
            },
        ];

        if (plan.Codec != AudioCodec.Flac)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plan.Kbps);
            args.AddRange([$"-b:{n}", $"{Number(plan.Kbps)}k"]);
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

    private static string FormatName(Container container) => container switch
    {
        Container.Mp4 => "mp4",
        Container.Mkv => "matroska",
        Container.Mov => "mov",
        Container.WebM => "webm",
        Container.Avi => "avi",
        Container.Ts => "mpegts",
        Container.Mp3 => "mp3",
        Container.Flac => "flac",
        _ => throw new ArgumentOutOfRangeException(nameof(container)),
    };

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
