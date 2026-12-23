// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Nikse.SubtitleEdit.Core.SubtitleFormats;
using static UMC.Core.Subtitles.SubtitleEditing;

namespace UMC.Core.Subtitles;

/// <summary>Время сразу многих строк и файлов целиком: сдвиг, растяжение, частота кадров, разделение и слияние.</summary>
public static class SubtitleTiming
{
    /// <summary>Сдвигает строки. Те, что ушли бы раньше нуля, начинаются с нуля, длительность у них прежняя.</summary>
    /// <param name="from">Номер первой строки, которую сдвигать, с нуля.</param>
    /// <param name="count">Сколько строк сдвигать; null — до конца.</param>
    public static SubtitleContent Shift(this SubtitleContent content, TimeSpan by, int from = 0, int? count = null) => content with
    {
        Lines =
        [
            .. content.Lines.Select((line, i) => i < from || i >= from + (count ?? int.MaxValue - from)
                ? line
                : line with
                {
                    Start = Max(TimeSpan.Zero, line.Start + by),
                    End = Max(TimeSpan.Zero, line.Start + by) + line.Duration,
                }),
        ],
    };

    /// <summary>Расставляет строки по времени. Начавшиеся одновременно остаются в прежнем порядке.</summary>
    /// <returns>Субтитры и новый номер строки <paramref name="index"/>.</returns>
    public static (SubtitleContent Content, int Index) Sort(this SubtitleContent content, int index = 0)
    {
        if (content.IsSorted())
        {
            return (content, index);
        }

        var order = content.Lines.Select((line, i) => (line, i)).OrderBy(x => x.line.Start).ToList();
        return (content with { Lines = [.. order.Select(x => x.line)] }, order.FindIndex(x => x.i == index));
    }

    public static bool IsSorted(this SubtitleContent content) =>
        content.Lines.Zip(content.Lines.Skip(1)).All(pair => pair.First.Start <= pair.Second.Start);

    /// <summary>Пересчитывает время, если субтитры сделаны для видео с другой частотой кадров.</summary>
    /// <param name="from">Для какой частоты сделаны субтитры.</param>
    /// <param name="to">С какой частотой идёт видео.</param>
    public static SubtitleContent ChangeFrameRate(this SubtitleContent content, double from, double to) =>
        content.Scale(from / to, TimeSpan.Zero) with { FrameRate = to };

    /// <summary>Начало самой ранней и самой поздней строки.</summary>
    /// <returns>null, если растягивать нечего: строк меньше двух или все начинаются одновременно.</returns>
    public static (TimeSpan First, TimeSpan Last)? Span(this SubtitleContent content) =>
        content.Lines.Count > 1 && content.Lines.Min(l => l.Start) is var first && content.Lines.Max(l => l.Start) is var last && last > first
            ? (first, last)
            : null;

    /// <summary>Растягивает или сжимает время так, чтобы первая и последняя строки начались в указанных местах.</summary>
    public static SubtitleContent Stretch(this SubtitleContent content, TimeSpan first, TimeSpan last)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(first, last);
        var span = content.Span() ?? throw new InvalidOperationException("Растягивать нечего.");
        var factor = (last - first) / (span.Last - span.First);
        return content.Scale(factor, first - span.First * factor);
    }

    /// <summary>Делит субтитры на две части, если видео разрезано на два файла.</summary>
    /// <param name="at">Место разреза. Строка, которая на него попала, остаётся в первой части.</param>
    /// <param name="fromZero">Отсчитывать время второй части от места разреза.</param>
    public static (SubtitleContent First, SubtitleContent Second) SplitAt(this SubtitleContent content, TimeSpan at, bool fromZero)
    {
        var second = content with { Lines = [.. content.Lines.Where(l => l.Start >= at)] };
        return (content with { Lines = [.. content.Lines.Where(l => l.Start < at)] }, fromZero ? second.Shift(-at) : second);
    }

    /// <summary>Добавляет строки другого файла. Оформление, которого нет в формате первого, пропадает.</summary>
    /// <param name="offset">Сколько прибавить ко времени каждой добавленной строки.</param>
    public static SubtitleContent Append(this SubtitleContent content, SubtitleContent other, TimeSpan offset)
    {
        var added = other.ConvertTo(content.Kind).Shift(offset);
        return (content with
        {
            Lines = [.. content.Lines, .. added.Lines],
            Header = content.Kind.HasAssTags ? JoinStyles(content, added) : content.Header,
        }).Sort().Content;
    }

    private static SubtitleContent Scale(this SubtitleContent content, double factor, TimeSpan offset) => content with
    {
        Lines =
        [
            .. content.Lines.Select(line => line with
            {
                Start = Max(TimeSpan.Zero, Round(line.Start * factor + offset)),
                End = Max(TimeSpan.Zero, Round(line.End * factor + offset)),
            }),
        ],
    };

    /// <summary>Добавляет в заголовок ASS стили второго файла. Если имя стиля занято, остаётся первый.</summary>
    private static string? JoinStyles(SubtitleContent content, SubtitleContent added)
    {
        if (string.IsNullOrEmpty(added.Header) || content.Lines.Count == 0)
        {
            return content.Header ?? added.Header;
        }

        lock (SubtitleContent.Libse)
        {
            var header = string.IsNullOrEmpty(content.Header) ? AdvancedSubStationAlpha.DefaultHeader : content.Header;
            var known = AdvancedSubStationAlpha.GetStylesFromHeader(header).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return AdvancedSubStationAlpha.GetSsaStylesFromHeader(added.Header)
                .Where(s => known.Add(s.Name))
                .Aggregate(header, (all, style) => AdvancedSubStationAlpha.UpdateOrAddStyle(all, style));
        }
    }
}
