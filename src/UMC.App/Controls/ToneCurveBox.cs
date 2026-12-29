// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using UMC.App.ViewModels;

namespace UMC.App.Controls;

/// <summary>
/// Кривая яркости: слева тёмные места кадра, справа светлые. Две точки можно тянуть вверх и вниз,
/// концы и середина остаются на месте.
/// </summary>
public sealed class ToneCurveBox : Control
{
    public static readonly StyledProperty<ToneCurve?> CurveProperty =
        AvaloniaProperty.Register<ToneCurveBox, ToneCurve?>(nameof(Curve));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<ToneCurveBox, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<ToneCurveBox, IBrush?>(nameof(GridBrush));

    // Какая точка тянется: 0 – тёмные места, 1 – светлые.
    private int? _held;

    static ToneCurveBox() => AffectsRender<ToneCurveBox>(CurveProperty, StrokeProperty, GridBrushProperty);

    public ToneCurve? Curve
    {
        get => GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    /// <summary>Узлы перерисовываются и тогда, когда значения пришли от готового набора, а не от мыши.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != CurveProperty)
        {
            return;
        }

        if (change.OldValue is ToneCurve old)
        {
            old.PropertyChanged -= OnCurveChanged;
        }

        if (change.NewValue is ToneCurve now)
        {
            now.PropertyChanged += OnCurveChanged;
        }

        InvalidateVisual();
    }

    private void OnCurveChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (width < 8 || height < 8)
        {
            return;
        }

        var grid = GridBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        var line = new Pen(grid, 1);
        for (var i = 1; i < 4; i++)
        {
            var x = Math.Round(width * i / 4) + 0.5;
            var y = Math.Round(height * i / 4) + 0.5;
            context.DrawLine(line, new Point(x, 0), new Point(x, height));
            context.DrawLine(line, new Point(0, y), new Point(width, y));
        }

        // Прямая без правки – для сравнения.
        context.DrawLine(new Pen(grid, 1, new DashStyle([3, 3], 0)), new Point(0, height), new Point(width, 0));
        var (shadows, lights) = Curve is { } curve ? (curve.Shadows, curve.Lights) : (0, 0);
        var brush = Stroke ?? Brushes.White;
        var points = Enumerable.Range(0, 65)
            .Select(i => i / 64.0)
            .Select(t => new Point(t * width, height - (ToneCurve.At(t, shadows, lights) * height)))
            .ToList();
        context.DrawGeometry(null, new Pen(brush, 1.8, lineJoin: PenLineJoin.Round), new PolylineGeometry(points, isFilled: false));

        if (Curve is not null)
        {
            foreach (var (at, value) in new[] { (0.25, shadows), (0.75, lights) })
            {
                var y = height - (ToneCurve.At(at, shadows, lights) * height);
                context.DrawEllipse(Brushes.Black, null, new Point(at * width, y), 6, 6);
                context.DrawEllipse(Brushes.White, null, new Point(at * width, y), 4, 4);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Curve is not null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var x = e.GetPosition(this).X / Math.Max(1, Bounds.Width);
            _held = x < 0.5 ? 0 : 1;
            e.Pointer.Capture(this);
            Pull(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_held is not null && Equals(e.Pointer.Captured, this))
        {
            Pull(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _held = null;
        e.Pointer.Capture(null);
    }

    protected override void OnDoubleTapped(TappedEventArgs e)
    {
        base.OnDoubleTapped(e);
        Curve?.Reset();
        e.Handled = true;
    }

    private void Pull(Point point)
    {
        if (Curve is not { } curve)
        {
            return;
        }

        // Точки кривой стоят там, где кривая проходит через четверть и три четверти кадра.
        var at = _held == 1 ? 0.75 : 0.25;
        var value = Math.Clamp(((1 - (point.Y / Math.Max(1, Bounds.Height))) - at) * 500, -100, 100);
        if (_held == 1)
        {
            curve.Lights = (int)Math.Round(value);
        }
        else
        {
            curve.Shadows = (int)Math.Round(value);
        }
    }
}
