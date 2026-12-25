// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Готовая дорожка субтитров ролика во временном файле.</summary>
internal sealed record MontageText(MediaTrack Track, string Path);

/// <summary>Аргументы ffmpeg для каждого шага сборки ролика.</summary>
internal static class MontageCommand
{
    // Во сколько раз тише пишутся промежуточные файлы.
    private const double Quiet = 0.125;

    private static readonly string[] Common = ["-hide_banner", "-nostdin", "-y", "-loglevel", "level+warning", "-nostats", "-progress", "pipe:1"];

    /// <summary>Вырезает кусок без сжатия. Кусок должен начинаться с ключевого кадра.</summary>
    /// <param name="last">Где в файле кончается последний нужный кадр; null – кусок идёт до конца видео.</param>
    public static IReadOnlyList<string> CopyPiece(ConversionJob job, MontageClip clip, PieceEnd? last, string path, IReadOnlyList<MontageText> texts)
    {
        // MKV и TS по точному времени нередко открываются на кадр раньше. Поэтому читаем с запасом, а лишнее отбрасываем.
        var seek = clip.Start > TimeSpan.FromSeconds(1) ? clip.Start - TimeSpan.FromSeconds(1) : TimeSpan.Zero;
        var skipped = (clip.Start - seek).TotalSeconds;
        var early = clip.Start > TimeSpan.Zero ? $"lt(pts*tb\\,{MontageGraph.Number(skipped - 0.002)})" : "0";
        var videoDrop = last is null ? early : $"{early}+gte(dts*tb\\,{MontageGraph.Number(last.Next - seek.TotalSeconds - 0.002)})";

        List<string> args =
        [
            .. Common, "-fflags", "+genpts",
            .. seek > TimeSpan.Zero ? (string[])["-ss", MontageGraph.Number(seek.TotalSeconds)] : [],
            .. last is null ? [] : (string[])["-t", MontageGraph.Number(last.Shown - seek.TotalSeconds)],
            "-i", FfmpegTools.FileUrl(clip.Source.Path),
        ];
        AddTexts(args, texts);

        List<(TrackPlan Plan, MediaTrack Source, string Map)> tracks = [];
        foreach (var (plan, track) in Mapped(job))
        {
            var number = job.Source.Tracks.Where(t => t.Kind == track.Kind).TakeWhile(t => t != track).Count();
            if (track.IsTextSubtitle)
            {
                if (texts.ToList().FindIndex(t => t.Track == track) is >= 0 and var n)
                {
                    tracks.Add((plan, track, $"{n + 1}:0"));
                }

                continue;
            }

            var source = track.Kind switch
            {
                TrackKind.Video => clip.Video,
                TrackKind.Audio => AudioOf(job, clip, track, number),
                _ => clip.Subtitles.ElementAt(MontagePlanner.KeptSubtitles(job.Montage!, withImages: true)[number]),
            };
            tracks.Add((plan, track, $"0:{source!.Index}"));
        }

        AddTracks(args, job, tracks, n => tracks[n].Source switch
        {
            { Kind: TrackKind.Video } => $"noise=amount=0:drop={videoDrop}",
            { IsTextSubtitle: true } => null,
            _ => $"noise=amount=0:drop={early}",
        });
        // Главы после вырезания указывали бы не туда.
        args.AddRange(["-map_chapters", "-1", "-avoid_negative_ts", "make_zero"]);
        AddOutput(args, job, path);
        return args;
    }

