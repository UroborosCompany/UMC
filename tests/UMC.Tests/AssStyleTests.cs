// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Стили ASS: цвет, строка стиля, файл целиком, караоке.</summary>
public class AssStyleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("&H0000FFFF", 255, 255, 0)]
    [InlineData("&H00FF0000", 0, 0, 255)]
    [InlineData("&H00000000", 0, 0, 0)]
    [InlineData("#45b883", 69, 184, 131)]
    [InlineData("#fff", 255, 255, 255)]
    public void Colors_are_read_backwards(string text, byte r, byte g, byte b) =>
        Assert.Equal(new AssColor(r, g, b), AssColor.Parse(text));

    [Fact]
    public void Not_a_color_is_null()
    {
        Assert.Null(AssColor.Parse(null));
        Assert.Null(AssColor.Parse("белый"));
        Assert.Null(AssColor.Parse("#12"));
    }

    [Fact]
    public void Style_line_goes_back_into_the_file()
    {
        var style = AssPresets.Interview;
        var line = style.ToLine();

        Assert.StartsWith("Style: Интервью,Georgia,21,", line);
        var back = Assert.IsType<AssStyle>(AssStyle.Parse(line));
        Assert.Equal(style.Name, back.Name);
        Assert.Equal(style.Font, back.Font);
        Assert.Equal(style.Size, back.Size);
        Assert.Equal(style.Primary, back.Primary);
        Assert.Equal(style.OutlineWidth, back.OutlineWidth);
        Assert.Equal(style.ShadowOffset, back.ShadowOffset);
        Assert.Equal(style.Boxed, back.Boxed);
        Assert.Equal(style.Alignment, back.Alignment);
        Assert.Equal(style.MarginVertical, back.MarginVertical);
    }

    [Fact]
    public void Only_style_lines_are_styles()
    {
        Assert.Null(AssStyle.Parse("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Привет"));
        Assert.Null(AssStyle.Parse("Style: Default,Arial"));
    }

    [Fact]
    public void Opacity_lives_in_the_first_byte_of_the_color()
    {
        var style = AssPresets.News with { Opacity = 0.5 };
        var back = Assert.IsType<AssStyle>(AssStyle.Parse(style.ToLine()));
        Assert.Equal(0.5, back.Opacity, 2);
        Assert.Equal("&H80000000", AssColor.Black.ToAss(0.5));
    }

    [Fact]
    public void File_has_a_header_styles_and_events()
    {
        var lines = new SubtitleLine[]
        {
            new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3.5), "Туман не рассеется."),
            new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6), "Пойдём по реке,\nпока светло."),
        };
        // В файле переводы строк зависят от системы: в Windows это \r\n, поэтому сравниваем с \n.
        var text = AssWriter.Build(lines, AssPresets.All, AssPresets.Cinema, title: "Кино").ReplaceLineEndings("\n");

        Assert.Contains("[Script Info]", text);
        Assert.Contains("Title: Кино", text);
        Assert.Contains("PlayResX: 384\nPlayResY: 288", text);
        Assert.Contains("[V4+ Styles]", text);
        Assert.Contains("[Events]", text);
        Assert.Contains("Style: Караоке,", text);
        Assert.Contains("Dialogue: 0,0:00:01.00,0:00:03.50,Кино,,0,0,0,,Туман не рассеется.", text);
        // Перенос строки в ASS — «\N», иначе он потеряется.
        Assert.Contains(@"Пойдём по реке,\Nпока светло.", text);
    }

    [Fact]
    public void Clock_counts_hours_and_hundredths()
    {
        Assert.Equal("0:00:01.50", AssWriter.Clock(TimeSpan.FromSeconds(1.5)));
        Assert.Equal("1:02:03.04", AssWriter.Clock(new TimeSpan(0, 1, 2, 3, 40)));
        Assert.Equal("0:00:00.00", AssWriter.Clock(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Karaoke_splits_a_line_by_words()
    {
        var sung = AssWriter.Sing("по реке идём", TimeSpan.FromSeconds(2));

        Assert.Equal(@"{\k66}по {\k66}реке {\k68}идём", sung);
        // Вся строка всё равно пропевается за свои две секунды.
        Assert.Equal(200, 66 + 66 + 68);
    }

    [Fact]
    public void Karaoke_keeps_the_tags_that_are_already_there()
    {
        var lines = new SubtitleLine[] { new(TimeSpan.Zero, TimeSpan.FromSeconds(1), @"{\k20}да{\k30}нет") };
        var text = AssWriter.Build(lines, [AssPresets.Karaoke], AssPresets.Karaoke, karaoke: true);
        Assert.Contains(@"{\k20}да{\k30}нет", text);
    }

    [Fact]
    public void Blur_is_written_into_the_line()
    {
        var style = AssPresets.Cinema with { Blur = 3 };
        var lines = new SubtitleLine[] { new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Туман") };
        Assert.Contains(@"{\blur3}Туман", AssWriter.Build(lines, [style], style));
    }

    [Theory]
    [InlineData(AssWrap.Smart, 0)]
    [InlineData(AssWrap.Words, 1)]
    [InlineData(AssWrap.None, 2)]
    public void Wrap_is_written_into_the_header(AssWrap wrap, int number)
    {
        var style = AssPresets.News with { Wrap = wrap };
        var text = AssWriter.Build([new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Да")], [style], style);
        Assert.Contains($"WrapStyle: {number}", text);
    }

    [Fact]
    public async Task Written_file_opens_back_with_the_same_lines()
    {
        var style = AssPresets.Social;
        var lines = new SubtitleLine[]
        {
            new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Туман сегодня не рассеется."),
            new(TimeSpan.FromSeconds(3.5), TimeSpan.FromSeconds(5), @"<i>Пойдём</i> по реке."),
        };
        var folder = Directory.CreateTempSubdirectory("UMC стили ").FullName;
        var path = Path.Combine(folder, "Стиль.ass");
        try
        {
            await File.WriteAllTextAsync(path, AssWriter.Build(lines, AssPresets.All, style), Token);
            var file = SubtitleFiles.Read(path);

            Assert.Equal(SubtitleKind.Ass, file.Content.Kind);
            Assert.Equal(2, file.Content.Lines.Count);
            Assert.Equal("Туман сегодня не рассеется.", file.Content.Lines[0].Text);
            Assert.Equal(TimeSpan.FromSeconds(3.5), file.Content.Lines[1].Start);
            Assert.Contains("Пойдём по реке.", file.Content.Lines[1].PlainText);
            // Стиль из файла читается тем же разборщиком.
            Assert.Contains(AssStyle.Read(file.Content.Header ?? ""), s => s.Name == "Для соцсетей" && s.Alignment == 8);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Style_file_carries_the_styles_and_nothing_else()
    {
        var mine = AssPresets.Interview with { Name = "Мой стиль", Font = "Georgia" };
        var text = AssWriter.StyleFile([mine, AssPresets.Karaoke], title: "Стили");

        Assert.Contains("Title: Стили", text);
        Assert.Contains("Style: Мой стиль,Georgia,", text);
        Assert.DoesNotContain("Dialogue:", text);
        var back = AssStyle.Read(text);
        Assert.Equal(["Мой стиль", "Караоке"], back.Select(s => s.Name));
        Assert.Equal(mine.Primary, back[0].Primary);
        Assert.Equal(AssPresets.Karaoke.Secondary, back[1].Secondary);
    }

    [Fact]
    public void Presets_are_parsed_from_their_own_lines()
    {
        Assert.Equal(5, AssPresets.All.Count);
        foreach (var preset in AssPresets.All)
        {
            var back = Assert.IsType<AssStyle>(AssStyle.Parse(preset.ToLine()));
            Assert.Equal(preset with { }, back);
        }

        Assert.Equal(8, AssPresets.Social.Alignment);
        Assert.Equal(2, AssPresets.Cinema.Alignment);
        Assert.True(AssPresets.News.Bold);
        Assert.True(AssPresets.Interview.Boxed);
        Assert.NotEqual(AssPresets.Karaoke.Primary, AssPresets.Karaoke.Secondary);
    }
}
