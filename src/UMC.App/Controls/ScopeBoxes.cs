// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using UMC.Core.Media;

namespace UMC.App.Controls;

/// <summary>
/// Яркость по кадру: слева и справа кадра, снизу тёмное, сверху светлое. Точки рисуются
/// по одной яркости или по красному, зелёному и синему сразу.
/// </summary>
public sealed class WaveformBox : Control
{
    public static readonly StyledProperty<ColorScope?> ScopeProperty =
        AvaloniaProperty.Register<WaveformBox, ColorScope?>(nameof(Scope));

    /// <summary>Показывать красный, зелёный и синий, а не только яркость.</summary>
    public static readonly StyledProperty<bool> IsByColourProperty =
        AvaloniaProperty.Register<WaveformBox, bool>(nameof(IsByColour));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<WaveformBox, IBrush?>(nameof(GridBrush));

    // Цвет точки берётся из самого кадра: где в кадре красное — след красный, где всё сразу — белый.
    private static readonly Dictionary<int, IBrush> Tints = [];

    private static readonly IBrush Red = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0x6B, 0x5E));
    private static readonly IBrush Green = new SolidColorBrush(Color.FromArgb(0xCC, 0x6F, 0xE3, 0xA1));
    private static readonly IBrush Blue = new SolidColorBrush(Color.FromArgb(0xCC, 0x7F, 0xC4, 0xFF));

    static WaveformBox() => AffectsRender<WaveformBox>(ScopeProperty, IsByColourProperty, GridBrushProperty);

    public ColorScope? Scope
    {
        get => GetValue(ScopeProperty);
        set => SetValue(ScopeProperty, value);
    }

    public bool IsByColour
    {
        get => GetValue(IsByColourProperty);
        set => SetValue(IsByColourProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (width < 8 || height < 8)
        {
            return;
        }

        var grid = new Pen(GridBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 1);
        foreach (var part in new[] { 0.25, 0.5, 0.75 })
        {
            var y = Math.Round(height * part) + 0.5;
            context.DrawLine(grid, new Point(0, y), new Point(width, y));
        }

        if (Scope is not { } scope)
        {
            return;
        }

        if (IsByColour)
        {
            Draw(context, scope.WaveRed, Red, width, height);
            Draw(context, scope.WaveGreen, Green, width, height);
            Draw(context, scope.WaveBlue, Blue, width, height);
        }
        else
        {
            DrawTinted(context, scope, width, height);
        }
    }

    /// <summary>
    /// «Вместе»: каждая точка красится в цвет того, что в кадре на этом месте. Красная полоса
    /// даёт красный след, белая — белый, поэтому волна выглядит как само видео в плеере.
    /// </summary>
    private static void DrawTinted(DrawingContext context, ColorScope scope, double width, double height)
    {
        var (stepX, stepY) = ((width / ColorScope.Columns) + 0.6, (height / ColorScope.Rows) + 0.6);
        for (var column = 0; column < ColorScope.Columns; column++)
        {
            for (var row = 0; row < ColorScope.Rows; row++)
            {
                var index = (row * ColorScope.Columns) + column;
                var (red, green, blue) = (scope.WaveRed[index], scope.WaveGreen[index], scope.WaveBlue[index]);
                var most = Math.Max(red, Math.Max(green, blue));
                if (most == 0)
                {
                    continue;
                }

                using (context.PushOpacity(Math.Min(1, 0.12 + (most / 12.0))))
                {
                    context.FillRectangle(
                        Tint((byte)(255 * red / most), (byte)(255 * green / most), (byte)(255 * blue / most)),
                        new Rect(column * width / ColorScope.Columns, height - ((row + 1) * height / ColorScope.Rows), stepX, stepY));
                }
            }
        }
    }

    private static IBrush Tint(byte red, byte green, byte blue)
    {
        var key = (red << 16) | (green << 8) | blue;
        if (!Tints.TryGetValue(key, out var brush))
        {
            // Оттенки собираются один раз: на кадр их сотни, а не тысячи.
            Tints[key] = brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        }

        return brush;
    }

    /// <summary>Точки рисуются мелкими прямоугольниками: их число и даёт яркость следа.</summary>
    private static void Draw(DrawingContext context, byte[] wave, IBrush brush, double width, double height)
    {
        var (stepX, stepY) = ((width / ColorScope.Columns) + 0.6, (height / ColorScope.Rows) + 0.6);
        for (var column = 0; column < ColorScope.Columns; column++)
        {
            for (var row = 0; row < ColorScope.Rows; row++)
            {
                var weight = wave[(row * ColorScope.Columns) + column];
                if (weight == 0)
                {
                    continue;
                }

                using (context.PushOpacity(Math.Min(1, 0.12 + (weight / 12.0))))
                {
                    // Строка 0 – чёрное: оно внизу.
                    context.FillRectangle(brush, new Rect(column * width / ColorScope.Columns, height - ((row + 1) * height / ColorScope.Rows), stepX, stepY));
                }
            }
        }
    }
}