    /// <summary>Кодирует один отрезок. Звук пока без сжатия: куски FLAC с разной точностью не склеились бы, а AAC добавил бы паузы.</summary>
    public static IReadOnlyList<string> EncodePiece(ConversionJob job, Montage montage, MontagePart part, double rate, string path)
    {
        var plan = job.Tracks.OfType<EncodeVideo>().Single();
        var video = job.Source.Tracks.Single(t => t.Index == plan.SourceIndex);
        var isDeep = video.BitDepth > 8 && ContainerRules.HoldsHdr(plan.Codec);
        var picture = new MontagePicture(
            new FrameSize(video.Width!.Value, video.Height!.Value),
            isDeep ? "yuv420p10le" : "yuv420p",
            video.IsHdr && ContainerRules.HoldsHdr(plan.Codec));
        // Звук нескольких дорожек сводится отдельно: иначе музыка щёлкала бы на границах отрезков.
        var sounds = montage.IsLayered ? [] : Sounds(job).Select(s => new MontageSound(s.Layout, [.. montage.Clips.Select(s.Main)])).ToList();
        var (inputs, graph) = MontageGraph.Build(montage, part, 0, rate, picture, sounds);
        return
        [
            .. Common, .. inputs, "-filter_complex", graph, "-map", "[v]", .. sounds.SelectMany((_, n) => new[] { "-map", $"[a{n}]" }),
            .. VideoEncoders.Arguments(plan, 0, isDeep), .. sounds.Count > 0 ? (string[])["-c:a", "pcm_s16le"] : [],
            "-map_metadata", "-1", "-map_chapters", "-1", "-f", "mp4", FfmpegTools.FileUrl(path),
        ];
    }

    /// <summary>Звуковые дорожки готового файла: раскладка каналов и что взять из каждого куска.</summary>
    public static IEnumerable<(string Layout, Func<MontageClip, MediaTrack?> Main)> Sounds(ConversionJob job) => job.Tracks.OfType<EncodeAudio>().Select(a =>
    {
        var track = job.Source.Tracks.Single(t => t.Index == a.SourceIndex);
        var number = job.Source.Tracks.Where(t => t.Kind == TrackKind.Audio).TakeWhile(t => t != track).Count();
        return (Layout(a.Channels ?? track.Channels), (Func<MontageClip, MediaTrack?>)(c => AudioOf(job, c, track, number)));
    });

    /// <summary>Сводит звук всего ролика в один файл без потерь.</summary>
    /// <param name="film">null – только часть кусков: их потом сведёт <see cref="JoinSounds"/>.</param>
    public static IReadOnlyList<string> MixSound(Montage? film, IReadOnlyList<SoundPiece> pieces, TimeSpan length, string layout, string path, int duck = 0)
    {
        var (inputs, graph) = SoundMix.Build(pieces, film, 0, length.TotalSeconds, layout, duck);
        // Сумма части кусков может быть громче предела, поэтому пишем её тише.
        return [.. Common, .. inputs, "-filter_complex", film is null ? $"{graph};[a]volume={MontageGraph.Number(Quiet)}[out]" : graph, "-map", film is null ? "[out]" : "[a]", .. Flac(path)];
    }

    public static IReadOnlyList<string> JoinSounds(Montage film, IReadOnlyList<string> parts, string path) =>
    [
        .. Common, .. parts.SelectMany(p => new[] { "-i", FfmpegTools.FileUrl(p) }), "-filter_complex",
        $"{string.Concat(parts.Select((_, i) => $"[{i}:a:0]"))}amix=inputs={parts.Count}:normalize=0,aformat=sample_fmts=fltp,volume={MontageGraph.Number(1 / Quiet)}"
            + $"{SoundMix.Finish(film, 0, film.Length.TotalSeconds, isMixed: true)}[a]",
        "-map", "[a]", .. Flac(path),
    ];

    private static string[] Flac(string path) => ["-c:a", "flac", "-sample_fmt", "s32", "-compression_level", "2", "-map_metadata", "-1", "-f", "flac", FfmpegTools.FileUrl(path)];

    /// <summary>Список кусков для склейки.</summary>
    public static string List(IEnumerable<(string Path, TimeSpan Length)> pieces)
    {
        var text = new StringBuilder("ffconcat version 1.0\n");
        foreach (var (path, length) in pieces)
        {
            text.Append($"file '{FfmpegTools.FileUrl(path).Replace("'", "'\\''")}'\nduration {MontageGraph.Number(length.TotalSeconds)}\n");
        }

        return text.ToString();
    }

