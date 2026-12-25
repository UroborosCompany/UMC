// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;

namespace UMC.Core.Montages;

/// <summary>Ролик из нескольких дорожек: картинка собирается слоями, а звук отдельно, в <see cref="SoundMix"/>.</summary>
internal static partial class MontageGraph
{
    // Весь текст отрезка уходит в командную строку, а в Windows её длина ограничена.
    private const int MostCaptions = 25;
    private const int MostLetters = 3000;

    /// <summary>Делит ролик там, где меняется набор слоёв: в каждом отрезке читаются только видео, которые в нём видны.</summary>
    private static List<MontagePart> SplitLayers(Montage montage, double rate)
    {
        var total = Frame(montage.Length);
        SortedSet<int> cuts = [];
        if (montage.FadeIn > TimeSpan.Zero)
        {
            cuts.Add(Frame(montage.FadeIn));
        }

        if (montage.FadeOut > TimeSpan.Zero)
        {
            cuts.Add(total - Frame(montage.FadeOut));
        }

        foreach (var item in montage.Layers.Where(l => l.IsSeen && l.Kind == LayerKind.Video).SelectMany(l => l.Items))
        {
            cuts.Add(Frame(item.At));
            cuts.Add(Frame(item.End));
        }

        var (count, letters) = (0, 0);
        foreach (var item in Texts(montage))
        {
            if (count == MostCaptions || (count > 0 && letters + item.Text!.Text.Length > MostLetters))
            {
                cuts.Add(Frame(item.At));
                (count, letters) = (0, 0);
            }

            count++;
            letters += item.Text!.Text.Length;
        }

        List<MontagePart> parts = [];
        var done = 0;
        for (var i = 0; i < montage.Clips.Count; i++)
        {
            var start = montage.StartOf(i);
            var end = Frame(start + montage.Clips[i].Length);
            var to = Frame(start + montage.Clips[i].Length - montage.Overlap(i));
            Add(-1, MontagePartKind.Empty, done, Frame(start));
            Add(i, MontagePartKind.Body, Math.Max(done, Frame(start)), to);
            if (montage.Overlap(i) > TimeSpan.Zero)
            {
                Add(i, MontagePartKind.Transition, to, end);
            }

            done = Math.Max(done, end);
        }

        Add(-1, MontagePartKind.Empty, done, total);
        return parts;

        int Frame(TimeSpan time) => (int)Math.Round(time.TotalSeconds * rate);

        void Add(int clip, MontagePartKind kind, int from, int to)
        {
            var first = from;
            foreach (var cut in cuts.Where(c => c > from && c < to).Append(to))
            {
                if (cut > first)
                {
                    parts.Add(new MontagePart(clip, kind, first, cut - first, first - from, to - from));
                    first = cut;
                }
            }
        }
    }

