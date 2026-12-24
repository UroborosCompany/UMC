// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Отрезок ролика, который ffmpeg делает за один запуск. Всё считается в кадрах, поэтому отрезки сходятся без пропусков.</summary>
/// <param name="Clip">Номер куска; у перехода – первого из двух.</param>
internal sealed record MontagePart(int Clip, MontagePartKind Kind, int First, int Frames);

internal enum MontagePartKind
{
    Body,
    FadeIn,
    FadeOut,
    Transition,
}

/// <summary>Входы и граф фильтров для одного отрезка. Просмотр и готовый файл строит один и тот же код, поэтому они совпадают.</summary>
internal static class MontageGraph
{
    public const int SampleRate = 48000;

    /// <summary>Делит ролик на отрезки: сами куски, переходы между ними, появление и уход.</summary>
    public static IReadOnlyList<MontagePart> Split(Montage montage, double rate)
    {
        List<MontagePart> parts = [];
        int Frame(TimeSpan time) => (int)Math.Round(time.TotalSeconds * rate);
        for (var i = 0; i < montage.Clips.Count; i++)
        {
            var start = montage.StartOf(i);
            var from = Frame(start + montage.Overlap(i - 1));
            var to = Frame(start + montage.Clips[i].Length - montage.Overlap(i));
            if (i == 0 && montage.FadeIn > TimeSpan.Zero)
            {
                var end = Math.Min(to, from + Frame(montage.FadeIn));
                Add(i, MontagePartKind.FadeIn, from, end);
                from = end;
            }

            var fadeOut = i == montage.Clips.Count - 1 && montage.FadeOut > TimeSpan.Zero ? Math.Max(from, to - Frame(montage.FadeOut)) : to;
            Add(i, MontagePartKind.Body, from, fadeOut);
            Add(i, MontagePartKind.FadeOut, fadeOut, to);
            if (montage.Overlap(i) > TimeSpan.Zero)
            {
                Add(i, MontagePartKind.Transition, to, Frame(start + montage.Clips[i].Length));
            }
        }

        return parts;

        void Add(int clip, MontagePartKind kind, int from, int to)
        {
            if (to > from)
            {
                parts.Add(new MontagePart(clip, kind, from, to - from));
            }
        }
    }

