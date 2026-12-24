// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.RegularExpressions;

namespace UMC.Core.Subtitles;

/// <summary>Правка субтитров. Каждое действие возвращает новые субтитры, прежние остаются для отмены.</summary>
public static partial class SubtitleEditing
{
    /// <summary>Промежуток между соседними строками.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(40);

    public static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(100);

    // Короче этого делить на две строки незачем.
    private const int ShortText = 22;

    /// <param name="end">Длина видео; null, если она неизвестна.</param>
    /// <returns>Границы, в которых строка не заденет соседей. Уже наложенные строки друг друга не ограничивают.</returns>
    public static (TimeSpan From, TimeSpan To) Room(this SubtitleContent content, int index, TimeSpan? end = null)
    {
        var line = content.Lines[index];
        var from = TimeSpan.Zero;
        var to = end is { } known && known > line.End ? known : end is null ? TimeSpan.MaxValue : line.End;
        if (index > 0 && content.Lines[index - 1].End is var before && before <= line.Start)
        {
            from = Min(line.Start, before + Gap);
        }

        if (index + 1 < content.Lines.Count && content.Lines[index + 1].Start is var after && after >= line.End)
        {
            to = Max(line.End, after - Gap);
        }

        return (from, to);
    }

    public static SubtitleContent WithLine(this SubtitleContent content, int index, SubtitleLine line)
    {
        var lines = content.Lines.ToArray();
        lines[index] = line;
        return content with { Lines = lines };
    }

    public static SubtitleContent WithText(this SubtitleContent content, int index, string text) =>
        content.WithLine(index, content.Lines[index] with { Text = text.ReplaceLineEndings("\n") });

    /// <param name="index">Номер строки; null – все строки.</param>
    public static SubtitleContent WithPlace(this SubtitleContent content, int? index, SubtitlePlace place) => content with
    {
        Lines =
        [
            .. content.Lines.Select((line, i) => index is null || i == index ? line with { Text = place.Put(line.Text, content.Kind) } : line),
        ],
    };

    /// <summary>Переносит строку на новое время, длительность сохраняется, пока хватает места.</summary>
    public static SubtitleContent MoveTo(this SubtitleContent content, int index, TimeSpan start, TimeSpan? end = null)
    {
        var line = content.Lines[index];
        var (from, to) = content.Room(index, end);
        start = Clamp(start, from, Max(from, to - Shortest));
        return content.WithTimes(index, start, Min(to, start + line.Duration));
    }

    /// <summary>Двигает строку целиком: у соседа она останавливается, а не укорачивается.</summary>
    public static SubtitleContent Drag(this SubtitleContent content, int index, TimeSpan start, TimeSpan? end = null)
    {
        var line = content.Lines[index];
        var (from, to) = content.Room(index, end);
        start = Clamp(start, from, Max(from, to - line.Duration));
        return content.WithTimes(index, start, start + line.Duration);
    }

    /// <summary>Меняет начало, конец остаётся на месте.</summary>
    public static SubtitleContent WithStart(this SubtitleContent content, int index, TimeSpan start)
    {
        var line = content.Lines[index];
        var from = content.Room(index).From;
        return content.WithTimes(index, Clamp(start, from, Max(from, line.End - Shortest)), line.End);
    }

    /// <summary>Меняет конец, начало остаётся на месте.</summary>
    public static SubtitleContent WithEnd(this SubtitleContent content, int index, TimeSpan lineEnd, TimeSpan? end = null)
    {
        var line = content.Lines[index];
        var shortest = line.Start + Shortest;
        return content.WithTimes(index, line.Start, Clamp(lineEnd, shortest, Max(shortest, content.Room(index, end).To)));
    }

    /// <summary>Ставит начало строки в указанное место и на столько же сдвигает все следующие.</summary>
    public static SubtitleContent ShiftFrom(this SubtitleContent content, int index, TimeSpan start)
    {
        var by = Max(TimeSpan.Zero, start) - content.Lines[index].Start;
        return content with
        {
            Lines =
            [
                .. content.Lines.Select((line, i) => i < index
                    ? line
                    : line with { Start = Max(TimeSpan.Zero, line.Start + by), End = Max(Shortest, line.End + by) }),
            ],
        };
    }

