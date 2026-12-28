// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using UMC.App.Controls;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Перо субтитров: всё, что задаёт стиль ASS, видно в плеере, а не только в файле.</summary>
public sealed class CaptionTests
{
    private static readonly Rect Place = new(0, 0, 640, 360);
    private static readonly Size Canvas = new(AssWriter.Width, AssWriter.Height);

    [AvaloniaFact]
    public void Letter_spacing_and_width_change_the_text_width()
    {
        var basic = AssPresets.Cinema;
        var plain = Measure(basic);
        var spaced = Measure(basic with { Spacing = 6 });
        var wide = Measure(basic with { Width = 130 });
        var narrow = Measure(basic with { Width = 80 });

        // Разрядка раздвигает буквы: строка становится шире.
        Assert.True(spaced.Width > plain.Width + 5, $"разрядка: {spaced.Width} против {plain.Width}");
        // Ширина букв тянет строку вбок в обе стороны.
        Assert.True(wide.Width > plain.Width * 1.2, $"шире: {wide.Width} против {plain.Width}");
        Assert.True(narrow.Width < plain.Width * 0.9, $"уже: {narrow.Width} против {plain.Width}");
    }

    [AvaloniaFact]
    public void Blur_softens_the_outline_and_underline_adds_a_line()
    {
        var basic = AssPresets.Cinema with { OutlineWidth = 3, Blur = 0 };
        var sharp = Draw(basic);
        var soft = Draw(basic with { Blur = 2 });
        var underlined = Draw(basic with { Underline = true });

        // Размытие рисует дополнительные слои обводки, подчёркивание — линию под буквами.
        Assert.True(Parts(soft) > Parts(sharp), $"размытие: {Parts(soft)} против {Parts(sharp)}");
        Assert.True(Parts(underlined) > Parts(sharp), $"подчёркивание: {Parts(underlined)} против {Parts(sharp)}");
    }

    [AvaloniaFact]
    public void Margins_move_the_text_where_the_format_says()
    {
        var style = AssPresets.Cinema with { Alignment = 1, MarginLeft = 10, MarginVertical = 10 };
        var near = Measure(style);
        var far = Measure(style with { MarginLeft = 60 });

        // При прижатии к левому краю поле сдвигает текст вправо.
        Assert.True(far.Left > near.Left + 5, $"поле: {far.Left} против {near.Left}");

        // Отступ от края поднимает текст.
        var up = Measure(style with { MarginVertical = 60 });
        Assert.True(up.Bottom < near.Bottom - 5, $"от края: {up.Bottom} против {near.Bottom}");
    }

    /// <summary>Сколько всего нарисовано: у вложенных групп считаем и их содержимое.</summary>
    private static int Parts(Drawing drawing) => drawing switch
    {
        DrawingGroup group => 1 + group.Children.Sum(Parts),
        _ => 1,
    };

    private static DrawingGroup Draw(AssStyle style)
    {
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            CaptionPen.Draw(context, Place, "Туман не рассеется.", style, Canvas);
        }

        return group;
    }

    private static Rect Measure(AssStyle style)
    {
        var group = new DrawingGroup();
        using var context = group.Open();
        return CaptionPen.Draw(context, Place, "Туман не рассеется.", style, Canvas);
    }
}
