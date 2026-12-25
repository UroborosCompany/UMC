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

    private static readonly IBrush Luma = new SolidColorBrush(Color.FromRgb(0x8F, 0xE3, 0xB0));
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
            Draw(context, scope.WaveLuma, Luma, width, height);
        }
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
