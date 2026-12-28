// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using UMC.App.Controls;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Стиль субтитров: наборы, поля, предпросмотр и готовый файл.</summary>
public sealed class AssWindowTests(SampleMedia samples) : WindowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task Style_is_chosen_in_the_editor_and_kept()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var editor = main.Subtitles;
        main.Section = Section.Subtitles;
        await main.DropAsync([samples.Series]);
        await editor.OpenAsync(SaveSubtitles("Титры.srt"));
        await WaitAsync(() => editor.Player.Frame is not null);
        editor.Select(2);
        Settle();

        // Сначала обычный вид: белые буквы снизу.
        Assert.Null(editor.Style);
        Assert.Equal("Обычный стиль", editor.StyleName);
        Assert.Equal(AssStyle.Basic.Size, editor.StyleSize.Value);
        Shoot(window, "Sub-style-before");

        // Пять готовых наборов и обычный вид.
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "StyleButton");
        button.Flyout!.ShowAt(button);
        Settle();
        Shoot(window, "Sub-style");
        editor.UseStyleCommand.Execute(AssPresets.Social);
        Settle();
        Assert.Equal("Для соцсетей", editor.StyleName);
        Assert.Equal(8, editor.Style!.Alignment);
        Assert.True(editor.StylePlaces.Single(p => p.IsCurrent).Name.Length > 0);
        Assert.Equal("Для соцсетей", main.App.Settings.SubtitleStyle);
        Shoot(window, "Sub-style-social");
        button.Flyout.Hide();

        // Поля двигают тот же стиль, и это видно в плеере.
        editor.StyleSize.Value = 40;
        editor.IsStyleBold = false;
        editor.StyleOutline.Value = 5;
        editor.TextColours[5].Choose.Execute(null);
        Settle();
        Assert.Equal(40, editor.Style!.Size);
        Assert.False(editor.Style.Bold);
        Assert.Equal(5, editor.Style.OutlineWidth);
        Assert.Equal(new AssColor(226, 86, 74), editor.Style.Primary);
        Assert.True(editor.TextColours[5].IsCurrent);
        Assert.Same(editor.Style, editor.Player.CaptionStyle);
        Shoot(window, "Sub-style-red");

        // Плеер рисует текст тем же стилем, что уйдёт в файл.
        var screen = window.GetVisualDescendants().OfType<VideoScreen>().First(s => s.IsEffectivelyVisible);
        Assert.Same(editor.Style, screen.CaptionStyle);

        // Подчёркивание, разрядка, ширина букв и размытие обводки видны в плеере, а не только в файле.
        editor.IsStyleUnderline = true;
        editor.StyleSpacing.Value = 6;
        editor.StyleWidth.Value = 120;
        editor.StyleBlur.Value = 3;
        Settle();
        Assert.True(editor.Style!.Underline);
        Assert.Equal(6, editor.Style.Spacing);
        Assert.Equal(120, editor.Style.Width);
        Assert.Equal(3, editor.Style.Blur);
        Shoot(window, "Sub-style-spacing");

        // Поля слева-справа и от края — два разных ползунка с разными подписями.
        Assert.NotEqual(editor.StyleMarginSide.Label, editor.StyleMarginEdge.Label);
        editor.StyleMarginSide.Value = 48;
        editor.StyleMarginEdge.Value = 60;
        Assert.Equal((48, 48, 60), (editor.Style!.MarginLeft, editor.Style.MarginRight, editor.Style.MarginVertical));
        Assert.Equal(1.0, editor.Style.MarginLeft / 48);
        Shoot(window, "Sub-style-margins");

        // Всё это уходит и в готовый файл ASS.
        // Поля идут по порядку формата: ширина букв, растяжение по высоте, разрядка.
        var fields = editor.Style.ToLine().Split(',');
        Assert.Equal(("120", "100", "6"), (fields[11], fields[12], fields[13]));
        // Подчёркивание — поле 9, как в формате ASS.
        Assert.Equal("-1", fields[9]);

        // Размытия в разделе стилей нет: оно уходит тегом в каждую строку.
        var written = AssWriter.Build([new SubtitleLine(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Туман")],
            [editor.Style], editor.Style);
        Assert.Contains("{\\blur3}Туман", written);

        // Караоке: подсветка слов и свой набор.
        editor.IsKaraoke = true;
        Assert.Equal(AssPresets.Karaoke.Name, editor.StyleName);
        Assert.True(editor.IsKaraoke);
        editor.IsKaraoke = false;
        Assert.False(editor.IsKaraoke);

        // Стиль запоминается на следующий запуск.
        Assert.Equal(AssPresets.News.Name, main.App.Settings.SubtitleStyle);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Styles_go_between_files()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var editor = main.Subtitles;
        main.Section = Section.Subtitles;
        await main.DropAsync([samples.Series]);
        await editor.OpenAsync(SaveSubtitles("Титры.srt"));
        await WaitAsync(() => editor.Player.Frame is not null);

        // Пять готовых наборов, у каждого своя миниатюра на кадре открытого видео.
        Assert.Equal(AssPresets.All.Count, editor.Styles.Count);
        await WaitAsync(() => editor.Styles.All(s => s.Frame is not null));

        // Чужой файл: забираем из него стиль, тайминги остаются свои.
        var mine = AssPresets.Interview with { Name = "Чужой стиль", Font = "Georgia", Size = 26 };
        var path = Path.Combine(Folder, "Чужой.ass");
        await File.WriteAllTextAsync(path, AssWriter.StyleFile([mine]), Token);
        Assert.Equal(1, await editor.TakeStylesAsync(path));
        Assert.Equal(6, editor.Styles.Count);
        Assert.Equal("Чужой стиль", editor.StyleName);
        Assert.True(editor.Styles.Single(s => s.Name == "Чужой стиль").IsCurrent);
        Assert.True(editor.Styles.Single(s => s.Name == "Чужой стиль").IsMine);
        editor.Select(1);
        Assert.Equal("Значит, <i>пойдём</i> по реке.", editor.LineText);
        Settle();
        Shoot(window, "Sub-style-tiles");

        // И обратно в файл — уже свой стиль, чтобы взять его на другом проекте.
        var saved = Path.Combine(Folder, "Мой стиль.ass");
        await editor.SaveStylesAsync(saved);
        var styles = AssStyle.Read(await File.ReadAllTextAsync(saved, Token));
        Assert.Equal("Чужой стиль", Assert.Single(styles).Name);
        Assert.Equal(26, styles[0].Size);

        // Второй раз тот же файл ничего не добавляет.
        Assert.Equal(0, await editor.TakeStylesAsync(path));
        Assert.Equal(6, editor.Styles.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Burned_file_has_the_same_style_as_the_editor()
    {
        var tools = samples.RequireTools();
        var content = new SubtitleContent(SubtitleKind.SubRip, [
            new SubtitleLine(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), "Туман сегодня не рассеется."),
        ]);

        // Чёрный ролик: тогда любая светлая точка — буква, и видно, где она стоит.
        var blank = Path.Combine(Folder, "чёрный.mp4");
        await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            ["-v", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=320x180:r=25:d=4",
             "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "file:" + blank],
            _ => { },
            Token);
        var source = await new MediaReader(tools).ReadAsync(blank, Token);

        // Обычный стиль — белые буквы снизу, «Для соцсетей» — жёлтые сверху.
        var usual = await Grab(tools, await Burn(AssStyle.Basic, "обычный.mp4"));
        var social = await Grab(tools, await Burn(AssPresets.Social, "соцсети.mp4"));
        using (usual)
        using (social)
        {
            Assert.True(White(usual, 0.6, 1) > 50, "обычный стиль: белых букв снизу не видно");
            Assert.True(White(usual, 0, 0.4) == 0, "обычный стиль: буквы не должны быть сверху");
            Assert.True(Yellow(social, 0, 0.45) > 50, "стиль «Для соцсетей»: жёлтых букв сверху не видно");
            Assert.True(White(social, 0.6, 1) == 0, "стиль «Для соцсетей»: буквы не должны быть снизу");
        }

        async Task<string> Burn(AssStyle style, string name)
        {
            var output = Path.Combine(Folder, name);
            var plan = SubtitleEmbedding.Burned(
                source,
                content,
                "Стиль.ass",
                fontSize: null,
                new ConversionPlanner(EncoderSupport.CpuOnly),
                device: null,
                style);
            await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
            return output;
        }
    }

    [Fact]
    public void Styled_subtitles_go_into_the_file_with_the_chosen_style()
    {
        var content = new SubtitleContent(SubtitleKind.Ass, [
            new SubtitleLine(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Туман"),
        ]);

        var added = SubtitleEmbedding.Styled(content, "Стиль.ass", AssPresets.Cinema, karaoke: true);

        Assert.True(added.HasStyles);
        Assert.Equal("Стиль.ass", added.Name);
        Assert.Contains("Style: Кино,PT Sans,26,", added.Text);
        Assert.Contains("Dialogue: 0,0:00:01.00,0:00:02.00,Кино,,0,0,0,,{\\k100}Туман", added.Text);
    }

    private static async Task<SkiaSharp.SKBitmap> Grab(FfmpegTools tools, string path)
    {
        var media = await new MediaReader(tools).ReadAsync(path, Token);
        return SkiaSharp.SKBitmap.Decode(await new FrameGrabber(tools).GrabAsync(media, TimeSpan.FromSeconds(2), 320, Token));
    }

    /// <summary>Сколько в полосе кадра белых точек.</summary>
    private static int White(SkiaSharp.SKBitmap frame, double from, double to) =>
        Count(frame, from, to, pixel => pixel.Red > 200 && pixel.Green > 200 && pixel.Blue > 200);

    /// <summary>Сколько в полосе кадра жёлтых точек — таких, как цвет «Для соцсетей».</summary>
    private static int Yellow(SkiaSharp.SKBitmap frame, double from, double to) =>
        Count(frame, from, to, pixel => pixel.Red > 200 && pixel.Green > 170 && pixel.Blue < 160);

    private static int Count(SkiaSharp.SKBitmap frame, double from, double to, Func<SkiaSharp.SKColor, bool> wanted)
    {
        var count = 0;
        for (var y = (int)(frame.Height * from); y < (int)(frame.Height * to); y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (wanted(frame.GetPixel(x, y)))
                {
                    count++;
                }
            }
        }

        return count;
    }
}