/// <summary>Гистограмма: сколько в кадре каждой яркости или каждого цвета.</summary>
public sealed class HistogramBox : Control
{
    public static readonly StyledProperty<ColorScope?> ScopeProperty =
        AvaloniaProperty.Register<HistogramBox, ColorScope?>(nameof(Scope));

    /// <summary>По яркости или по красному, зелёному и синему.</summary>
    public static readonly StyledProperty<bool> IsByColourProperty =
        AvaloniaProperty.Register<HistogramBox, bool>(nameof(IsByColour));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<HistogramBox, IBrush?>(nameof(GridBrush));

    private static readonly IBrush Luma = new SolidColorBrush(Color.FromArgb(0xDD, 0xBF, 0xD4, 0xC7));
    private static readonly IBrush Red = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0x6B, 0x5E));
    private static readonly IBrush Green = new SolidColorBrush(Color.FromArgb(0xAA, 0x6F, 0xE3, 0xA1));
    private static readonly IBrush Blue = new SolidColorBrush(Color.FromArgb(0xAA, 0x7F, 0xC4, 0xFF));

    static HistogramBox() => AffectsRender<HistogramBox>(ScopeProperty, IsByColourProperty, GridBrushProperty);

    public ColorScope? Scope
    {
        get => GetValue(ScopeProperty);
        set => SetValue(ScopeProperty, value);
    }

    public bool IsByColour
    {
        get => GetValue(IsByColourProperty);
        set => SetValue(IsByColourProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (width < 8 || height < 8 || Scope is not { } scope)
        {
            return;
        }

        var grid = new Pen(GridBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 1);
        foreach (var part in new[] { 0.25, 0.5, 0.75 })
        {
            var x = Math.Round(width * part) + 0.5;
            context.DrawLine(grid, new Point(x, 0), new Point(x, height));
        }

        if (IsByColour)
        {
            foreach (var (bins, brush) in new[] { (scope.Red, Red), (scope.Green, Green), (scope.Blue, Blue) })
            {
                Bars(context, bins, brush, width, height, scope.Most);
            }
        }
        else
        {
            Bars(context, scope.Luma, Luma, width, height, scope.Most);
        }
    }

    private static void Bars(DrawingContext context, int[] bins, IBrush brush, double width, double height, int most)
    {
        using (context.PushOpacity(0.85))
        {
            for (var i = 0; i < bins.Length; i++)
            {
                var part = Math.Min(1, bins[i] / (double)most);
                if (part <= 0)
                {
                    continue;
                }

                // Высота считается по корню: иначе один высокий столбик прячет все остальные.
                var high = Math.Sqrt(part) * (height - 2);
                context.FillRectangle(brush, new Rect(i * width / bins.Length, height - high, Math.Max(1, width / bins.Length), high));
            }
        }
    }
}

/// <summary>Оттенки и насыщенность: где на цветовом круге стоят цвета кадра.</summary>
public sealed class VectorscopeBox : Control
{
    public static readonly StyledProperty<ColorScope?> ScopeProperty =
        AvaloniaProperty.Register<VectorscopeBox, ColorScope?>(nameof(Scope));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<VectorscopeBox, IBrush?>(nameof(GridBrush));

    private static readonly IBrush Dot = new SolidColorBrush(Color.FromRgb(0xBF, 0xD8, 0xCB));

    static VectorscopeBox() => AffectsRender<VectorscopeBox>(ScopeProperty, GridBrushProperty);

    public ColorScope? Scope
    {
        get => GetValue(ScopeProperty);
        set => SetValue(ScopeProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 8 || Scope is not { } scope)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size / 2) - 2;
        var grid = new Pen(GridBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 1);
        context.DrawEllipse(null, grid, center, radius, radius);
        context.DrawLine(grid, new Point(center.X - radius, center.Y), new Point(center.X + radius, center.Y));
        context.DrawLine(grid, new Point(center.X, center.Y - radius), new Point(center.X, center.Y + radius));

