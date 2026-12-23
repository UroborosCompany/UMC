// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

public class SubtitleEditingTests
{
    [Fact]
    public void Moving_a_line_stops_at_its_neighbours()
    {
        var content = Make((1, 2), (3, 4), (6, 8));
        Assert.Equal("1-2 2,04-3,04 6-8", Show(content.Drag(1, S(0))));
        Assert.Equal("1-2 4,96-5,96 6-8", Show(content.Drag(1, S(9))));
        Assert.Equal("1-2 5,5-5,96 6-8", Show(content.MoveTo(1, S(5.5))));
        Assert.Equal("1-2 5,86-5,96 6-8", Show(content.MoveTo(1, S(9))));
        Assert.Equal("1-2 2,04-4 6-8", Show(content.WithStart(1, S(0))));
        Assert.Equal("1-2 3,9-4 6-8", Show(content.WithStart(1, S(7))));
        Assert.Equal("1-2 3-5,96 6-8", Show(content.WithEnd(1, S(7))));
        Assert.Equal("1-2 3-3,1 6-8", Show(content.WithEnd(1, S(1))));
        Assert.Equal("1-2 3-4 6-10", Show(content.WithEnd(2, S(20), S(10))));
        Assert.Equal("1-2 3-4 8-10", Show(content.Drag(2, S(20), S(10))));
        Assert.Equal("1-2 3-4 6-20", Show(content.WithEnd(2, S(20))));
    }

    [Fact]
    public void Overlapping_lines_can_still_be_edited()
    {
        var content = Make((1, 5), (3, 4), (3.5, 8));
        Assert.Equal("1-5 2-3 3,5-8", Show(content.Drag(1, S(2))));
        Assert.Equal("1-5 3-3,3 3,5-8", Show(content.WithEnd(1, S(3.3))));
        // Строка заканчивается позже видео: длину видео не навязываем.
        Assert.Equal("1-5 3-4 3,5-8", Show(content.WithEnd(2, S(9), S(6))));
    }

    [Fact]
    public void Shifting_takes_all_the_following_lines()
    {
        var content = Make((1, 2), (3, 4), (6, 8));
        Assert.Equal("1-2 3,5-4,5 6,5-8,5", Show(content.ShiftFrom(1, S(3.5))));
        Assert.Equal("0-1 2-3 5-7", Show(content.ShiftFrom(0, S(0))));
    }

    [Fact]
    public void A_new_line_takes_the_free_place()
    {
        var content = Make((1, 2), (3, 4));
        Assert.Equal((0, "0-0,96 1-2 3-4"), Insert(content, 0, 2));
        Assert.Equal((1, "1-2 2,04-2,96 3-4"), Insert(content, 1.5, 3.5));
        Assert.Equal((2, "1-2 3-4 10-12"), Insert(content, 10, 12));
        Assert.Equal((2, "1-2 3-4 10-11"), Insert(content, 10, 12, 11));
        Assert.Equal((0, "5-7"), Insert(Make(), 5, 7));
        Assert.Null(content.Insert(S(2.9), S(4)));
        Assert.Null(content.Insert(S(3), S(5), S(4.1)));

        static (int, string) Insert(SubtitleContent content, double from, double to, double? end = null)
        {
            var (result, index) = content.Insert(S(from), S(to), end is { } e ? S(e) : null)!.Value;
            Assert.Equal("", result.Lines[index].Text);
            return (index, Show(result));
        }
    }

    [Fact]
    public void Splitting_and_merging()
    {
        var content = Make((1, 3)).WithText(0, "Раз два три\r\nчетыре пять");
        var parts = content.Split(0)!;
        Assert.Equal("1-1,98 2,02-3", Show(parts));
        Assert.Equal(["Раз два три", "четыре пять"], parts.Lines.Select(l => l.Text));
        Assert.Equal(content.Lines, parts.Merge(0).Lines);

        content = content.WithText(0, "{\\an8}<i>Раз\nдва</i>");
        parts = content.Split(0)!;
        Assert.Equal(["{\\an8}<i>Раз</i>", "{\\an8}<i>два</i>"], parts.Lines.Select(l => l.Text));
        Assert.Equal("{\\an8}<i>Раз</i>\n<i>два</i>", parts.Merge(0).Lines[0].Text);

        Assert.Null(content.WithText(0, "Да").Split(0));
        Assert.Equal("Привет", Make((1, 2), (3, 4)).WithText(1, "Привет").Merge(0).Lines[0].Text);
    }

    [Theory]
    [InlineData("Коротко\nсовсем", "Коротко совсем")]
    [InlineData("Мы вышли из дома рано утром, пока все ещё спали.", "Мы вышли из дома рано утром,\nпока все ещё спали.")]
    [InlineData("<i>Мы вышли из дома рано утром пока все спали</i>", "<i>Мы вышли из дома рано\nутром пока все спали</i>")]
    [InlineData("- Ты где пропадал всё это время?\n- Дома.", "- Ты где пропадал всё это время?\n- Дома.")]
    [InlineData("Однооооооооооооочееееееееееееньдлинноеслово", "Однооооооооооооочееееееееееееньдлинноеслово")]
    public void Balances_the_breaks(string text, string expected) => Assert.Equal(expected, SubtitleEditing.Balance(text));

    [Fact]
    public void Italic_goes_on_and_off()
    {
        Assert.Equal("{\\an8}<i>Раз\nдва</i>", SubtitleEditing.ToggleItalic("{\\an8}Раз\nдва", SubtitleKind.SubRip));
        Assert.Equal("{\\an8}Раз\nдва", SubtitleEditing.ToggleItalic("{\\an8}<i>Раз\nдва</i>", SubtitleKind.SubRip));
        Assert.Equal("<i>Раз два</i>", SubtitleEditing.ToggleItalic("<i>Раз</i> два", SubtitleKind.SubRip));
        Assert.Equal("{\\i1}Раз{\\i0}", SubtitleEditing.ToggleItalic("Раз", SubtitleKind.Ass));
        Assert.Equal("Раз", SubtitleEditing.ToggleItalic("{\\i1}Раз{\\i0}", SubtitleKind.Ass));
    }

    [Fact]
    public void Finds_across_breaks_but_not_in_tags()
    {
        Assert.Equal([(0, 3), (8, 3)], SubtitleEditing.Find("Кот,\n и кот", "кОт"));
        Assert.Equal([(0, 7)], SubtitleEditing.Find("раз\nдва", "раз два"));
        Assert.Empty(SubtitleEditing.Find("<i>Раз</i>", "i"));
        Assert.Equal([(1, 1)], SubtitleEditing.Find("a.b", "."));
        Assert.Empty(SubtitleEditing.Find("a", ""));
        Assert.Equal("<i>Пёс</i> и пёс", SubtitleEditing.Replace("<i>Кот</i> и кот", "кот", "пёс").Replace("<i>п", "<i>П", StringComparison.Ordinal));
        Assert.Equal("$1$1", SubtitleEditing.Replace("аа", "а", "$1"));
        Assert.Equal(6, SubtitleEditing.Length("<i>Раз</i>\nдва"));
    }

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SubtitleContent Make(params (double Start, double End)[] times) =>
        new(SubtitleKind.SubRip, [.. times.Select(t => new SubtitleLine(S(t.Start), S(t.End), ""))]);

    private static string Show(SubtitleContent content) =>
        string.Join(' ', content.Lines.Select(l => $"{l.Start.TotalSeconds:0.##}-{l.End.TotalSeconds:0.##}"));
}