    /// <param name="skip">Сколько кадров в начале отрезка пропустить.</param>
    /// <param name="video">null – только звук.</param>
    /// <param name="audio">Звуковые дорожки результата: раскладка и поток каждого куска.</param>
    /// <returns>Входы и граф с выходами [v] и [a0], [a1]…</returns>
    public static (List<string> Inputs, string Graph) Build(
        Montage montage,
        MontagePart part,
        int skip,
        double rate,
        MontagePicture? video,
        IReadOnlyList<MontageSound> audio)
    {
        List<string> inputs = [];
        List<string> graph = [];
        var isTransition = part.Kind == MontagePartKind.Transition;
        // Переход и появление зависят от времени: их считаем целиком и лишнее отрезаем. Остальное сразу начинаем с нужного места.
        var cut = part.Kind == MontagePartKind.Body ? 0 : skip;
        var first = part.First + (part.Kind == MontagePartKind.Body ? skip : 0);
        var frames = part.Frames - (part.Kind == MontagePartKind.Body ? skip : 0);
        var seconds = frames / rate;
        MontageClip[] clips = isTransition ? [montage.Clips[part.Clip], montage.Clips[part.Clip + 1]] : [montage.Clips[part.Clip]];

        for (var k = 0; k < clips.Length; k++)
        {
            var clip = clips[k];
            var offset = (first / rate) - montage.StartOf(part.Clip + k).TotalSeconds;
            // На миллисекунду раньше: иначе из-за округления мог бы пропасть первый кадр.
            var wanted = clip.Start.TotalSeconds + (Math.Max(0, offset) * clip.Speed) - 0.001;
            // У медленного видео последний кадр длится дольше, чем кадр ролика: начав позже него, мы бы не получили ни одного.
            var from = Math.Max(0, Math.Min(wanted, clip.End.TotalSeconds - (1.5 / Math.Max(1, clip.Video.FrameRate ?? 25))));
            var length = Math.Min((seconds * clip.Speed) + 0.5, clip.End.TotalSeconds - from);
            var isLarge = video is { IsPreview: true } && (clip.Video.Width ?? 0) * (double)(clip.Video.Height ?? 0) * (clip.Video.FrameRate ?? 25) > 1920.0 * 1088 * 31;
            inputs.AddRange(
            [
                .. isLarge ? (string[])["-hwaccel", "auto"] : [],
                "-ss", Number(from), "-t", Number(length), "-i", FfmpegTools.FileUrl(clip.Source.Path),
            ]);

            if (video is not null)
            {
                graph.Add($"{Picture(montage, clip, k, rate, video, $"g{k}")},tpad=stop=-1:stop_mode=clone,trim=end_frame={Number(frames)},setpts=N/({RateText(rate)})/TB[v{k}]");
            }

            for (var n = 0; n < audio.Count; n++)
            {
                graph.Add($"{Sound(clip, audio[n].Tracks[part.Clip + k], k, audio[n].Layout)},apad,atrim=duration={Number(seconds)},asetpts=N/SR/TB[s{k}_{n}]");
            }
        }

        if (video is not null)
        {
            var result = part.Kind switch
            {
                MontagePartKind.Transition => $"[v0][v1]xfade=transition={Name(clips[0].Transition)}:duration={Number(seconds)}:offset=0",
                MontagePartKind.FadeIn => $"[v0]fade=t=in:st=0:d={Number(seconds)}",
                MontagePartKind.FadeOut => $"[v0]fade=t=out:st=0:d={Number(seconds)}",
                _ => "[v0]null",
            };
            if (montage.Watermark is { } mark)
            {
                inputs.AddRange(["-i", FfmpegTools.FileUrl(mark.Path)]);
                graph.Add($"{result}[vm]");
                graph.Add($"[{clips.Length}:v:0]scale={Number(MontageFormat.Even(video.Size.Width * mark.Size / 100.0))}:-2,format=rgba,"
                    + $"colorchannelmixer=aa={Number(mark.Opacity / 100.0)}[wm]");
                result = $"[vm][wm]overlay={Place(mark.Place)}:format=auto,format={video.PixelFormat}";
            }

            graph.Add($"{result}{(cut > 0 ? $",trim=start_frame={Number(cut)},setpts=PTS-STARTPTS" : "")}[v]");
        }

        for (var n = 0; n < audio.Count; n++)
        {
            var result = part.Kind switch
            {
                MontagePartKind.Transition => $"[s0_{n}][s1_{n}]acrossfade=ns={Number((long)Math.Round(seconds * SampleRate))}:c1=qsin:c2=qsin",
                MontagePartKind.FadeIn => $"[s0_{n}]afade=t=in:st=0:d={Number(seconds)}",
                MontagePartKind.FadeOut => $"[s0_{n}]afade=t=out:st=0:d={Number(seconds)}",
                _ => $"[s0_{n}]anull",
            };
            graph.Add($"{result}{(cut > 0 ? $",atrim=start={Number(cut / rate)},asetpts=N/SR/TB" : "")}[a{n}]");
        }

        return (inputs, string.Join(';', graph));
    }

    /// <summary>Частота кадров для ffmpeg: у 23,976 и 29,97 точная запись дробью.</summary>
    public static string RateText(double rate)
    {
        var whole = Math.Round(rate * 1.001);
        return Math.Abs(rate - Math.Round(rate)) > 0.001 && Math.Abs((rate * 1.001) - whole) < 0.002
            ? $"{Number(whole * 1000)}/1001"
            : Number(rate);
    }

    /// <summary>Частота, которую запишет <see cref="RateText"/>.</summary>
    public static double ExactRate(double rate)
    {
        var whole = Math.Round(rate * 1.001);
        return Math.Abs(rate - Math.Round(rate)) > 0.001 && Math.Abs((rate * 1.001) - whole) < 0.002 ? whole * 1000 / 1001 : rate;
    }

    /// <param name="tag">С чего начинаются имена меток этого куска внутри графа.</param>
    internal static string Picture(Montage montage, MontageClip clip, int input, double rate, MontagePicture video, string tag)
    {
        var track = clip.Video;
        List<string> filters = [];
        if (track.IsInterlaced)
        {
            filters.Add("bwdif=mode=send_frame:deint=interlaced");
        }

        if (clip.Speed != 1)
        {
            filters.Add($"setpts=PTS/{Number(clip.Speed)}");
        }

        filters.Add($"fps={RateText(rate)}:start_time=0");
        if (track.IsHdr && !video.IsHdr)
        {
            filters.Add(FfmpegCommand.HdrToSdr);
        }

        var start = $"[{Number(input)}:{Number(track.Index)}]{string.Join(',', filters)},";
        if (!video.IsCompared || clip.Effects == ClipEffects.None)
        {
            return start + Look(montage, track, clip.Effects, video, tag) + Text(clip.Effects, video);
        }

        // Слева кадр без эффектов, справа с ними, между ними черта. Надпись остаётся целой.
        return $"{start}split[{tag}x][{tag}y];[{tag}x]{Look(montage, track, ClipEffects.None, video, tag + "p")},crop=trunc(iw/4)*2:ih:0:0[{tag}z];"
            + $"[{tag}y]{Look(montage, track, clip.Effects, video, tag + "q")}[{tag}w];[{tag}w][{tag}z]overlay=0:0,drawbox=x=trunc(iw/4)*2-1:y=0:w=2:h=ih:color=white:t=fill{Text(clip.Effects, video)}";
    }