        var cell = size / ColorScope.Grid;
        for (var v = 0; v < ColorScope.Grid; v++)
        {
            for (var u = 0; u < ColorScope.Grid; u++)
            {
                var weight = scope.Chroma[(v * ColorScope.Grid) + u];
                if (weight == 0)
                {
                    continue;
                }

                // Середина сетки – серое, края – насыщенные цвета: оси как у цветового кружка.
                var x = center.X + ((u - (ColorScope.Grid / 2)) * cell);
                var y = center.Y - ((v - (ColorScope.Grid / 2)) * cell);
                using (context.PushOpacity(Math.Min(1, 0.15 + (weight / 8.0))))
                {
                    context.FillRectangle(Dot, new Rect(x, y, Math.Max(1.5, cell), Math.Max(1.5, cell)));
                }
            }
        }
    }
}

/// <summary>
/// Роза яркости: сколько пикселей каждой яркости, разложенное по кругу. Кольцом та же
/// роза рисуется одной замкнутой кривой — виден общий тон кадра без мелких подробностей.
/// </summary>
public sealed class RoseBox : Control
{
    public static readonly StyledProperty<ColorScope?> ScopeProperty =
        AvaloniaProperty.Register<RoseBox, ColorScope?>(nameof(Scope));

    /// <summary>Рисовать не лепестками, а одной замкнутой кривой.</summary>
    public static readonly StyledProperty<bool> IsRingProperty =
        AvaloniaProperty.Register<RoseBox, bool>(nameof(IsRing));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<RoseBox, IBrush?>(nameof(GridBrush));

    private static readonly IBrush Petal = new SolidColorBrush(Color.FromArgb(0xCC, 0x45, 0xB8, 0x83));
    private static readonly IBrush PetalLow = new SolidColorBrush(Color.FromArgb(0x55, 0x45, 0xB8, 0x83));

    static RoseBox() => AffectsRender<RoseBox>(ScopeProperty, IsRingProperty, GridBrushProperty);

    public ColorScope? Scope
    {
        get => GetValue(ScopeProperty);
        set => SetValue(ScopeProperty, value);
    }

    public bool IsRing
    {
        get => GetValue(IsRingProperty);
        set => SetValue(IsRingProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (width < 16 || height < 16)
        {
            return;
        }

        var center = new Point(width / 2, height / 2);
        var radius = (Math.Min(width, height) / 2) - 6;
        var grid = new Pen(GridBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 1);
        context.DrawEllipse(null, grid, center, radius, radius);
        context.DrawEllipse(null, grid, center, radius / 2, radius / 2);

        if (Scope is not { } scope)
        {
            return;
        }

        var bins = scope.Luma;
        var most = Math.Max(1, scope.Most);
        var values = new double[bins.Length];
        for (var i = 0; i < bins.Length; i++)
        {
            // Корень, как и у столбиков: иначе один яркий всплеск прячет остальные.
            values[i] = Math.Sqrt(Math.Clamp(bins[i] / (double)most, 0, 1));
        }

        if (IsRing)
        {
            var smooth = new double[bins.Length];
            for (var i = 0; i < values.Length; i++)
            {
                // Соседние значения сглаживаются: кривая без зубцов.
                smooth[i] = (values[(i + values.Length - 1) % values.Length] + values[i]
                    + values[(i + 1) % values.Length]) / 3;
            }

            Ring(context, smooth, center, radius);
            return;
        }

        using (context.PushOpacity(0.9))
        {
            const int Petals = 96;
            for (var petal = 0; petal < Petals; petal++)
            {
                var from = petal * values.Length / Petals;
                var to = (petal + 1) * values.Length / Petals;
                var value = 0.0;
                for (var i = from; i < to; i++)
                {
                    value = Math.Max(value, values[i]);
                }

                if (value <= 0.01)
                {
                    continue;
                }

                var angle = (petal + 0.5) / Petals * Math.PI * 2 - (Math.PI / 2);
                var end = new Point(center.X + (Math.Cos(angle) * radius * value), center.Y + (Math.Sin(angle) * radius * value));
                context.DrawLine(new Pen(petal % 2 == 0 ? Petal : PetalLow, Math.Max(1, radius / 48)), center, end);
            }
        }
    }

    private static void Ring(DrawingContext context, double[] values, Point center, double radius)
    {
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open())
        {
            for (var i = 0; i < values.Length; i++)
            {
                var angle = (i / (double)values.Length * Math.PI * 2) - (Math.PI / 2);
                var point = new Point(center.X + (Math.Cos(angle) * radius * values[i]), center.Y + (Math.Sin(angle) * radius * values[i]));
                if (i == 0)
                {
                    draw.BeginFigure(point, isFilled: true);
                }
                else
                {
                    draw.LineTo(point);
                }
            }

            draw.EndFigure(isClosed: true);
        }

        using (context.PushOpacity(0.85))
        {
            context.DrawGeometry(PetalLow, new Pen(Petal, 1.5), geometry);
        }
    }
}

