// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace UMC.App.Controls;

/// <summary>График с закрашенной площадью. Новые значения приходят справа.</summary>
public sealed class AreaChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<AreaChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<AreaChart, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<AreaChart, IBrush?>(nameof(GridBrush));

    /// <summary>Значение у верхнего края; 0 — подобрать по самому большому.</summary>
    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<AreaChart, double>(nameof(Maximum));

    /// <summary>Сколько значений помещается по ширине.</summary>
    public static readonly StyledProperty<int> CapacityProperty =
        AvaloniaProperty.Register<AreaChart, int>(nameof(Capacity), 48);

    static AreaChart() =>
        AffectsRender<AreaChart>(ValuesProperty, StrokeProperty, GridBrushProperty, MaximumProperty, CapacityProperty);

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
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

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public int Capacity
    {
        get => GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (GridBrush is not null)
        {
            var line = new Pen(GridBrush);
            foreach (var y in new[] { Math.Round(height * 0.33) + 0.5, Math.Round(height * 0.66) + 0.5 })
            {
                context.DrawLine(line, new Point(0, y), new Point(width, y));
            }
        }

        if (Values is not { Count: > 1 } values || Stroke is null)
        {
            return;
        }

        var maximum = Maximum > 0 ? Maximum : Math.Max(values.Max() * 1.25, 1e-6);
        var step = width / (Capacity - 1);
        var points = values
            .Select((v, i) => new Point(
                width - ((values.Count - 1 - i) * step),
                height - 1 - (Math.Clamp(v / maximum, 0, 1) * (height - 3))))
            .ToList();

        using var _ = context.PushClip(new Rect(Bounds.Size));
        List<Point> area = [new(points[0].X, height), .. points, new(width, height)];
        using (context.PushOpacity(0.18))
        {
            context.DrawGeometry(Stroke, null, new PolylineGeometry(area, isFilled: true));
        }

        context.DrawGeometry(null, new Pen(Stroke, 1.5, lineJoin: PenLineJoin.Round), new PolylineGeometry(points, isFilled: false));
    }
}
