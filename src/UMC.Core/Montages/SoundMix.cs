// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Что сделать со звуком куска: частоты, шум и сглаживание.</summary>
/// <param name="Eq">Пять полос частот в децибелах: 100, 300, 1000, 3000 и 8000 Гц.</param>
/// <param name="Noise">Убрать шум: от 0 до 100.</param>
/// <param name="IsEvened">Сгладить тихое и громкое.</param>
internal sealed record AudioLook(IReadOnlyList<int> Eq, int Noise, bool IsEvened)
{
    public static AudioLook None { get; } = new([0, 0, 0, 0, 0], 0, false);

    public bool IsChanged => Noise > 0 || IsEvened || Eq.Any(v => v != 0);

    public static AudioLook Of(ClipEffects effects) =>
        !effects.IsSoundChanged ? None : new(effects.Eq, effects.AudioNoise, effects.IsAudioEvened);
}

/// <summary>Кусок звука на своём месте ролика. Всё в секундах.</summary>
/// <param name="From">С какого места исходного файла.</param>
/// <param name="Length">Сколько длится в ролике.</param>
/// <param name="FadeIn">Нарастание; ноль – сразу.</param>
/// <param name="IsCrossed">Нарастание и затухание – это переход к соседнему куску.</param>
/// <param name="Group">Дорожка ролика: 0 – главная, дальше номера дорожек.</param>
/// <param name="Gain">Громкость всей дорожки в децибелах.</param>
internal sealed record SoundPiece(MediaInfo Source, MediaTrack Track, double At, double From, double Length, double Speed, double Volume, double FadeIn, double FadeOut, bool IsCrossed)
{
    /// <summary>Дорожка ролика: 0 – главная, дальше номера дорожек.</summary>
    public int Group { get; init; }

    /// <summary>Громкость всей дорожки в децибелах: 0 – как есть.</summary>
    public int Gain { get; init; }

    /// <summary>Здесь говорят.</summary>
    public bool IsVoice { get; init; }

    /// <summary>Дорожка становится тише, когда говорят.</summary>
    public bool IsDucked { get; init; }

    /// <summary>Частоты, шум и сглаживание куска.</summary>
    public AudioLook Look { get; init; } = AudioLook.None;
}

/// <summary>Сводит звук всех дорожек. Каждый кусок читается один раз и целиком, поэтому внутри него нет щелчков на стыках.</summary>
internal static class SoundMix
{
    /// <summary>Столько файлов ffmpeg открывает за один раз.</summary>
    public const int Most = 24;

    // Кодекам MP3 и AAC нужно немного разогнаться, иначе начало звучит иначе.
    private const double Warmup = 0.5;

    // Частоты пяти полос: те же подписи, что в панели.
    private static readonly int[] Bands = [100, 300, 1000, 3000, 8000];