/// <summary>
/// Уровень звука куска: у стерео две дорожки — L сверху, R снизу, у моно одна посередине.
/// Считается по готовой волне, поэтому ничего заново не читается.
/// </summary>
public sealed class SoundLevelBox : Control
{
    public static readonly StyledProperty<Waveform?> SoundProperty =
        AvaloniaProperty.Register<SoundLevelBox, Waveform?>(nameof(Sound));

    /// <summary>Начало и конец куска в файле, в секундах.</summary>
    public static readonly StyledProperty<double> FromProperty =
        AvaloniaProperty.Register<SoundLevelBox, double>(nameof(From));

    public static readonly StyledProperty<double> ToProperty =
        AvaloniaProperty.Register<SoundLevelBox, double>(nameof(To));

    /// <summary>Где сейчас плеер, в секундах монтажа.</summary>
    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<SoundLevelBox, double>(nameof(Position));

    /// <summary>С какого места монтажа начинается кусок.</summary>
    public static readonly StyledProperty<double> OffsetProperty =
        AvaloniaProperty.Register<SoundLevelBox, double>(nameof(Offset));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<SoundLevelBox, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> RightBrushProperty =
        AvaloniaProperty.Register<SoundLevelBox, IBrush?>(nameof(RightBrush));

    private static readonly IBrush LeftColour = new SolidColorBrush(Color.FromRgb(0x45, 0xB8, 0x83));
    private static readonly IBrush RightColour = new SolidColorBrush(Color.FromRgb(0x8F, 0xA8, 0xB4));

    static SoundLevelBox() => AffectsRender<SoundLevelBox>(
        SoundProperty, FromProperty, ToProperty, PositionProperty, OffsetProperty, LineBrushProperty, RightBrushProperty);

    public Waveform? Sound
    {
        get => GetValue(SoundProperty);
        set => SetValue(SoundProperty, value);
    }

    public double From
    {
        get => GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public double To
    {
        get => GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public double Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? RightBrush
    {
        get => GetValue(RightBrushProperty);
        set => SetValue(RightBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        var sound = Sound;
        if (sound is null || width < 8 || height < 8 || To <= From)
        {
            return;
        }

        var left = LineBrush ?? LeftColour;
        var right = RightBrush ?? RightColour;
        var stereo = sound.IsStereo;
        var laneHeight = stereo ? height / 2 : height;
        var columns = Math.Max(8, (int)(width / 2));

        Level(context, sound, 1, 0, columns, width, laneHeight, left);
        if (stereo)
        {
            context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), 1), new Point(0, laneHeight), new Point(width, laneHeight));
            Level(context, sound, 2, laneHeight, columns, width, laneHeight, right);
        }

        // Где сейчас плеер.
        var span = To - From;
        var at = Math.Clamp(Position - Offset, 0, span);
        var x = at / span * width;
        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0xCC, 0xED, 0xF1, 0xEF)), 1), new Point(x, 0), new Point(x, height));
    }

    private void Level(DrawingContext context, Waveform sound, int channel, double top, int columns, double width, double height, IBrush brush)
    {
        var step = (To - From) / columns;
        var middle = top + (height / 2);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var draw = line.Open())
        using (var fill = area.Open())
        {
            for (var i = 0; i <= columns; i++)
            {
                var peak = sound.Between(From + (i * step), From + ((i + 1) * step), channel);
                var size = Math.Max(peak.High, peak.Low);
                var x = i * width / columns;
                var y = middle - (size * height * 0.45);
                if (i == 0)
                {
                    draw.BeginFigure(new Point(x, y), isFilled: false);
                    fill.BeginFigure(new Point(x, top + height), isFilled: true);
                }
                else
                {
                    draw.LineTo(new Point(x, y));
                }

                fill.LineTo(new Point(x, y));
            }

            fill.LineTo(new Point(width, top + height));
            fill.EndFigure(isClosed: true);
        }

        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x33, 0x45, 0xB8, 0x83)), null, area);
        context.DrawGeometry(null, new Pen(brush, 1.4), line);
    }
}
