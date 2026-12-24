// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Кусок звука на своём месте ролика. Всё в секундах.</summary>
/// <param name="From">С какого места исходного файла.</param>
/// <param name="Length">Сколько длится в ролике.</param>
/// <param name="FadeIn">Нарастание; ноль – сразу.</param>
/// <param name="IsCrossed">Нарастание и затухание – это переход к соседнему куску.</param>
internal sealed record SoundPiece(MediaInfo Source, MediaTrack Track, double At, double From, double Length, double Speed, double Volume, double FadeIn, double FadeOut, bool IsCrossed);

/// <summary>Сводит звук всех дорожек. Каждый кусок читается один раз и целиком, поэтому внутри него нет щелчков на стыках.</summary>
internal static class SoundMix
{
    /// <summary>Столько файлов ffmpeg открывает за один раз.</summary>
    public const int Most = 24;

    // Кодекам MP3 и AAC нужно немного разогнаться, иначе начало звучит иначе.
    private const double Warmup = 0.5;

    /// <param name="main">Какую звуковую дорожку взять у куска главной дорожки; null – никакую.</param>
    public static IReadOnlyList<SoundPiece> Pieces(Montage montage, Func<MontageClip, MediaTrack?> main)
    {
        List<SoundPiece> pieces = [];
        var length = montage.Length.TotalSeconds;
        for (var i = 0; i < montage.Clips.Count && !montage.Main.IsMuted; i++)
        {
            var clip = montage.Clips[i];
            Add(clip, main(clip), montage.StartOf(i), montage.Overlap(i - 1), montage.Overlap(i), isCrossed: true);
        }

        foreach (var item in montage.Layers.Where(l => l.IsHeard).SelectMany(l => l.Items))
        {
            Add(item.Clip!, MontagePlanner.Chosen(item.Clip!, MontageAudio.Main).FirstOrDefault(), item.At, item.FadeIn, item.FadeOut, isCrossed: false);
        }

        return [.. pieces.OrderBy(p => p.At)];

        void Add(MontageClip clip, MediaTrack? track, TimeSpan at, TimeSpan fadeIn, TimeSpan fadeOut, bool isCrossed)
        {
            if (track is not null && clip.Effects.Volume > 0 && at.TotalSeconds < length)
            {
                pieces.Add(new SoundPiece(
                    clip.Source, track, at.TotalSeconds, clip.Start.TotalSeconds, clip.Length.TotalSeconds, clip.Speed,
                    clip.Effects.Volume / 100.0, fadeIn.TotalSeconds, fadeOut.TotalSeconds, isCrossed));
            }
        }
    }

    /// <summary>Сводит куски на участке ролика.</summary>
    /// <param name="film">null – промежуточный файл: без появления, ухода и защиты от перегрузки.</param>
    /// <returns>Входы и граф с выходом [a].</returns>
    public static (List<string> Inputs, string Graph) Build(IReadOnlyList<SoundPiece> pieces, Montage? film, double from, double length, string layout)
    {
        List<string> inputs = [];
        List<string> graph = [];
        foreach (var piece in pieces.Where(p => p.At < from + length && p.At + p.Length > from))
        {
            var n = graph.Count;
            var passed = Math.Max(0, from - piece.At);
            var seconds = Math.Min(piece.Length - passed, from + length - Math.Max(from, piece.At));
            var start = piece.From + (passed * piece.Speed);
            var early = Math.Min(start, Warmup);
            inputs.AddRange(["-vn", "-sn", "-dn", "-ss", N(start - early), "-t", N(early + (seconds * piece.Speed) + 0.5), "-i", FfmpegTools.FileUrl(piece.Source.Path)]);
            var filters = $"[{N(n)}:{N(piece.Track.Index)}]aresample={N(MontageGraph.SampleRate)}:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts={layout}";
            if (early > 0)
            {
                filters += $",atrim=start={N(early)},asetpts=N/SR/TB";
            }

            filters += Tempo(piece.Speed);
            if (piece.Volume != 1)
            {
                filters += $",volume={N(piece.Volume)}";
            }

            // adelay сбивает время у последних кадров, поэтому после него оно отсчитывается заново.
            var delay = Math.Max(0, piece.At - from);
            graph.Add($"{filters},atrim=duration={N(seconds)}{Fades(piece.FadeIn, piece.FadeOut, piece.Length, passed, seconds, piece.IsCrossed ? ":curve=qsin" : "")}"
                + $"{(delay > 0 ? $",adelay={N(Math.Round(delay * MontageGraph.SampleRate))}S:all=1,asetpts=N/SR/TB" : "")}[s{n}]");
        }

        var result = graph.Count switch
        {
            0 => $"anullsrc=r={N(MontageGraph.SampleRate)}:cl={layout}",
            1 => "[s0]anull",
            var count => $"{string.Concat(Enumerable.Range(0, count).Select(i => $"[s{i}]"))}amix=inputs={count}:duration=longest:dropout_transition=0:normalize=0",
        };
        graph.Add($"{result}{(film is null ? "" : Finish(film, from, length, isMixed: graph.Count > 1))},{MontageGraph.Lasting(length)}[a]");
        return (inputs, string.Join(';', graph));
    }

    /// <summary>Появление и уход всего ролика. Сумма нескольких звуков бывает громче предела: пики приглушаются.</summary>
    public static string Finish(Montage film, double from, double length, bool isMixed) =>
        (isMixed ? ",alimiter=limit=0.97:level=0:latency=1,asetpts=N/SR/TB" : "")
        + Fades(film.FadeIn.TotalSeconds, film.FadeOut.TotalSeconds, film.Length.TotalSeconds, from, length, "");

    /// <summary>За один раз темп меняется не больше чем вдвое.</summary>
    public static string Tempo(double speed)
    {
        var filters = "";
        while (Math.Abs(speed - 1) > 0.001)
        {
            var step = Math.Clamp(speed, 0.5, 2);
            filters += $",atempo={N(step)}";
            speed /= step;
        }

        return filters;
    }

    private static string Fades(double fadeIn, double fadeOut, double length, double passed, double seconds, string curve)
    {
        var isStart = fadeIn > 0 && passed < fadeIn;
        var isEnd = fadeOut > 0 && passed + seconds > length - fadeOut;
        return !isStart && !isEnd ? ""
            : $",asetpts=PTS+{N(passed)}/TB"
                + (isStart ? $",afade=t=in:st=0:d={N(fadeIn)}{curve}" : "")
                + (isEnd ? $",afade=t=out:st={N(Math.Max(0, length - fadeOut))}:d={N(fadeOut)}{curve}" : "")
                + $",asetpts=PTS-{N(passed)}/TB";
    }

    private static string N(double value) => MontageGraph.Number(value);
}