    /// <returns>Входы и граф с выходом [v].</returns>
    private static (List<string> Inputs, string Graph) BuildLayers(Montage montage, MontagePart part, int skip, double rate, MontagePicture video)
    {
        List<string> inputs = [];
        List<string> graph = [];
        var count = 0;
        var first = part.First + skip;
        var frames = part.Frames - skip;
        var (at, seconds) = (first / rate, frames / rate);
        var stamp = $"setpts=N/({RateText(rate)})/TB";
        if (part.Kind == MontagePartKind.Empty || montage.Main.IsHidden)
        {
            graph.Add($"color=black:s={Number(video.Size.Width)}x{Number(video.Size.Height)}:r={RateText(rate)},format={video.PixelFormat},"
                + $"setparams=range=tv:colorspace=bt709:color_primaries=bt709:color_trc=bt709,trim=end_frame={Number(frames)},{stamp}[b0]");
        }
        else if (part.Kind == MontagePartKind.Transition)
        {
            // Переход зависит от времени: считаем его целиком и лишнее отрезаем.
            var lead = part.Lead + skip;
            var begin = (first - lead) / rate;
            for (var k = 0; k < 2; k++)
            {
                AddClip(montage.Clips[part.Clip + k], montage.StartOf(part.Clip + k).TotalSeconds, begin, part.Whole, $"[t{k}]");
            }

            graph.Add($"[t0][t1]xfade=transition={Name(montage.Clips[part.Clip].Transition)}:duration={Number(part.Whole / rate)}:offset=0,"
                + $"trim=start_frame={Number(lead)}:end_frame={Number(lead + frames)},{stamp}[b0]");
        }
        else
        {
            AddClip(montage.Clips[part.Clip], montage.StartOf(part.Clip).TotalSeconds, at, frames, "[b0]");
        }

        var layer = 0;
        // Нижние дорожки рисуются первыми.
        foreach (var item in montage.Layers.Where(l => l.IsSeen && l.Kind == LayerKind.Video).Reverse()
            .Select(l => l.Items.FirstOrDefault(i => Math.Round(i.At.TotalSeconds * rate) <= first && Math.Round(i.End.TotalSeconds * rate) > first)))
        {
            if (item is null)
            {
                continue;
            }

            var clip = item.Clip!;
            var (track, frame) = (clip.Video, item.Frame);
            // Сколько куска прошло к началу отрезка: точки движения считаются в секундах от начала куска.
            var gone = Math.Max(0, at - item.At.TotalSeconds);
            inputs.AddRange(Input(clip, clip.Start.TotalSeconds + (gone * clip.Speed) - 0.001, seconds, video));
            if (item.HasMotion)
            {
                layer = AddMoving(item, clip, layer);
                continue;
            }

            var box = video with { Size = new(MontageFormat.Even(video.Size.Width * frame.Size / 100.0), MontageFormat.Even(video.Size.Height * frame.Size / 100.0)) };
            var look = Look(montage, track, clip.Applied, box, $"l{layer}", isLayer: true);
            List<string> filters = [$"{Timing(clip, rate, video)}{look}", "tpad=stop=-1:stop_mode=clone", $"trim=end_frame={Number(frames)}", stamp, "format=yuva420p"];
            if (item.Key.IsOn)
            {
                filters.AddRange(Key(item.Key));
            }

            filters.AddRange(Shape(frame.Shape));
            if (frame.Opacity < 100)
            {
                filters.Add($"lut=a=val*{Number(frame.Opacity / 100.0)}");
            }

            filters.AddRange(Fades(item.FadeIn.TotalSeconds, item.FadeOut.TotalSeconds, item.Length.TotalSeconds, gone, seconds, ":alpha=1"));
            graph.Add($"[{Number(count++)}:{Number(track.Index)}]{string.Join(',', filters)}[l{layer}]");
            layer = Compose(layer, item, $"overlay=x=(W-w)/2+W*{Number(frame.X / 100.0)}:y=(H-h)/2+H*{Number(frame.Y / 100.0)}:format=auto");
        }

        List<string> last = [];
        var texts = Texts(montage).Where(i => i.At.TotalSeconds < at + seconds && i.End.TotalSeconds > at).ToList();
        if (texts.Count > 0)
        {
            // Время в тексте – от начала ролика, поэтому на это время переводим и кадры.
            last.Add($"setpts=PTS+{Number(at)}/TB");
            last.Add(Captions([.. texts.Select(i => (i.Text!, i.At.TotalSeconds, i.End.TotalSeconds))], video.Size));
            last.Add($"setpts=PTS-{Number(at)}/TB");
        }

        last.AddRange(Fades(montage.FadeIn.TotalSeconds, montage.FadeOut.TotalSeconds, montage.Length.TotalSeconds, at, seconds, ""));
        var result = $"[b{layer}]{(last.Count > 0 ? string.Join(',', last) : "null")}";
        if (montage.Watermark is { } mark)
        {
            inputs.AddRange(["-i", FfmpegTools.FileUrl(mark.Path)]);
            graph.Add($"{result}[vm]");
            graph.Add(Mark(mark, count, video));
            result = Marked(mark, video);
        }

        graph.Add($"{result}[v]");
        return (inputs, string.Join(';', graph));

        // Видео на дорожке двигается: сдвиг, размер и поворот считаются на каждом кадре.
        int AddMoving(LayerItem item, MontageClip clip, int layer)
        {
            var (track, frame, motion) = (clip.Video, item.Frame, item.Motion);
            var look = Look(montage, track, clip.Applied, video, $"l{layer}", isLayer: true);
            List<string> filters = [$"{Timing(clip, rate, video)}{look}"];
            if (item.Key.IsOn)
            {
                filters.AddRange(Key(item.Key));
            }

            filters.AddRange(["tpad=stop=-1:stop_mode=clone", $"trim=end_frame={Number(frames)}", stamp, "format=yuva420p"]);
            filters.AddRange(Shape(frame.Shape));
            var gone = Math.Max(0, at - item.At.TotalSeconds);
            if (motion.Rotate.IsMoved || frame.Rotate != 0)
            {
                filters.Add(TurnTo(MotionText(motion.Rotate, motion.Ease, frame.Rotate, gone), video.Size.Width, video.Size.Height, motion.Rotate, frame.Rotate));
            }

            if (motion.Size.IsMoved)
            {
                filters.Add(Stretch(MotionText(motion.Size, motion.Ease, frame.Size, gone)));
            }
            else if (frame.Size != 100)
            {
                filters.Add(StretchTo(frame.Size));
            }

            if (motion.Opacity.IsMoved)
            {
                filters.Add(Shade(MotionText(motion.Opacity, motion.Ease, frame.Opacity, gone)));
            }
            else if (frame.Opacity < 100)
            {
                filters.Add($"lut=a=val*{Number(frame.Opacity / 100.0)}");
            }

            filters.AddRange(Fades(item.FadeIn.TotalSeconds, item.FadeOut.TotalSeconds, item.Length.TotalSeconds, gone, seconds, ":alpha=1"));
            graph.Add($"[{Number(count++)}:{Number(track.Index)}]{string.Join(',', filters)}[l{layer}]");
            return Compose(layer, item, Place(MotionText(motion.X, motion.Ease, frame.X, gone), MotionText(motion.Y, motion.Ease, frame.Y, gone)));
        }

        // Кладёт слой на кадр: обычное наложение или выбранный способ смешивания.
        int Compose(int layer, LayerItem item, string place)
        {
            var frame = item.Frame;
            if (frame.Blend is BlendMode.Normal)
            {
                graph.Add($"[b{layer}][l{layer}]{place},format={video.PixelFormat}[b{layer + 1}]");
                return layer + 1;
            }

            // Наложение идёт по всему кадру, поэтому слой сперва кладётся на прозрачный кадр той же величины.
            graph.Add($"color=c=black@0:s={video.Size.Width}x{video.Size.Height}:r={Number(rate)},format=yuva420p,colorchannelmixer=aa=0[cv{layer}]");
            graph.Add($"[cv{layer}][l{layer}]{place},format=yuva420p,split[pm{layer}][pa{layer}]");
            // Смешивать можно только в цвете без прозрачности, поэтому прозрачность идёт отдельно – маской.
            graph.Add($"[b{layer}]split[bu{layer}][bg{layer}]");
            graph.Add($"[bu{layer}]format=gbrp[bc{layer}]");
            graph.Add($"[pm{layer}]format=gbrp[pc{layer}]");
            graph.Add($"[bc{layer}][pc{layer}]blend=all_mode={BlendName(frame.Blend)}[bx{layer}]");
            graph.Add($"[pa{layer}]alphaextract[am{layer}]");
            graph.Add($"[bg{layer}]format=gbrp[ba{layer}]");
            graph.Add($"[ba{layer}][bx{layer}][am{layer}]maskedmerge,format={video.PixelFormat}[b{layer + 1}]");
            return layer + 1;
        }

        void AddClip(MontageClip clip, double start, double from, int length, string name)
        {
            inputs.AddRange(Input(clip, clip.Start.TotalSeconds + (Math.Max(0, from - start) * clip.Speed) - 0.001, length / rate, video));
            var chain = $"{Picture(montage, clip, count, rate, video, $"g{count}")},tpad=stop=-1:stop_mode=clone,trim=end_frame={Number(length)},{stamp}";
            if (clip.Applied.Motion is var motion && motion.IsChanged)
            {
                AddDriven(chain, clip, motion, Math.Max(0, from - start), length, name);
            }
            else
            {
                graph.Add($"{chain}{name}");
            }

            count++;
        }

        // Кусок главной дорожки, который двигается: кадр становится слоем над чёрным фоном.
        void AddDriven(string chain, MontageClip clip, Motion motion, double gone, int length, string name)
        {
            var (w, h) = (Number(video.Size.Width), Number(video.Size.Height));
            var (x, y) = (MotionText(motion.X, motion.Ease, motion.X.Start, gone), MotionText(motion.Y, motion.Ease, motion.Y.Start, gone));
            var (size, rotate, opacity) = (MotionText(motion.Size, motion.Ease, motion.Size.Start, gone), MotionText(motion.Rotate, motion.Ease, motion.Rotate.Start, gone),
                MotionText(motion.Opacity, motion.Ease, motion.Opacity.Start, gone));
            List<string> steps = [];
            if (motion.Rotate.IsMoved || motion.Rotate.Start != 0)
            {
                steps.Add(TurnTo(rotate, video.Size.Width, video.Size.Height, motion.Rotate, motion.Rotate.Start));
            }

            if (motion.Size.IsMoved)
            {
                steps.Add(Stretch(size));
            }
            else if (Math.Abs(motion.Size.Start - 100) > 0.001)
            {
                steps.Add(StretchTo(motion.Size.Start));
            }

            if (motion.Opacity.IsMoved)
            {
                steps.Add(Shade(opacity));
            }
            else if (motion.Opacity.Start < 100)
            {
                steps.Add($"lut=a=val*{Number(motion.Opacity.Start / 100.0)}");
            }

            var (inner, black) = ($"m{count}", $"bg{count}");
            graph.Add($"{chain}[{inner}]");
            graph.Add(steps.Count > 0 ? $"[{inner}]{string.Join(',', steps)}[{inner}s]" : $"[{inner}]null[{inner}s]");
            graph.Add($"color=black:s={w}x{h}:r={RateText(rate)},format={video.PixelFormat},trim=end_frame={Number(length)}[{black}]");
            graph.Add($"[{black}][{inner}s]{Place(x, y)},format={video.PixelFormat}{name}");
        }
    }

