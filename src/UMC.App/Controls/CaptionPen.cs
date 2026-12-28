// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using UMC.Core.Subtitles;

namespace UMC.App.Controls;

/// <summary>Как рисуется текст субтитров. Одно место на весь интерфейс: плеер и миниатюры стилей.</summary>
public static class CaptionPen
{
    /// <summary>Рисует строку субтитров по стилю — так же, как её нарисует готовый файл.</summary>
    /// <param name="place">Где на экране кадр видео.</param>
    /// <param name="canvas">В каких единицах внутри строки заданы точки (обычно 384×288).</param>
    /// <param name="minSize">Ниже этого размера буквы не опускаются: на миниатюре иначе не разобрать.</param>
    /// <returns>Рамка нарисованного текста; пустая, если рисовать было нечего.</returns>
    public static Rect Draw(DrawingContext context, Rect place, string caption, AssStyle style, Size canvas, double minSize = 6)
    {
        // Обычное место задаёт стиль, а «{\an…}» в самом тексте его перебивает.
        var wanted = SubtitlePlace.IsSet(caption) ? SubtitlePlace.Of(caption) : new SubtitlePlace(style.Alignment);
        var parts = Rich.Parts(caption).ToList();
        if (parts.Count == 0 || place.Width <= 0 || place.Height <= 0)
        {
            return default;
        }

        // Размеры стиля считаны при высоте кадра 288 — как у любого файла ASS.
        var unit = place.Height / AssWriter.Height;
        var size = Math.Max(minSize, style.Size * unit);
        var foreground = new SolidColorBrush(Color.FromRgb(style.Primary.R, style.Primary.G, style.Primary.B), style.Opacity);
        var outline = new SolidColorBrush(Color.FromRgb(style.Outline.R, style.Outline.G, style.Outline.B));
        var shadow = new SolidColorBrush(Color.FromRgb(style.Shadow.R, style.Shadow.G, style.Shadow.B), 0.6);
        var text = new FormattedText(
            string.Concat(parts.Select(p => p.Text)),
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(
                new FontFamily(style.Font),
                style.Italic ? FontStyle.Italic : FontStyle.Normal,
                style.Bold ? FontWeight.Bold : FontWeight.Normal),
            size,
            foreground)
        {
            TextAlignment = wanted.Column switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right },
            MaxTextWidth = Math.Max(1, place.Width - (style.MarginLeft + style.MarginRight) * place.Width / AssWriter.Width),
            LineHeight = size * 1.24,
        };
        var start = 0;
        foreach (var part in parts)
        {
            if (part.IsItalic)
            {
                text.SetFontStyle(FontStyle.Italic, start, part.Text.Length);
            }

            start += part.Text.Length;
        }

        // Поля стиля считаны при ширине 384 и высоте 288.
        var sideLeft = style.MarginLeft * place.Width / AssWriter.Width;
        var sideRight = style.MarginRight * place.Width / AssWriter.Width;
        var edge = style.MarginVertical * place.Height / AssWriter.Height;
        if (style.Boxed)
        {
            // Рамка тоже съедает по краю столько же, сколько обводка.
            edge = Math.Max(edge, style.ShadowOffset * unit);
        }

        // Точка, к которой текст прижат своей стороной или углом.
        var anchor = wanted.IsPoint
            ? new Point(
                place.Left + (wanted.X!.Value / canvas.Width * place.Width),
                place.Top + (wanted.Y!.Value / canvas.Height * place.Height))
            : new Point(
                place.Left + (wanted.Column switch { 0 => sideLeft, 1 => place.Width / 2, _ => place.Width - sideRight }),
                place.Top + (wanted.Row switch { 0 => place.Height - edge, 1 => place.Height / 2, _ => edge }));
        var corner = new Point(anchor.X - (text.MaxTextWidth * wanted.Column / 2), anchor.Y - (text.Height * (2 - wanted.Row) / 2));
        if (text.BuildGeometry(corner) is not { } letters)
        {
            return default;
        }

        var line = style.OutlineWidth * unit;
        var box = letters.Bounds.Inflate(Math.Max(line, style.ShadowOffset * unit) + size * 0.2);
        if (style.Boxed)
        {
            // У стиля в рамке тень — это и есть рамка вокруг букв.
            context.FillRectangle(shadow, box);
        }
        else if (style.ShadowOffset > 0)
        {
            using (context.PushTransform(Matrix.CreateTranslation(style.ShadowOffset * unit, style.ShadowOffset * unit)))
            {
                context.DrawGeometry(shadow, null, letters);
            }
        }

        if (line > 0)
        {
            context.DrawGeometry(null, new Pen(outline, line, lineJoin: PenLineJoin.Round), letters);
        }

        context.DrawGeometry(foreground, null, letters);
        return box;
    }
}
