// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text.RegularExpressions;

namespace UMC.Core.Subtitles;

/// <summary>Место текста на картинке. Хранится в самом тексте блоками «{\an8}» и «{\pos(192,40)}».</summary>
/// <param name="Zone">
/// Одно из девяти мест, как на цифровых клавишах: 1 – слева внизу, 5 – в центре, 9 – справа вверху.
/// Если задана точка – какой стороной текст к ней прижат.
/// </param>
/// <param name="X">Точка на холсте <see cref="CanvasOf"/>; null – строка стоит на одном из девяти мест.</param>
public readonly partial record struct SubtitlePlace(int Zone, double? X = null, double? Y = null)
{
    /// <summary>Внизу по центру.</summary>
    public static readonly SubtitlePlace Usual = new(2);

    public bool IsPoint => X is not null && Y is not null;

    /// <summary>Столбец: 0 – слева, 1 – по центру, 2 – справа.</summary>
    public int Column => (Zone - 1) % 3;

    /// <summary>Строка: 0 – внизу, 1 – в середине, 2 – вверху.</summary>
    public int Row => (Zone - 1) / 3;

    /// <summary>Место задано в самом тексте, а не взято по умолчанию. У ASS обычное место задаёт стиль.</summary>
    public static bool IsSet(string text) => ZoneTag().IsMatch(text) || PointTag().IsMatch(text);

    public static SubtitlePlace Of(string text)
    {
        var zone = Usual.Zone;
        double? x = null, y = null;
        foreach (var block in SubtitleLine.Tags().Matches(text).Select(m => m.Value).Where(b => b[0] == '{'))
        {
            if (ZoneTag().Match(block) is { Success: true } wanted)
            {
                zone = wanted.Groups[1].Value[0] - '0';
            }

            if (PointTag().Match(block) is { Success: true } point)
            {
                (x, y) = (Parse(point.Groups[1].Value), Parse(point.Groups[2].Value));
            }
        }

        return new(zone, x, y);
    }

    /// <summary>Записывает место в начало текста, прежнее убирает.</summary>
    public string Put(string text, SubtitleKind kind)
    {
        var plain = SubtitleLine.Tags().Replace(text, tag =>
            tag.Value[0] == '{' && PlaceTags().Replace(tag.Value, "") is var rest && rest != tag.Value
                ? rest == "{}" ? "" : rest
                : tag.Value);
        // В ASS обычное место задаёт стиль, и там может быть не низ.
        var zone = this == Usual && !kind.HasAssTags ? "" : $@"{{\an{Zone}}}";
        return zone + (IsPoint ? string.Create(CultureInfo.InvariantCulture, $@"{{\pos({X:0.#},{Y:0.#})}}") : "") + plain;
    }

    /// <summary>В каких единицах заданы точки: размер картинки для ASS или обычный размер FFmpeg.</summary>
    public static (double Width, double Height) CanvasOf(SubtitleContent content)
    {
        var width = Size(WidthLine());
        var height = Size(HeightLine());
        return (width, height) switch
        {
            (null, null) => (384, 288),
            (null, { } h) => (Math.Round(h * 4 / 3), h),
            ({ } w, null) => (w, Math.Round(w * 3 / 4)),
            ({ } w, { } h) => (w, h),
        };

        double? Size(Regex line) =>
            line.Match(content.Kind.HasAssTags ? content.Header ?? "" : "") is { Success: true } found && Parse(found.Groups[1].Value) is > 0 and var size
                ? size
                : null;
    }

    private static double Parse(string number) => double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\\an([1-9])")]
    private static partial Regex ZoneTag();

    [GeneratedRegex(@"\\pos\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)")]
    private static partial Regex PointTag();

    [GeneratedRegex(@"\\an?\d+|\\(?:pos|move)\([^)]*\)")]
    private static partial Regex PlaceTags();

    [GeneratedRegex(@"^\s*PlayResX\s*:\s*(\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex WidthLine();

    [GeneratedRegex(@"^\s*PlayResY\s*:\s*(\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex HeightLine();
}