    /// <summary>Появление и исчезновение, если они попадают в этот отрезок.</summary>
    /// <param name="length">Сколько длится то, что появляется.</param>
    /// <param name="at">Сколько его уже прошло к началу отрезка.</param>
    /// <summary>Что видно от куска: форма задаётся прозрачностью по краям.</summary>
    private static IEnumerable<string> Shape(ItemShape shape)
    {
        const string Keep = "lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)'";
        // Скругление – восьмая часть меньшей стороны, как у плашек в макете.
        const string Corner = "(min(W,H)*0.12)";
        return shape switch
        {
            ItemShape.Circle => [$"geq={Keep}:a='255*clip((min(W,H)*0.5-hypot(X-W/2,Y-H/2))/2,0,1)'"],
            ItemShape.Rounded =>
            [
                $"geq={Keep}:a='255*clip(({Corner}-hypot(max(abs(X-W/2)-(W/2-{Corner}),0),max(abs(Y-H/2)-(H/2-{Corner}),0)))/2,0,1)'",
            ],
            _ => [],
        };
    }

    /// <summary>Название наложения для ffmpeg.</summary>
    private static string BlendName(BlendMode blend) => blend switch
    {
        BlendMode.Multiply => "multiply",
        BlendMode.Screen => "screen",
        BlendMode.Overlay => "overlay",
        BlendMode.SoftLight => "softlight",
        BlendMode.Difference => "difference",
        _ => "normal",
    };

    private static IEnumerable<string> Fades(double fadeIn, double fadeOut, double length, double at, double seconds, string more)
    {
        var isStart = fadeIn > 0 && at < fadeIn;
        var isEnd = fadeOut > 0 && at + seconds > length - fadeOut;
        if (!isStart && !isEnd)
        {
            yield break;
        }

        yield return $"setpts=PTS+{Number(Math.Max(0, at))}/TB";
        if (isStart)
        {
            yield return $"fade=t=in:st=0:d={Number(fadeIn)}{more}";
        }

        if (isEnd)
        {
            yield return $"fade=t=out:st={Number(Math.Max(0, length - fadeOut))}:d={Number(fadeOut)}{more}";
        }

        yield return $"setpts=PTS-{Number(Math.Max(0, at))}/TB";
    }

    private static IEnumerable<LayerItem> Texts(Montage montage) => montage.Layers.Where(l => l.IsSeen && l.Kind == LayerKind.Text)
        .SelectMany(l => l.Items).Where(i => i.Text is { Text.Length: > 0 }).OrderBy(i => i.At);
}