    /// <summary>Эффекты куска и подгонка под размер ролика.</summary>
    private static string Look(Montage montage, MediaTrack track, ClipEffects effects, MontagePicture video, string tag)
    {
        List<string> filters = [];
        if (effects.Denoise > 0)
        {
            filters.Add($"hqdn3d={Number(effects.Denoise / 10.0)}");
        }

        switch (effects.Turn)
        {
            case 90:
                filters.Add("transpose=clock");
                break;
            case 180:
                filters.Add("hflip,vflip");
                break;
            case 270:
                filters.Add("transpose=cclock");
                break;
        }

        if (effects.Mirror)
        {
            filters.Add("hflip");
        }

        if (effects.Zoom > 100)
        {
            var part = Number(100.0 / effects.Zoom);
            filters.Add($"crop=trunc(iw*{part}/2)*2:trunc(ih*{part}/2)*2");
        }

        // У роликов с разных устройств цвет записан по-разному: приводим к одному, иначе куски отличались бы оттенком.
        var matrix = track.IsHdr ? "bt709" : track.ColorSpace is "bt709" or "smpte170m" or "bt470bg" or "bt2020nc" ? track.ColorSpace
            : track.Height >= 720 ? "bt709" : "smpte170m";
        var color = video.IsHdr ? "" : $":in_color_matrix={matrix}:out_color_matrix=bt709:out_range=tv";
        // Точки DVD не квадратные, а после поворота их вытянутость тоже повёрнута.
        var pixel = effects.Turn % 180 == 0 ? track.PixelRatio : 1 / track.PixelRatio;
        if (Math.Abs(pixel - 1) > 0.001)
        {
            filters.Add($"scale=trunc(iw*{Number(pixel)}/2)*2:ih");
        }

        filters.Add("setsar=1");
        var (w, h) = (Number(video.Size.Width), Number(video.Size.Height));
        var scaler = video.IsPreview ? ":flags=bilinear" : ":flags=lanczos";
        var fit = $"scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2{scaler}{color}";
        var fill = $"scale={w}:{h}:force_original_aspect_ratio=increase:force_divisible_by=2{scaler}{color},crop={w}:{h}";
        filters.Add(montage.Fit switch
        {
            FrameFit.Fill => fill,
            FrameFit.Blur => $"split[{tag}a][{tag}b];[{tag}a]{fill},gblur=sigma={Number(Math.Max(2, video.Size.Height / 36.0))},eq=brightness=-0.08[{tag}c];"
                + $"[{tag}b]{fit}[{tag}d];[{tag}c][{tag}d]overlay=(W-w)/2:(H-h)/2",
            _ => $"{fit},pad={w}:{h}:(ow-iw)/2:(oh-ih)/2",
        });

        if (effects.Brightness != 0 || effects.Contrast != 0 || effects.Saturation != 0)
        {
            filters.Add($"eq=brightness={Number(effects.Brightness / 250.0)}:contrast={Number(1 + (effects.Contrast / 160.0))}"
                + $":saturation={Number(1 + (effects.Saturation / 100.0))}");
        }

        if (Style(effects.Style) is { } style)
        {
            filters.Add(style);
        }

        if (effects.Sharpness > 0)
        {
            filters.Add($"unsharp=5:5:{Number(effects.Sharpness / 60.0)}");
        }

        filters.Add($"setsar=1,format={video.PixelFormat}");
        if (!video.IsHdr)
        {
            filters.Add("setparams=range=tv:colorspace=bt709:color_primaries=bt709:color_trc=bt709");
        }

        return string.Join(',', filters);
    }

    private static string Text(ClipEffects effects, MontagePicture video) => effects.Caption is { Text.Length: > 0 } caption
        ? $",subtitles=filename={FfmpegCommand.EscapeForFilter(Caption(caption, video.Size), isPath: false)}"
        : "";

