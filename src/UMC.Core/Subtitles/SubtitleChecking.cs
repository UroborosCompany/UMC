// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.RegularExpressions;
using static UMC.Core.Subtitles.SubtitleEditing;

namespace UMC.Core.Subtitles;

/// <summary>Правила, по которым ищутся ошибки.</summary>
public sealed record SubtitleRules(TimeSpan Shortest, double CharsPerSecond, int CharsPerLine);

public enum SubtitleFlawKind
{
    /// <summary>В строке нет текста.</summary>
    Empty,

    /// <summary>Двойной пробел, пробел у края или пустая строка внутри текста.</summary>
    ExtraSpaces,

    /// <summary>Пробел перед знаком препинания.</summary>
    SpaceBeforeSign,

    LongLine,

    /// <summary>Ещё видна, когда начинается следующая.</summary>
    Overlap,

    TooShort,

    /// <summary>Не успеть прочитать.</summary>
    TooFast,

    /// <summary>Строка записана раньше той, что идёт до неё по времени.</summary>
    WrongOrder,
}

/// <summary>Ошибка в одной строке.</summary>
/// <param name="Line">Номер строки с нуля.</param>
/// <param name="Value">Сколько сейчас: секунды или знаки в секунду; у остальных ошибок 0.</param>
/// <param name="NewDuration">Какой станет длительность; null, если ошибка не во времени показа.</param>
/// <param name="CanFix">Программа может исправить сама. Иначе только показываем: рядом нет места или текст не поделить.</param>
public sealed record SubtitleFlaw(int Line, SubtitleFlawKind Kind, double Value = 0, TimeSpan? NewDuration = null, bool CanFix = true);

/// <summary>Поиск и исправление типичных ошибок.</summary>
public static partial class SubtitleChecking
{
    // Меньшая разница получается от округления времени.
    private const double Tolerance = 0.0005;
    private const double SpeedTolerance = 0.05;

    /// <param name="end">Длина видео; null, если она неизвестна.</param>
    public static IReadOnlyList<SubtitleFlaw> FindFlaws(this SubtitleContent content, SubtitleRules rules, TimeSpan? end = null)
    {
        // Во французском перед «?» и «!» пробел нужен.
        var keepsSpaces = content.DetectLanguage() is "fra";
        var next = NextStarts(content);
        var flaws = new List<SubtitleFlaw>();
        var latest = TimeSpan.Zero;
        for (var i = 0; i < content.Lines.Count; i++)
        {
            var line = content.Lines[i];
            if (IsHidden(line))
            {
                continue;
            }

            if (line.Start < latest)
            {
                flaws.Add(new(i, SubtitleFlawKind.WrongOrder));
            }

            latest = Max(latest, line.Start);
            if (IsBlank(line))
            {
                flaws.Add(new(i, SubtitleFlawKind.Empty));
                continue;
            }

            if (Trim(line.Text) != line.Text)
            {
                flaws.Add(new(i, SubtitleFlawKind.ExtraSpaces));
            }

            if (!keepsSpaces && CloseSigns(line.Text) != line.Text)
            {
                flaws.Add(new(i, SubtitleFlawKind.SpaceBeforeSign));
            }

            if (Longest(line.Text) > rules.CharsPerLine)
            {
                flaws.Add(new(i, SubtitleFlawKind.LongLine, CanFix: Longest(Balance(line.Text)) < Longest(line.Text)));
            }

            if (FindTimeFlaw(i, line, next[i], rules, end) is { } flaw)
            {
                flaws.Add(flaw);
            }
        }

        return flaws;
    }

    /// <summary>Исправляет выбранные ошибки. Сначала правится текст: от него зависит, сколько строку показывать.</summary>
    /// <returns>Субтитры и новый номер строки <paramref name="index"/>.</returns>
    public static (SubtitleContent Content, int Index) Fix(
        this SubtitleContent content,
        IEnumerable<SubtitleFlaw> flaws,
        SubtitleRules rules,
        TimeSpan? end = null,
        int index = 0)
    {
        var byLine = flaws.Where(f => f.CanFix).ToLookup(f => f.Line, f => f.Kind);
        var next = NextStarts(content);
        var lines = content.Lines.Select((line, i) => FixLine(line, byLine[i].ToHashSet(), next[i], rules, end)).ToList();
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (byLine[i].Contains(SubtitleFlawKind.Empty))
            {
                lines.RemoveAt(i);
                index -= i < index ? 1 : 0;
            }
        }