    /// <summary>Вставляет пустую строку в свободное место.</summary>
    /// <returns>Субтитры и номер новой строки; null, если место занято.</returns>
    public static (SubtitleContent Content, int Index)? Insert(
        this SubtitleContent content,
        TimeSpan start,
        TimeSpan lineEnd,
        TimeSpan? end = null)
    {
        var index = 0;
        while (index < content.Lines.Count && content.Lines[index].Start <= start)
        {
            index++;
        }

        var from = index > 0 ? Max(start, content.Lines[index - 1].End + Gap) : Max(start, TimeSpan.Zero);
        var to = index < content.Lines.Count ? content.Lines[index].Start - Gap : end ?? TimeSpan.MaxValue;
        var until = Min(Max(lineEnd, from + TimeSpan.FromSeconds(0.5)), to);
        if (until - from < TimeSpan.FromSeconds(0.2))
        {
            return null;
        }

        var lines = content.Lines.ToList();
        lines.Insert(index, new SubtitleLine(Round(from), Round(until), ""));
        return (content with { Lines = lines }, index);
    }

    public static SubtitleContent Remove(this SubtitleContent content, int index) =>
        content with { Lines = [.. content.Lines.Where((_, i) => i != index)] };

    /// <summary>Делит строку на две по переносу или посередине. Время делится по числу знаков.</summary>
    /// <returns>null, если делить нечего.</returns>
    public static SubtitleContent? Split(this SubtitleContent content, int index)
    {
        var line = content.Lines[index];
        var text = line.Text.Contains('\n') ? line.Text : Balance(line.Text);
        var at = text.IndexOf('\n');
        if (at < 0 || line.Duration < Shortest * 2 + Gap)
        {
            return null;
        }

        var first = text[..at];
        var second = text[(at + 1)..];
        var share = (double)Length(first) / Math.Max(1, Length(first) + Length(second));
        var middle = Clamp(line.Start + line.Duration * share, line.Start + Shortest + Gap / 2, line.End - Shortest - Gap / 2);

        // Разметка, открытая в первой части, нужна и во второй: «<i>раз|два</i>», «{\an8}раз|два».
        var open = OpenTags(first);
        second = string.Concat(SubtitleLine.Tags().Matches(first).Where(t => t.Value[0] == '{').Select(t => t.Value))
            + string.Concat(open.Select(t => $"<{t}>")) + second;
        first += string.Concat(open.Reverse().Select(t => $"</{t.Split(' ')[0]}>"));

        var lines = content.Lines.ToList();
        lines[index] = line with { End = Round(middle - Gap / 2), Text = first };
        lines.Insert(index + 1, line with { Start = Round(middle + Gap / 2), Text = second });
        return content with { Lines = lines };
    }

    /// <summary>Объединяет строку со следующей.</summary>
    public static SubtitleContent Merge(this SubtitleContent content, int index)
    {
        var line = content.Lines[index];
        var next = content.Lines[index + 1];
        var text = next.Text;
        if (LeadingBlocks(line.Text) is { Length: > 0 } same && text.StartsWith(same, StringComparison.Ordinal))
        {
            text = text[same.Length..];
        }

        var lines = content.Lines.ToList();
        lines[index] = line with { End = Max(line.End, next.End), Text = $"{line.Text}\n{text}".Trim('\n') };
        lines.RemoveAt(index + 1);
        return content with { Lines = lines };
    }

    /// <summary>Делит текст на две примерно равные строки, лучше после знака препинания. Диалоги не трогает.</summary>
    public static string Balance(string text)
    {
        if (IsDialogue(text))
        {
            return text;
        }

        var joined = Unbreak(text);
        var length = Length(joined);
        if (length <= ShortText)
        {
            return joined;
        }

        var tags = SubtitleLine.Tags().Matches(joined);
        var best = -1;
        var bestScore = double.MaxValue;
        var shown = 0;
        var last = ' ';
        for (var i = 0; i < joined.Length; i++)
        {
            if (tags.FirstOrDefault(t => t.Index == i) is { } tag)
            {
                i += tag.Length - 1;
                continue;
            }

            if (joined[i] == ' ' && shown > 0 && shown < length - 1)
            {
                var score = Math.Abs(shown - length / 2.0) - (last is ',' or '.' or '!' or '?' or '…' or ':' or ';' ? 4 : 0);
                if (score < bestScore)
                {
                    (best, bestScore) = (i, score);
                }
            }

            last = joined[i];
            shown++;
        }

        return best < 0 ? joined : $"{joined[..best]}\n{joined[(best + 1)..]}";
    }