    public static IReadOnlyList<string> Join(ConversionJob job, Montage montage, string list, string path, IReadOnlyList<MontageText> texts, IReadOnlyList<string> sounds)
    {
        List<string> args = [.. Common, "-f", "concat", "-safe", "0", "-i", FfmpegTools.FileUrl(list)];
        AddTexts(args, texts);
        args.AddRange(sounds.SelectMany(s => new[] { "-i", FfmpegTools.FileUrl(s) }));
        List<(TrackPlan Plan, MediaTrack Source, string Map)> tracks = [];
        var next = 0;
        var mixed = 0;
        foreach (var (plan, track) in Mapped(job))
        {
            if (track.IsTextSubtitle)
            {
                if (texts.ToList().FindIndex(t => t.Track == track) is >= 0 and var n)
                {
                    tracks.Add((plan, track, $"{n + 1}:0"));
                }
            }
            else if (plan is EncodeVideo video)
            {
                // Картинка уже сжата, пока делались куски.
                tracks.Add((new CopyTrack(track.Index), track with { Codec = ContainerRules.SourceName(video.Codec) }, $"0:{next++}"));
            }
            else
            {
                tracks.Add((plan, plan is EncodeAudio audio ? track with { ChannelLayout = Layout(audio.Channels ?? track.Channels), SampleRate = MontageGraph.SampleRate } : track,
                    mixed < sounds.Count ? $"{1 + texts.Count + mixed++}:0" : $"0:{next++}"));
            }
        }

        AddTracks(args, job, tracks, _ => null);
        if (montage.EvenLoudness)
        {
            for (var i = 0; i < tracks.Count; i++)
            {
                if (tracks[i].Plan is EncodeAudio)
                {
                    args.AddRange([$"-filter:{i}", $"loudnorm=I=-16:TP=-1.5:LRA=11,aresample={MontageGraph.SampleRate}"]);
                }
            }
        }

        args.AddRange(["-map_chapters", "-1"]);
        AddOutput(args, job, path);
        return args;
    }

    private static IEnumerable<(TrackPlan Plan, MediaTrack Source)> Mapped(ConversionJob job) =>
        job.Tracks.Select(p => (p, job.Source.Tracks.Single(t => t.Index == p.SourceIndex)));

    // Когда нужна только основная дорожка, она может быть в файле не первой.
    private static MediaTrack? AudioOf(ConversionJob job, MontageClip clip, MediaTrack track, int number) =>
        job.Source.Tracks.Count(t => t.Kind == TrackKind.Audio) == 1
            ? MontagePlanner.Chosen(clip, MontageAudio.Main).FirstOrDefault()
            : clip.Audio.ElementAtOrDefault(number);

    private static string Layout(int? channels) => channels switch
    {
        1 => "mono",
        6 => "5.1",
        8 => "7.1",
        _ => "stereo",
    };

    private static void AddTexts(List<string> args, IReadOnlyList<MontageText> texts) =>
        args.AddRange(texts.SelectMany(t => new[] { "-f", t.Track.Codec == "ass" ? "ass" : "srt", "-i", FfmpegTools.FileUrl(t.Path) }));

    private static void AddTracks(
        List<string> args,
        ConversionJob job,
        IReadOnlyList<(TrackPlan Plan, MediaTrack Source, string Map)> tracks,
        Func<int, string?> packets)
    {
        foreach (var track in tracks)
        {
            args.AddRange(["-map", track.Map]);
        }

        for (var i = 0; i < tracks.Count; i++)
        {
            var (plan, source, _) = tracks[i];
            args.AddRange(FfmpegCommand.TrackArguments(plan, source, i, job, null));
            if (packets(i) is { } filter)
            {
                args.AddRange([$"-bsf:{i}", filter]);
            }

            if (source.Kind is TrackKind.Audio or TrackKind.Subtitle)
            {
                args.AddRange([$"-metadata:s:{i}", $"language={source.Language ?? "und"}", $"-metadata:s:{i}", $"title={source.Title}"]);
                args.AddRange([$"-disposition:{i}", source.IsDefault ? "default" : "0"]);
            }
        }
    }

    private static void AddOutput(List<string> args, ConversionJob job, string path)
    {
        if (ContainerRules.IsMp4Family(job.Container) && !path.EndsWith(".piece", StringComparison.Ordinal))
        {
            args.AddRange(["-movflags", "+faststart"]);
        }

        args.AddRange(["-f", FfmpegCommand.FormatName(job.Container), FfmpegTools.FileUrl(path)]);
    }
}
