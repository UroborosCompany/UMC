// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using UMC.Core.Subtitles;

namespace UMC.App.Controls;

/// <summary>Как рисуется текст субтитров. Одно место на весь интерфейс: плеер и миниатюры стилей.</summary>
/// <remarks>
/// Формат ASS задаёт у стиля не только цвет и обводку, но и разрядку между буквами, ширину букв,
/// подчёркивание и размытие обводки. Поэтому строка раскладывается по буквам: без этого четыре
/// ползунка в редакторе ничего бы не меняли.
/// </remarks>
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
        var letters = Letters(caption);
        if (letters.Count == 0 || place.Width <= 0 || place.Height <= 0)
        {
            return default;
        }

        // Размеры стиля считаны при высоте кадра 288 — как у любого файла ASS.
        var unit = place.Height / AssWriter.Height;
        var size = Math.Max(minSize, style.Size * unit);
        var lineHeight = size * 1.24;
        var spacing = style.Spacing * unit;
        var scale = Math.Clamp(style.Width, 10, 400) / 100;
        var room = Math.Max(1, place.Width - (style.MarginLeft + style.MarginRight) * place.Width / AssWriter.Width);
        var block = Block.Of(letters, style, size, spacing, room);
        if (block.Rows.Count == 0)
        {
            return default;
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

        // Ширина букв — это растяжение вбок: и буквы, и обводка, и тень тянутся вместе.
        var width = block.Width * scale;
        var height = block.Rows.Count * lineHeight;
        var corner = new Point(anchor.X - (width * wanted.Column / 2), anchor.Y - (height * (2 - wanted.Row) / 2));

        var foreground = new SolidColorBrush(Color.FromRgb(style.Primary.R, style.Primary.G, style.Primary.B), style.Opacity);
        var outline = new SolidColorBrush(Color.FromRgb(style.Outline.R, style.Outline.G, style.Outline.B));
        var shadow = new SolidColorBrush(Color.FromRgb(style.Shadow.R, style.Shadow.G, style.Shadow.B), 0.6);
        var line = style.OutlineWidth * unit;
        var blur = style.Blur * unit;
        var box = new Rect(corner, new Size(width, height)).Inflate(Math.Max(line, style.ShadowOffset * unit) + size * 0.2);

        using (context.PushTransform(Matrix.CreateTranslation(corner.X, corner.Y) * Matrix.CreateScale(scale, 1)))
        {
            if (style.Boxed)
            {
                // У стиля в рамке тень — это и есть рамка вокруг букв.
                var pad = Math.Max(line, style.ShadowOffset * unit) + size * 0.2;
                context.FillRectangle(shadow, new Rect(-pad, -pad, width + (2 * pad), height + (2 * pad)));
            }
            else if (style.ShadowOffset > 0)
            {
                using (context.PushTransform(Matrix.CreateTranslation(style.ShadowOffset * unit / scale, style.ShadowOffset * unit)))
                {
                    context.DrawGeometry(shadow, null, block.Letters);
                }
            }

            if (line > 0)
            {
                // Размытие обводки — это несколько слоёв: шире и прозрачнее к краю, как у libass.
                if (blur > size * 0.02)
                {
                    for (var layer = 3; layer >= 1; layer--)
                    {
                        var spread = blur * layer / 3;
                        var brush = new SolidColorBrush(
                            Color.FromRgb(style.Outline.R, style.Outline.G, style.Outline.B),
                            0.35 / layer);
                        context.DrawGeometry(null, new Pen(brush, (line + spread) * 2, lineJoin: PenLineJoin.Round), block.Letters);
                    }
                }

                context.DrawGeometry(null, new Pen(outline, line, lineJoin: PenLineJoin.Round), block.Letters);
            }

            context.DrawGeometry(foreground, null, block.Letters);
            if (style.Underline)
            {
                var thickness = Math.Max(1, size * 0.07);
                foreach (var row in block.Rows)
                {
                    // Линия идёт под буквами строки и на полтакта ниже самой нижней из них.
                    var under = new Rect(0, row.Top + block.Baseline + size * 0.13, Math.Max(1, row.Width), thickness);
                    context.FillRectangle(foreground, under);
                }
            }
        }

        return box;
    }

    /// <summary>Строка текста без разметки: буквы с пометкой «курсив» и переносы.</summary>
    private static List<Piece> Letters(string caption)
    {
        var letters = new List<Piece>(caption.Length);
        foreach (var (_, text, isItalic) in Rich.Parts(caption))
        {
            foreach (var symbol in text)
            {
                letters.Add(new Piece(symbol, isItalic));
            }
        }

        return letters;
    }

    /// <summary>Буква и то, как она нарисована.</summary>
    private readonly record struct Piece(char Symbol, bool IsItalic);

    /// <summary>Строка после раскладки: буквы с их местом и ширина строки.</summary>
    private sealed record Row(IReadOnlyList<(Piece Piece, double X)> Cells, double Top, double Width);

    /// <summary>Готовая раскладка: буквы одной геометрией и где стоят строки.</summary>
    private sealed record Block(IReadOnlyList<Row> Rows, Geometry Letters, double Width, double Baseline)
    {
        private static readonly Dictionary<Key, Block> Cache = [];
        private static readonly Lock Gate = new();
        private const int CacheLimit = 24;

        /// <summary>Раскладка кэшируется: в плеере она нужна каждый кадр, а меняется редко.</summary>
        public static Block Of(List<Piece> letters, AssStyle style, double size, double spacing, double room)
        {
            var key = new Key(
                string.Concat(letters.Select(l => l.Symbol)),
                string.Concat(letters.Select(l => l.IsItalic ? '1' : '0')),
                style,
                Math.Round(size, 1),
                Math.Round(spacing, 2),
                Math.Round(room, 1));
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var ready))
                {
                    return ready;
                }
            }

            var built = Build(letters, style, size, spacing, room);
            lock (Gate)
            {
                if (Cache.Count >= CacheLimit)
                {
                    Cache.Clear();
                }

                Cache[key] = built;
            }

            return built;
        }

        private static Block Build(List<Piece> letters, AssStyle style, double size, double spacing, double room)
        {
            var rows = new List<Row>();
            var group = new GeometryGroup();
            var top = 0.0;
            var widest = 0.0;
            foreach (var line in Lines(letters))
            {
                foreach (var (cells, width) in Wrap(line, style, size, spacing, room))
                {
                    var placed = new List<(Piece, double)>(cells.Count);
                    var x = 0.0;
                    foreach (var piece in cells)
                    {
                        placed.Add((piece, x));
                        if (!char.IsWhiteSpace(piece.Symbol))
                        {
                            group.Children.Add(Letter(piece, x, top, style, size));
                        }

                        x += Advance(piece, style, size) + spacing;
                    }

                    rows.Add(new Row(placed, top, width));
                    widest = Math.Max(widest, width);
                    top += size * 1.24;
                }
            }

            // Базовая линия одна на все строки: по ней и рисуется подчёркивание.
            var baseline = BaselineOf(style, size);
            return new Block(rows, group, widest, baseline);
        }

        /// <summary>Делит текст на строки по переносам, которые уже стоят в субтитрах.</summary>
        private static List<List<Piece>> Lines(List<Piece> letters)
        {
            var lines = new List<List<Piece>>();
            var line = new List<Piece>();
            foreach (var piece in letters)
            {
                if (piece.Symbol == '\n')
                {
                    lines.Add(line);
                    line = [];
                    continue;
                }

                line.Add(piece);
            }

            lines.Add(line);
            return lines;
        }

        /// <summary>Разбивает длинную строку по словам, как это делает готовый файл.</summary>
        private static List<(List<Piece> Cells, double Width)> Wrap(
            List<Piece> line, AssStyle style, double size, double spacing, double room)
        {
            var result = new List<(List<Piece>, double)>();
            var whole = Measure(line, style, size, spacing);
            if (style.Wrap == AssWrap.None || whole <= room)
            {
                result.Add((line, whole));
                return result;
            }

            var words = new List<List<Piece>>();
            var word = new List<Piece>();
            foreach (var piece in line)
            {
                word.Add(piece);
                if (piece.Symbol == ' ')
                {
                    words.Add(word);
                    word = [];
                }
            }

            if (word.Count > 0)
            {
                words.Add(word);
            }

            var cells = new List<Piece>();
            foreach (var part in words)
            {
                var candidate = new List<Piece>(cells);
                candidate.AddRange(part);
                if (cells.Count > 0 && Measure(candidate, style, size, spacing) > room)
                {
                    result.Add(Row(TrimEnd(cells), style, size, spacing));
                    cells = [];
                }

                cells.AddRange(part);
            }

            if (cells.Count > 0)
            {
                result.Add(Row(TrimEnd(cells), style, size, spacing));
            }

            return result;

            static (List<Piece>, double) Row(List<Piece> cells, AssStyle style, double size, double spacing) =>
                (cells, Measure(cells, style, size, spacing));
        }

        private static List<Piece> TrimEnd(List<Piece> cells)
        {
            var end = cells.Count;
            while (end > 0 && cells[end - 1].Symbol == ' ')
            {
                end--;
            }

            return cells.GetRange(0, end);
        }

        /// <summary>Ширина строки с разрядкой между буквами.</summary>
        private static double Measure(List<Piece> cells, AssStyle style, double size, double spacing)
        {
            if (cells.Count == 0)
            {
                return 0;
            }

            var width = 0.0;
            foreach (var piece in cells)
            {
                width += Advance(piece, style, size) + spacing;
            }

            // После последней буквы разрядка не нужна.
            return Math.Max(0, width - spacing);
        }

        /// <summary>Сколько места занимает буква в экранных точках.</summary>
        private static double Advance(Piece piece, AssStyle style, double size)
        {
            var text = new FormattedText(
                piece.Symbol.ToString(),
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                Typeface(style, piece.IsItalic),
                size,
                Brushes.White);
            return text.WidthIncludingTrailingWhitespace;
        }

        /// <summary>Расстояние от верха строки до базовой линии: по ней ставится подчёркивание.</summary>
        private static double BaselineOf(AssStyle style, double size) =>
            new FormattedText("Ag", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface(style, false), size, Brushes.White).Baseline;

        /// <summary>Геометрия одной буквы, поставленной в нужное место.</summary>
        private static Geometry Letter(Piece piece, double x, double top, AssStyle style, double size)
        {
            var text = new FormattedText(
                piece.Symbol.ToString(),
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                Typeface(style, piece.IsItalic),
                size,
                Brushes.White)
            {
                LineHeight = size * 1.24,
            };
            return text.BuildGeometry(new Point(x, top)) ?? new RectangleGeometry(new Rect(x, top, 0, 0));
        }

        private static Typeface Typeface(AssStyle style, bool isItalic) => new(
            new FontFamily(style.Font),
            style.Italic || isItalic ? FontStyle.Italic : FontStyle.Normal,
            style.Bold ? FontWeight.Bold : FontWeight.Normal);
    }

    /// <summary>Что именно нарисовано: по этому ключу раскладка и берётся из кэша.</summary>
    private readonly record struct Key(
        string Text,
        string Italic,
        AssStyle Style,
        double Size,
        double Spacing,
        double Room);
}
