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
            inputs.AddRange(Input(clip, clip.Start.TotalSeconds + (Math.Max(0, at - item.At.TotalSeconds) * clip.Speed) - 0.001, seconds, video));
            var box = video with { Size = new(MontageFormat.Even(video.Size.Width * frame.Size / 100.0), MontageFormat.Even(video.Size.Height * frame.Size / 100.0)) };
            var look = Look(montage, track, clip.Effects, box, $"l{layer}", isLayer: true);
            List<string> filters = [$"{Timing(clip, rate, video)}{look}", "tpad=stop=-1:stop_mode=clone", $"trim=end_frame={Number(frames)}", stamp, "format=yuva420p"];
            if (frame.Opacity < 100)
            {
                filters.Add($"lut=a=val*{Number(frame.Opacity / 100.0)}");
            }

            filters.AddRange(Fades(item.FadeIn.TotalSeconds, item.FadeOut.TotalSeconds, item.Length.TotalSeconds, at - item.At.TotalSeconds, seconds, ":alpha=1"));
            graph.Add($"[{Number(count++)}:{Number(track.Index)}]{string.Join(',', filters)}[l{layer}]");
            graph.Add($"[b{layer}][l{layer}]overlay=x=(W-w)/2+W*{Number(frame.X / 100.0)}:y=(H-h)/2+H*{Number(frame.Y / 100.0)}:format=auto,format={video.PixelFormat}[b{++layer}]");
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

        void AddClip(MontageClip clip, double start, double from, int length, string name)
        {
            inputs.AddRange(Input(clip, clip.Start.TotalSeconds + (Math.Max(0, from - start) * clip.Speed) - 0.001, length / rate, video));
            graph.Add($"{Picture(montage, clip, count, rate, video, $"g{count}")},tpad=stop=-1:stop_mode=clone,trim=end_frame={Number(length)},{stamp}{name}");
            count++;
        }
    }

    /// <summary>Появление и исчезновение, если они попадают в этот отрезок.</summary>
    /// <param name="length">Сколько длится то, что появляется.</param>
    /// <param name="at">Сколько его уже прошло к началу отрезка.</param>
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
