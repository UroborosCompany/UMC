// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

public sealed class SubtitleTimingTests : IDisposable
{
    private static readonly SubtitleRules Rules = new(S(1), 20, 42);

    private readonly string _folder = Directory.CreateTempSubdirectory("UMC время ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Shifting_moves_the_chosen_lines()
    {
        var content = Make((1, 2, "а"), (3, 4, "б"), (6, 8, "в"));
        Assert.Equal("1,5-2,5 3,5-4,5 6,5-8,5", Show(content.Shift(S(0.5))));
        Assert.Equal("1-2 5-6 8-10", Show(content.Shift(S(2), 1)));
        Assert.Equal("1-2 2-3 6-8", Show(content.Shift(S(-1), 1, 1)));

        // Раньше нуля строк не бывает, а длительность остаётся.
        Assert.Equal("0-1 0-1 1-3", Show(content.Shift(S(-5))));

        // Строка, обогнавшая соседей, встаёт на своё место.
        var (sorted, index) = content.Shift(S(6), 0, 1).Sort(0);
        Assert.Equal("3-4 6-8 7-8", Show(sorted));
        Assert.Equal((2, "а"), (index, sorted.Lines[index].Text));
    }

    [Theory]
    [InlineData(25, 23.976)]
    [InlineData(23.976, 25)]
    [InlineData(30, 29.97)]
    public void A_file_made_for_another_frame_rate_is_aligned(double from, double to)
    {
        // Реплики фильма на два часа и те же реплики в файле для другой частоты кадров.
        var film = Make([.. Enumerable.Range(1, 120).Select(i => (i * 60.0, i * 60 + 2.5, "Реплика"))]);
        var file = film with { Lines = [.. film.Lines.Select(l => l with { Start = l.Start * (to / from), End = l.End * (to / from) })] };
        Assert.True((file.Lines[^1].Start - film.Lines[^1].Start).Duration() > S(5));
        AssertClose(film, file.ChangeFrameRate(from, to));
        AssertClose(film, file.Stretch(film.Lines[0].Start, film.Lines[^1].Start));

        // Кроме частоты ошибается и начало: например, в файле нет заставки.
        AssertClose(film, file.Shift(S(-20)).Stretch(film.Lines[0].Start, film.Lines[^1].Start));
    }

    [Fact]
    public void Frame_based_files_keep_their_frames()
    {
        var path = Path.Combine(_folder, "кадры.sub");
        File.WriteAllText(path, "{250}{300}Раз\n{1000}{1050}Два\n");
        var content = SubtitleFiles.Read(path, null, 25).Content;
        var changed = content.ChangeFrameRate(25, 23.976);
        Assert.Equal(10.427, changed.Lines[0].Start.TotalSeconds, 0.001);
        Assert.Equal("{1}{1}23.976\n{250}{300}Раз\n{1000}{1050}Два\n", changed.ToText(""));
    }

    [Fact]
    public void There_is_nothing_to_stretch_in_one_line()
    {
        Assert.Null(Make((1, 2, "а")).Span());
        Assert.Null(Make((1, 2, "а"), (1, 3, "б")).Span());
        Assert.Equal((S(1), S(3)), Make((3, 4, "а"), (1, 9, "б")).Span());
    }

    [Fact]
    public void Splitting_and_joining_give_the_same_file()
    {
        var content = Make((1, 2, "а"), (3, 6, "б"), (5, 7, "в"), (8, 9, "г"));
        var (first, second) = content.SplitAt(S(5), fromZero: true);
        Assert.Equal("1-2 3-6", Show(first));
        Assert.Equal("0-2 3-4", Show(second));
        Assert.Equal("5-7 8-9", Show(content.SplitAt(S(5), fromZero: false).Second));
        Assert.Equal(content.Lines, first.Append(second, S(5)).Lines);

        // Второй файл в другом формате.
        var joined = first.Append(second.ConvertTo(SubtitleKind.Ass), S(5));
        Assert.Equal(SubtitleKind.SubRip, joined.Kind);
        Assert.Equal(content.Lines.Select(l => (l.Start, l.Text)), joined.Lines.Select(l => (l.Start, l.Text)));
    }

    [Fact]
    public void Joining_keeps_styles_of_both_files()
    {
        var first = ReadAss("первый", "Style: Default,Arial,20,&H00FFFFFF", "Default");
        var second = ReadAss("второй", "Style: Default,Times,40,&H00FFFFFF\nStyle: Песня,Georgia,30,&H0000FFFF", "Песня");
        var text = first.Append(second, S(10)).ToText("");
        Assert.Contains("Style: Default,Arial,20", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Times", text, StringComparison.Ordinal);
        Assert.Contains("Style: Песня,Georgia,30", text, StringComparison.Ordinal);
        Assert.Contains("0:00:11.00,0:00:12.00,Песня", text, StringComparison.Ordinal);

        // К пустому файлу приходит всё оформление.
        Assert.Contains("Times", new SubtitleContent(SubtitleKind.Ass, []).Append(second, S(0)).ToText(""), StringComparison.Ordinal);
    }

    [Fact]
    public void Common_errors_are_found_and_fixed()
    {
        var content = Make(
            (1, 1.4, "Слышишь ?"),
            (3, 6, "Двойной  пробел \n\nи пустая строка"),
            (5, 7, "Эта строка началась раньше, чем кончилась прошлая"),
            (8, 9, "   "),
            (10, 11, "Столько текста за одну секунду не прочитать"),
            (20, 21, "Хорошая строка"));
        var flaws = content.FindFlaws(Rules);
        Assert.Equal(
            [
                (0, SubtitleFlawKind.SpaceBeforeSign), (0, SubtitleFlawKind.TooShort), (1, SubtitleFlawKind.ExtraSpaces),
                (1, SubtitleFlawKind.Overlap), (2, SubtitleFlawKind.LongLine), (2, SubtitleFlawKind.TooFast), (3, SubtitleFlawKind.Empty),
                (4, SubtitleFlawKind.LongLine), (4, SubtitleFlawKind.TooFast),
            ],
            flaws.Select(f => (f.Line, f.Kind)));
        Assert.All(flaws, f => Assert.True(f.CanFix));

        var (result, index) = content.Fix(flaws, Rules, index: 4);
        Assert.Equal(3, index);
        Assert.Equal("1-2 3-4,96 5-7,4 10-12,1 20-21", Show(result));
        Assert.Equal("Слышишь?", result.Lines[0].Text);
        Assert.Equal("Двойной пробел\nи пустая строка", result.Lines[1].Text);
        Assert.Empty(result.FindFlaws(Rules));

        // Исправляется только выбранное.
        Assert.Equal("1-2 3-6 5-7 8-9 10-11 20-21", Show(content.Fix([flaws[1]], Rules).Content));
    }

    [Fact]
    public void Lines_grow_only_while_there_is_room()
    {
        // До следующей строки 0,3 с, у последней — до конца видео.
        var content = Make((1, 1.5, "Да"), (1.8, 3, "Нет"), (9, 9.2, "Всё"));
        var flaws = content.FindFlaws(Rules, S(9.7));
        Assert.Equal([(S(0.76), true), (S(0.7), true)], flaws.Select(f => (f.NewDuration!.Value, f.CanFix)));
        Assert.Equal("1-1,76 1,8-3 9-9,7", Show(content.Fix(flaws, Rules, S(9.7)).Content));

        // Места нет совсем: показываем ошибку, но исправить не обещаем.
        var tight = Make((1, 1.5, "Да"), (1.5, 3, "Нет"), (4, 5, "Раз"), (4, 6, "Два"));
        flaws = tight.FindFlaws(Rules);
        Assert.Equal([(0, SubtitleFlawKind.TooShort, false), (2, SubtitleFlawKind.Overlap, false)], flaws.Select(f => (f.Line, f.Kind, f.CanFix)));
        Assert.Equal(tight.Lines, tight.Fix(flaws, Rules).Content.Lines);
    }

    [Fact]
    public void Lines_out_of_order_are_sorted()
    {
        var content = Make((1, 2, "а"), (8, 9, "в"), (3, 4, "б"));
        var flaw = Assert.Single(content.FindFlaws(Rules));
        Assert.Equal((2, SubtitleFlawKind.WrongOrder), (flaw.Line, flaw.Kind));
        var (result, index) = content.Fix([flaw], Rules, index: 1);
        Assert.Equal(["а", "б", "в"], result.Lines.Select(l => l.Text));
        Assert.Equal(2, index);
    }

    [Theory]
    [InlineData("Я ...тогда ушёл")]
    [InlineData("Калибр .45")]
    [InlineData("Привет :)")]
    [InlineData("— ?!")]
    [InlineData("<i>Да</i> <b>нет</b>")]
    public void Correct_text_is_left_alone(string text) =>
        Assert.Empty(Make((1, 5, text)).FindFlaws(Rules));

    [Fact]
    public void French_spaces_are_kept()
    {
        var french = Make((1, 4, "Est-ce que vous êtes là ?"), (5, 9, "Oui, je suis dans la maison avec mes enfants !"));
        Assert.DoesNotContain(french.FindFlaws(Rules), f => f.Kind == SubtitleFlawKind.SpaceBeforeSign);
    }

    [Fact]
    public void Drawings_and_comments_are_not_checked()
    {
        const string Drawing = @"{\p1}m 0 0 l 1000 0 1000 1000 0 1000 0 0 l 1000 0 1000 1000";
        var path = Path.Combine(_folder, "рисунок.ass");
        File.WriteAllText(path, $"""
            [Script Info]
            ScriptType: v4.00+

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour
            Style: Default,Arial,20,&H00FFFFFF

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:01.00,0:00:01.10,Default,,0,0,0,,{Drawing}
            Comment: 0,0:00:01.00,0:00:01.10,Default,,0,0,0,,Заметка  переводчика ?
            Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,Реплика
            """);
        Assert.Empty(SubtitleFiles.Read(path).Content.FindFlaws(Rules));
    }

    private SubtitleContent ReadAss(string name, string styles, string style)
    {
        var path = Path.Combine(_folder, name + ".ass");
        File.WriteAllText(path, $"""
            [Script Info]
            ScriptType: v4.00+

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour
            {styles}

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:01.00,0:00:02.00,{style},,0,0,0,,Текст
            """);
        return SubtitleFiles.Read(path).Content;
    }

    private static void AssertClose(SubtitleContent expected, SubtitleContent actual) => Assert.All(
        expected.Lines.Zip(actual.Lines),
        pair => Assert.True(
            (pair.First.Start - pair.Second.Start).Duration() < S(0.01) && (pair.First.End - pair.Second.End).Duration() < S(0.01),
            $"{pair.First.Start} вместо {pair.Second.Start}"));

    private static SubtitleContent Make(params (double Start, double End, string Text)[] lines) =>
        new(SubtitleKind.SubRip, [.. lines.Select(l => new SubtitleLine(S(l.Start), S(l.End), l.Text))]);

    private static string Show(SubtitleContent content) =>
        string.Join(' ', content.Lines.Select(l => $"{l.Start.TotalSeconds:0.###}-{l.End.TotalSeconds:0.###}"));

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
}