    /// <param name="main">Какую звуковую дорожку взять у куска главной дорожки; null – никакую.</param>
    public static IReadOnlyList<SoundPiece> Pieces(Montage montage, Func<MontageClip, MediaTrack?> main)
    {
        List<SoundPiece> pieces = [];
        var length = montage.Length.TotalSeconds;
        for (var i = 0; i < montage.Clips.Count && !montage.Main.IsMuted; i++)
        {
            var clip = montage.Clips[i];
            Add(clip, main(clip), montage.StartOf(i), montage.Overlap(i - 1), montage.Overlap(i), isCrossed: true, montage.Main, 0);
        }

        foreach (var layer in montage.Layers.Where(l => l.IsHeard))
        {
            foreach (var item in layer.Items)
            {
                Add(item.Clip!, MontagePlanner.Chosen(item.Clip!, MontageAudio.Main).FirstOrDefault(), item.At, item.FadeIn, item.FadeOut, isCrossed: false, layer.State, layer.Id);
            }
        }

        return [.. pieces.OrderBy(p => p.At)];

        void Add(MontageClip clip, MediaTrack? track, TimeSpan at, TimeSpan fadeIn, TimeSpan fadeOut, bool isCrossed, TrackState state, int group)
        {
            var effects = clip.Applied;
            if (track is not null && effects.Volume > 0 && at.TotalSeconds < length)
            {
                // Своё плавное появление и уход звука куска складывается с переходом и появлением всего ролика.
                var (fade, end) = (fadeIn.TotalSeconds, fadeOut.TotalSeconds);
                var most = clip.Length.TotalSeconds;
                if (effects.SoundFadeIn > TimeSpan.Zero)
                {
                    fade = Math.Max(fade, Math.Min(effects.SoundFadeIn.TotalSeconds, most));
                    isCrossed = false;
                }

                if (effects.SoundFadeOut > TimeSpan.Zero)
                {
                    end = Math.Max(end, Math.Min(effects.SoundFadeOut.TotalSeconds, most));
                    isCrossed = false;
                }

                pieces.Add(new SoundPiece(
                    clip.Source, track, at.TotalSeconds, clip.Start.TotalSeconds, most, clip.Speed,
                    effects.Volume / 100.0, fade, end, isCrossed)
                {
                    Group = group,
                    Gain = Math.Clamp(state.Gain, -60, 12),
                    IsVoice = state.IsVoice,
                    IsDucked = state.IsDucked,
                    Look = AudioLook.Of(effects),
                });
            }
        }
    }