    private static string Sound(MontageClip clip, MediaTrack? track, int input, string layout)
    {
        if (track is null || clip.Effects.Volume == 0)
        {
            return $"anullsrc=r={Number(SampleRate)}:cl={layout}";
        }

        var filters = $"[{Number(input)}:{Number(track.Index)}]aresample={Number(SampleRate)}:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts={layout}";
        // За один раз темп меняется не больше чем вдвое.
        for (var speed = clip.Speed; Math.Abs(speed - 1) > 0.001;)
        {
            var step = Math.Clamp(speed, 0.5, 2);
            filters += $",atempo={Number(step)}";
            speed /= step;
        }

        return clip.Effects.Volume == 100 ? filters : $"{filters},volume={Number(clip.Effects.Volume / 100.0)}";
    }

    private static string? Style(PictureStyle style) => style switch
    {
        PictureStyle.BlackAndWhite => "hue=s=0",
        PictureStyle.Sepia => "colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131",
        PictureStyle.Warm => "colorbalance=rs=.08:gs=.02:bs=-.10:rm=.08:bm=-.08",
        PictureStyle.Cold => "colorbalance=rs=-.08:bs=.10:rm=-.07:bm=.08",
        PictureStyle.Vivid => "eq=saturation=1.4:contrast=1.08",
        PictureStyle.Film => "curves=preset=vintage",
        PictureStyle.Vignette => "vignette=PI/4",
        _ => null,
    };

    internal static string Name(TransitionKind kind) => kind switch
    {
        TransitionKind.Zoom => "zoomin",
        TransitionKind.Blur => "hblur",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static string Place(CaptionPlace place)
    {
        var x = place switch
        {
            CaptionPlace.TopLeft or CaptionPlace.BottomLeft => "W*0.03",
            CaptionPlace.TopRight or CaptionPlace.BottomRight => "W-w-W*0.03",
            _ => "(W-w)/2",
        };
        var y = place switch
        {
            CaptionPlace.Top or CaptionPlace.TopLeft or CaptionPlace.TopRight => "H*0.04",
            CaptionPlace.Center => "(H-h)/2",
            _ => "H-h-H*0.04",
        };
        return $"{x}:{y}";
    }

    /// <summary>Надпись рисует та же библиотека, что и субтитры: она сама находит шрифты и переносит строки.</summary>
    /// <returns>Адрес, внутри которого лежит сам текст: временный файл не нужен.</returns>
    private static string Caption(MontageCaption caption, FrameSize size)
    {
        const int Height = 1000;
        var width = Number(Height * (long)size.Width / size.Height);
        var alignment = caption.Place switch
        {
            CaptionPlace.BottomLeft => 1,
            CaptionPlace.BottomRight => 3,
            CaptionPlace.Center => 5,
            CaptionPlace.TopLeft => 7,
            CaptionPlace.Top => 8,
            CaptionPlace.TopRight => 9,
            _ => 2,
        };
        // Скобки и косая черта в ASS означают команды, поэтому заменяем их похожими знаками.
        var text = caption.Text.ReplaceLineEndings("\n").Replace('{', '(').Replace('}', ')').Replace('\\', '⧵').Replace("\n", "\\N");
        var bgr = caption.Color[4..6] + caption.Color[2..4] + caption.Color[..2];
        var file = $"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: {width}
            PlayResY: {Height}
            WrapStyle: 0
            ScaledBorderAndShadow: yes

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, OutlineColour, BackColour, Bold, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV
            Style: Default,Arial,{Number(caption.Size * 14)},&H00{bgr},&H00000000,&H80000000,-1,1,{Number(Math.Max(2, caption.Size * 0.5))},1,{alignment},40,40,45

            [Events]
            Format: Layer, Start, End, Style, Text
            Dialogue: 0,0:00:00.00,9:59:59.00,Default,{text}

            """;
        return "data:text/x-ass;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(file.ReplaceLineEndings("\n")));
    }

    internal static string Number(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);
}

/// <param name="IsHdr">Оставить HDR как есть.</param>
/// <param name="IsPreview">Для просмотра: важнее скорость.</param>
/// <param name="IsCompared">Только для просмотра: левая половина кадра без эффектов.</param>
internal sealed record MontagePicture(FrameSize Size, string PixelFormat, bool IsHdr = false, bool IsPreview = false, bool IsCompared = false);

/// <param name="Tracks">Дорожка каждого куска; null – тишина.</param>
internal sealed record MontageSound(string Layout, IReadOnlyList<MediaTrack?> Tracks);
