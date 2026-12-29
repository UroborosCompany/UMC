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
/// Кружок цвета: по кругу идут все цвета, к середине они бледнеют. Точка показывает,
/// куда сдвинут цвет: вправо – краснее, влево – синее, вверх – зеленее, вниз – пурпурнее.
/// </summary>
public sealed class ColorWheelBox : Control
{
    public static readonly StyledProperty<WheelKnob?> WheelProperty =
        AvaloniaProperty.Register<ColorWheelBox, WheelKnob?>(nameof(Wheel));

    private static readonly IBrush Hue = new ConicGradientBrush
    {
        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xFF, 0x40, 0x40), 0),
            new GradientStop(Color.FromRgb(0xFF, 0xE0, 0x40), 0.167),
            new GradientStop(Color.FromRgb(0x50, 0xE0, 0x50), 0.333),
            new GradientStop(Color.FromRgb(0x40, 0xE0, 0xE0), 0.5),
            new GradientStop(Color.FromRgb(0x40, 0x60, 0xE0), 0.667),
            new GradientStop(Color.FromRgb(0xE0, 0x40, 0xE0), 0.833),
            new GradientStop(Color.FromRgb(0xFF, 0x40, 0x40), 1),
        },
    };

    private static readonly IBrush Fade = new RadialGradientBrush
    {
        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0xE8, 0x20, 0x20, 0x24), 0),
            new GradientStop(Color.FromArgb(0x60, 0x20, 0x20, 0x24), 0.55),
            new GradientStop(Color.FromArgb(0x00, 0x20, 0x20, 0x24), 1),
        },
    };

    static ColorWheelBox() => AffectsRender<ColorWheelBox>(WheelProperty);

    public WheelKnob? Wheel
    {
        get => GetValue(WheelProperty);
        set => SetValue(WheelProperty, value);
    }

    /// <summary>Кружок перерисовывается и тогда, когда значение пришло не от мыши, а от готового набора.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WheelProperty)
        {
            return;
        }

        if (change.OldValue is WheelKnob old)
        {
            old.PropertyChanged -= OnWheelChanged;
        }

        if (change.NewValue is WheelKnob now)
        {
            now.PropertyChanged += OnWheelChanged;
        }

        InvalidateVisual();
    }

    private void OnWheelChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 8)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size / 2) - 2;
        using (context.PushGeometryClip(new EllipseGeometry(new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2))))
        {
            context.DrawRectangle(Hue, null, new Rect(Bounds.Size));
            context.DrawRectangle(Fade, null, new Rect(Bounds.Size));
        }

        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), 1), center, radius, radius);
        if (Wheel is not { } wheel)
        {
            return;
        }

        var at = new Point(center.X + (wheel.X / 100.0 * radius * 0.94), center.Y - (wheel.Y / 100.0 * radius * 0.94));
        context.DrawEllipse(Brushes.Black, null, at, 5.5, 5.5);
        context.DrawEllipse(Brushes.White, null, at, 3.5, 3.5);

        // Середина и оси: по ним видно, насколько сильно цвет сдвинут.
        var faint = new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 1);
        context.DrawLine(faint, new Point(center.X - radius, center.Y), new Point(center.X + radius, center.Y));
        context.DrawLine(faint, new Point(center.X, center.Y - radius), new Point(center.X, center.Y + radius));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Wheel is { IsEnabled: true } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Pointer.Capture(this);
            Move(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Wheel is { IsEnabled: true } && Equals(e.Pointer.Captured, this))
        {
            Move(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    protected override void OnDoubleTapped(TappedEventArgs e)
    {
        base.OnDoubleTapped(e);
        Wheel?.Reset();
        e.Handled = true;
    }

    private void Move(Point point)
    {
        if (Wheel is not { } wheel)
        {
            return;
        }

        var size = Math.Min(Bounds.Width, Bounds.Height);
        var radius = Math.Max(1, (size / 2) - 2);
        var (x, y) = (point.X - (Bounds.Width / 2), point.Y - (Bounds.Height / 2));
        var length = Math.Sqrt((x * x) + (y * y));
        // За кругом точка останавливается на самом краю: так сила сдвига не уходит за 100.
        var scale = length > radius ? radius / length : 1;
        // Обе оси ставятся сразу: правка с одним ключом отменяется целиком.
        wheel.X = (int)Math.Round(x * scale / radius * 100);
        wheel.Y = (int)Math.Round(-y * scale / radius * 100);
    }
}