    /// <summary>Сводит куски на участке ролика.</summary>
    /// <param name="film">null – промежуточный файл: без появления, ухода и защиты от перегрузки.</param>
    /// <param name="duck">Насколько тише становятся дорожки, когда говорят, дБ.</param>
    /// <returns>Входы и граф с выходом [a].</returns>
    public static (List<string> Inputs, string Graph) Build(IReadOnlyList<SoundPiece> pieces, Montage? film, double from, double length, string layout, int duck = 0)
    {
        List<string> inputs = [];
        List<string> graph = [];
        List<Stem> stems = [];
        var count = 0;
        foreach (var group in pieces.Where(p => p.At < from + length && p.At + p.Length > from).GroupBy(p => p.Group))
        {
            List<string> names = [];
            foreach (var piece in group)
            {
                var passed = Math.Max(0, from - piece.At);
                var seconds = Math.Min(piece.Length - passed, from + length - Math.Max(from, piece.At));
                var start = piece.From + (passed * piece.Speed);
                var early = Math.Min(start, Warmup);
                inputs.AddRange(["-vn", "-sn", "-dn", "-ss", N(start - early), "-t", N(early + (seconds * piece.Speed) + 0.5), "-i", FfmpegTools.FileUrl(piece.Source.Path)]);
                var filters = $"[{N(count)}:{N(piece.Track.Index)}]aresample={N(MontageGraph.SampleRate)}:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts={layout}";
                if (early > 0)
                {
                    filters += $",atrim=start={N(early)},asetpts=N/SR/TB";
                }

                filters += Tempo(piece.Speed) + Filters(piece.Look);
                if (piece.Volume != 1)
                {
                    filters += $",volume={N(piece.Volume)}";
                }

                // adelay сбивает время у последних кадров, поэтому после него оно отсчитывается заново.
                var delay = Math.Max(0, piece.At - from);
                graph.Add($"{filters},atrim=duration={N(seconds)}{Fades(piece.FadeIn, piece.FadeOut, piece.Length, passed, seconds, piece.IsCrossed ? ":curve=qsin" : "")}"
                    + $"{(delay > 0 ? $",adelay={N(Math.Round(delay * MontageGraph.SampleRate))}S:all=1,asetpts=N/SR/TB" : "")}[s{count}]");
                names.Add($"[s{count}]");
                count++;
            }

            // Звук каждой дорожки сводится отдельно: так у неё своя громкость, а музыку можно приглушить под речь.
            var stem = $"t{stems.Count}";
            graph.Add(names.Count == 1 ? $"{names[0]}anull[{stem}]" : $"{string.Concat(names)}amix=inputs={names.Count}:duration=longest:dropout_transition=0:normalize=0[{stem}]");
            var first = group.First();
            var label = stem;
            if (first.Gain != 0)
            {
                graph.Add($"[{stem}]volume={N(Math.Pow(10, first.Gain / 20.0))}[{stem}g]");
                label = stem + "g";
            }

            stems.Add(new Stem(label, first.IsVoice, first.IsDucked));
        }

        var result = MixDown(stems, count == 0, duck);
        graph.Add($"{result}{(film is null ? "" : Finish(film, from, length, isMixed: count > 1))},{MontageGraph.Lasting(length)}[a]");
        return (inputs, string.Join(';', graph));

        // Приглушение под речь: голос управляет громкостью музыки, а сам идёт в общий звук как есть.
        string MixDown(List<Stem> all, bool isEmpty, int hush)
        {
            if (isEmpty || all.Count == 0)
            {
                return $"anullsrc=r={N(MontageGraph.SampleRate)}:cl={layout}";
            }

            List<string> voices = [.. all.Where(s => s.IsVoice).Select(s => $"[{s.Label}]")];
            List<Stem> hushed = [.. all.Where(s => s.IsDucked)];
            List<string> mixed = [];
            if (hush > 0 && voices.Count > 0 && hushed.Count > 0)
            {
                var voice = voices.Count == 1 ? $"{voices[0]}anull" : $"{string.Concat(voices)}amix=inputs={voices.Count}:duration=longest:dropout_transition=0:normalize=0";
                graph.Add($"{voice},asplit={hushed.Count + 1}{string.Concat(Enumerable.Range(0, hushed.Count).Select(i => $"[k{i}]"))}[v]");
                for (var i = 0; i < hushed.Count; i++)
                {
                    var ratio = Math.Pow(10, Math.Clamp(hush, 1, 30) / 20.0);
                    graph.Add($"[{hushed[i].Label}][k{i}]sidechaincompress=threshold=0.01:ratio={N(ratio)}:attack=20:release=350:knee=2:makeup=1:level_sc=1[h{i}]");
                    mixed.Add($"[h{i}]");
                }

                // Все голоса уже сведены в [v]: по отдельности их не добавляем.
                mixed.Add("[v]");
                mixed.AddRange(all.Where(s => !s.IsDucked && !s.IsVoice).Select(s => $"[{s.Label}]"));
            }
            else
            {
                mixed.AddRange(all.Select(s => $"[{s.Label}]"));
            }

            return mixed.Count == 1
                ? $"{mixed[0]}anull"
                : $"{string.Concat(mixed)}amix=inputs={mixed.Count}:duration=longest:dropout_transition=0:normalize=0";
        }
    }

    /// <summary>Частоты, шум и сглаживание куска.</summary>
    public static string Filters(AudioLook look)
    {
        if (!look.IsChanged)
        {
            return "";
        }

        var filters = "";
        if (look.Noise > 0)
        {
            filters += $",afftdn=nr={N(Math.Clamp(look.Noise, 1, 97))}:nf=-35";
        }

        for (var i = 0; i < Bands.Length && i < look.Eq.Count; i++)
        {
            if (look.Eq[i] != 0)
            {
                filters += $",equalizer=f={N(Bands[i])}:width_type=o:width=1.2:g={N(look.Eq[i])}";
            }
        }

        if (look.IsEvened)
        {
            filters += ",dynaudnorm=framelen=200:gausssize=11:peak=0.9:maxgain=10";
        }

        return filters;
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

    /// <summary>Сведённая дорожка ролика и её роль в приглушении.</summary>
    private sealed record Stem(string Label, bool IsVoice, bool IsDucked);
}
