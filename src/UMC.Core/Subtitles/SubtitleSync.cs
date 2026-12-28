// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Subtitles;

/// <summary>Точка привязки: где строка стоит в субтитрах и где она должна стоять в видео.</summary>
/// <param name="InSubtitles">Начало строки в файле субтитров.</param>
/// <param name="InVideo">Куда эта строка встаёт в видео.</param>
public sealed record SyncPoint(TimeSpan InSubtitles, TimeSpan InVideo);

/// <summary>Синхронизация по точкам: субтитры от другой версии видео встают на свои места.</summary>
public static class SubtitleSync
{
    /// <summary>Ставит время всех строк по точкам привязки.</summary>
    /// <remarks>
    /// Одна точка — просто сдвиг. Две и больше — между соседними точками время идёт по прямой,
    /// а до первой и после последней продолжается наклон ближнего участка: так лечится видео,
    /// из которого вырезали куски.
    /// </remarks>
    public static SubtitleContent Anchor(this SubtitleContent content, IReadOnlyList<SyncPoint> points)
    {
        var clean = Clean(points);
        return clean.Count == 0
            ? content
            : content with
            {
                Lines =
                [
                    .. content.Lines.Select(line =>
                    {
                        var start = Map(clean, line.Start);
                        var end = Map(clean, line.End);
                        // Совсем короткий участок не должен схлопнуть строку в точку.
                        return line with { Start = start, End = end > start ? end : start + line.Duration };
                    }),
                ],
            };
    }

    /// <summary>Куда встанет время субтитров в видео.</summary>
    public static TimeSpan Map(IReadOnlyList<SyncPoint> points, TimeSpan subtitle)
    {
        var clean = Clean(points);
        if (clean.Count == 0)
        {
            return subtitle;
        }

        if (clean.Count == 1)
        {
            return Max(TimeSpan.Zero, subtitle + (clean[0].InVideo - clean[0].InSubtitles));
        }

        // Ищем участок, в который попало время. До первой точки — первый участок, после последней — последний.
        var index = 0;
        while (index < clean.Count - 2 && subtitle > clean[index + 1].InSubtitles)
        {
            index++;
        }

        var (from, to) = (clean[index], clean[index + 1]);
        var slope = (to.InVideo - from.InVideo) / (to.InSubtitles - from.InSubtitles);
        return Max(TimeSpan.Zero, from.InVideo + (subtitle - from.InSubtitles) * slope);
    }

    /// <summary>Что не так с точками; null — считать можно.</summary>
    public static string? Check(IReadOnlyList<SyncPoint> points) => points.Count switch
    {
        0 => "нет ни одной точки",
        _ when points.Count != Clean(points).Count => "точки повторяются или идут не по порядку",
        _ => null,
    };

    /// <summary>Точки по порядку и без повторов: считать по ним можно всегда.</summary>
    public static IReadOnlyList<SyncPoint> Clean(IReadOnlyList<SyncPoint> points)
    {
        List<SyncPoint> clean = [];
        foreach (var point in points.OrderBy(p => p.InSubtitles))
        {
            // Две точки на одном времени субтитров ничего не говорят о растяжении.
            if (clean.Count == 0 || clean[^1].InSubtitles < point.InSubtitles)
            {
                clean.Add(point);
            }
        }

        return clean;
    }

    /// <summary>Во сколько раз растянуто время между первой и последней точкой; null — растягивать нечего.</summary>
    public static double? Factor(IReadOnlyList<SyncPoint> points)
    {
        var clean = Clean(points);
        if (clean.Count < 2 || clean[^1].InSubtitles == clean[0].InSubtitles)
        {
            return null;
        }

        return (clean[^1].InVideo - clean[0].InVideo) / (clean[^1].InSubtitles - clean[0].InSubtitles);
    }

    private static TimeSpan Max(TimeSpan first, TimeSpan second) => first > second ? first : second;
}