        content = content with { Lines = lines };
        index = Math.Clamp(index, 0, Math.Max(0, lines.Count - 1));
        return byLine.Any(l => l.Contains(SubtitleFlawKind.WrongOrder)) ? content.Sort(index) : (content, index);
    }

    private static SubtitleLine FixLine(
        SubtitleLine line,
        HashSet<SubtitleFlawKind> kinds,
        TimeSpan? next,
        SubtitleRules rules,
        TimeSpan? end)
    {
        var text = line.Text;
        text = kinds.Contains(SubtitleFlawKind.SpaceBeforeSign) ? CloseSigns(text) : text;
        text = kinds.Contains(SubtitleFlawKind.ExtraSpaces) ? Trim(text) : text;
        text = kinds.Contains(SubtitleFlawKind.LongLine) ? Balance(text) : text;
        line = text == line.Text ? line : line with { Text = text };
        if (kinds.Contains(SubtitleFlawKind.Overlap))
        {
            return line with { End = next!.Value - Gap };
        }

        // После правки текста нужное время могло стать меньше.
        return kinds.Contains(SubtitleFlawKind.TooShort) || kinds.Contains(SubtitleFlawKind.TooFast)
            ? line with { End = Max(line.End, line.Start + Longer(line, next, rules, end)) }
            : line;
    }

    private static SubtitleFlaw? FindTimeFlaw(int index, SubtitleLine line, TimeSpan? next, SubtitleRules rules, TimeSpan? end)
    {
        if (line.End > next)
        {
            var left = next.Value - Gap - line.Start;
            return new(index, SubtitleFlawKind.Overlap, NewDuration: left, CanFix: left >= Shortest);
        }

        var seconds = line.Duration.TotalSeconds;
        var speed = Length(line.Text) / Math.Max(0.05, seconds);
        var isShort = seconds < rules.Shortest.TotalSeconds - Tolerance;
        if (!isShort && speed <= rules.CharsPerSecond + SpeedTolerance)
        {
            return null;
        }

        var longer = Longer(line, next, rules, end);
        return new(
            index,
            isShort ? SubtitleFlawKind.TooShort : SubtitleFlawKind.TooFast,
            isShort ? seconds : speed,
            longer,
            longer > line.Duration + TimeSpan.FromMilliseconds(1));
    }

    /// <summary>Сколько строку надо показывать, чтобы её успели прочитать, но не дольше, чем позволяет следующая.</summary>
    private static TimeSpan Longer(SubtitleLine line, TimeSpan? next, SubtitleRules rules, TimeSpan? end)
    {
        var needed = Max(rules.Shortest, TimeSpan.FromSeconds(Math.Ceiling(Length(line.Text) / rules.CharsPerSecond * 100) / 100));
        var limit = next is { } start ? start - Gap : end ?? TimeSpan.MaxValue;
        return Min(needed, limit - line.Start);
    }

    /// <summary>Когда по времени начинается следующая строка; null у последней.</summary>
    private static TimeSpan?[] NextStarts(SubtitleContent content)
    {
        var next = new TimeSpan?[content.Lines.Count];
        TimeSpan? after = null;
        foreach (var (line, i) in content.Lines.Select((line, i) => (line, i)).Where(x => !IsHidden(x.line) && !IsBlank(x.line)).OrderBy(x => x.line.Start).Reverse())
        {
            next[i] = after;
            after = line.Start;
        }

        return next;
    }

    /// <summary>Комментарии ASS не видны на экране, а в рисунках вместо текста координаты.</summary>
    private static bool IsHidden(SubtitleLine line) => line.Origin?.IsComment == true || SubtitleContent.Drawing().IsMatch(line.Text);

    private static bool IsBlank(SubtitleLine line) => string.IsNullOrWhiteSpace(line.PlainText);

    private static int Longest(string text) => SubtitleLine.Tags().Replace(text, "").Split('\n').Max(l => l.Length);

    private static string Trim(string text) => ManySpaces().Replace(EdgeSpaces().Replace(text, "\n"), " ").Trim(' ', '\t', '\n');

    private static string CloseSigns(string text) => SpaceAndSign().Replace(text, "");

    /// <summary>«Слышишь ?», но не « ...тогда», « .5» и « :)».</summary>
    [GeneratedRegex(@"(?<=[^\s\-–—]) +(?=[?!,.:;…]+(?:[\s""»”<{]|$))")]
    private static partial Regex SpaceAndSign();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex ManySpaces();

    [GeneratedRegex(@"[ \t]*\n\s*")]
    private static partial Regex EdgeSpaces();
}