    /// <summary>Собирает текст в одну строку.</summary>
    public static string Unbreak(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>Делает курсивом весь текст, а если он уже курсив — убирает.</summary>
    public static string ToggleItalic(string text, SubtitleKind kind)
    {
        var (on, off) = kind.HasAssTags ? (@"{\i1}", @"{\i0}") : ("<i>", "</i>");
        var start = LeadingBlocks(text);
        var rest = text[start.Length..];
        var plain = Italic().Replace(rest, "");
        var isItalic = rest.Length > on.Length + off.Length
            && rest.StartsWith(on, StringComparison.Ordinal)
            && rest.EndsWith(off, StringComparison.Ordinal)
            && Italic().Count(rest) == 2;
        return isItalic ? start + plain : $"{start}{on}{plain}{off}";
    }

    /// <summary>Ищет без учёта регистра. Пробел в запросе находит и перенос строки, внутри разметки не ищем.</summary>
    public static IReadOnlyList<(int Index, int Length)> Find(string text, string query)
    {
        if (query.Length == 0)
        {
            return [];
        }

        var tags = SubtitleLine.Tags().Matches(text);
        var pattern = Regex.Escape(query).Replace(@"\ ", @"[ \n]", StringComparison.Ordinal);
        return
        [
            .. Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Where(m => !tags.Any(t => t.Index < m.Index + m.Length && m.Index < t.Index + t.Length))
                .Select(m => (m.Index, m.Length)),
        ];
    }

    /// <summary>Заменяет всё, что находит <see cref="Find"/>.</summary>
    public static string Replace(string text, string query, string replacement)
    {
        foreach (var (index, length) in Find(text, query).Reverse())
        {
            text = text[..index] + replacement + text[(index + length)..];
        }

        return text;
    }

    /// <summary>Знаков на экране: без разметки и переносов.</summary>
    public static int Length(string text) => SubtitleLine.Tags().Replace(text, "").Count(c => c != '\n');

    private static SubtitleContent WithTimes(this SubtitleContent content, int index, TimeSpan start, TimeSpan lineEnd) =>
        content.WithLine(index, content.Lines[index] with { Start = Round(start), End = Round(lineEnd) });

    private static bool IsDialogue(string text) =>
        SubtitleLine.Tags().Replace(text, "").Split('\n') is { Length: > 1 } lines
        && Array.TrueForAll(lines, l => l.TrimStart() is ['-' or '–' or '—', ..]);

    /// <summary>Блоки «{\an8}» в начале строки. Курсив к ним не относится.</summary>
    private static string LeadingBlocks(string text) => Blocks().Match(text).Value;

    // Теги с параметрами, например «font color=red», открываются снова целиком.
    private static Stack<string> OpenStack(string text)
    {
        var open = new Stack<string>();
        foreach (var tag in SubtitleLine.Tags().Matches(text).Select(t => t.Value).Where(t => t[0] == '<'))
        {
            if (tag[1] != '/')
            {
                open.Push(tag[1..^1]);
            }
            else if (open.Count > 0)
            {
                open.Pop();
            }
        }

        return open;
    }

    private static string[] OpenTags(string text) => [.. OpenStack(text).Reverse()];

    internal static TimeSpan Round(TimeSpan time) => TimeSpan.FromMilliseconds(Math.Round(time.TotalMilliseconds));

    internal static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    internal static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    internal static TimeSpan Clamp(TimeSpan value, TimeSpan from, TimeSpan to) => Max(from, Min(value, to));

    [GeneratedRegex(@"[ \t]*\n[ \t]*| {2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"</?i>|\{\\i[01]\}", RegexOptions.IgnoreCase)]
    private static partial Regex Italic();

    [GeneratedRegex(@"^(\{\\(?!i[01]\})[^{}]*\})*")]
    private static partial Regex Blocks();
}
