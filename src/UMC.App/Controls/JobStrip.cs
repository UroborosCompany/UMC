// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace UMC.App.Controls;

/// <param name="Weight">Доля ширины: чем дольше задача, тем шире.</param>
/// <param name="Fraction">Готово от 0 до 1.</param>
public sealed record StripPart(string Name, double Weight, double Fraction, bool IsFailed, bool IsSelected);

/// <summary>Все задачи очереди одной полосой. Щелчок выбирает задачу.</summary>
public sealed class JobStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<StripPart>?> PartsProperty =
        AvaloniaProperty.Register<JobStrip, IReadOnlyList<StripPart>?>(nameof(Parts));

    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<JobStrip, IBrush?>(nameof(Track));
    public static readonly StyledProperty<IBrush?> DoneProperty = AvaloniaProperty.Register<JobStrip, IBrush?>(nameof(Done));
    public static readonly StyledProperty<IBrush?> FailedProperty = AvaloniaProperty.Register<JobStrip, IBrush?>(nameof(Failed));
    public static readonly StyledProperty<IBrush?> OutlineProperty = AvaloniaProperty.Register<JobStrip, IBrush?>(nameof(Outline));

    private const double Gap = 3;

    static JobStrip() => AffectsRender<JobStrip>(PartsProperty, TrackProperty, DoneProperty, FailedProperty, OutlineProperty);

    public event Action<int>? PartPressed;

    public IReadOnlyList<StripPart>? Parts
    {
        get => GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public IBrush? Done
    {
        get => GetValue(DoneProperty);
        set => SetValue(DoneProperty, value);
    }

    public IBrush? Failed
    {
        get => GetValue(FailedProperty);
        set => SetValue(FailedProperty, value);
    }

    public IBrush? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        // Прозрачный фон нужен, чтобы щелчки доходили и между частями.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        foreach (var (part, place) in Layout())
        {
            context.DrawRectangle(part.IsFailed ? Failed : Track, null, place, 2, 2);
            if (!part.IsFailed && part.Fraction > 0)
            {
                using var _ = context.PushClip(new RoundedRect(place, 2));
                context.FillRectangle(Done!, place.WithWidth(place.Width * part.Fraction));
            }

            if (part.IsSelected)
            {
                context.DrawRectangle(null, new Pen(Outline), place.Inflate(1.5), 3, 3);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IndexAt(e.GetPosition(this)) is { } index)
        {
            PartPressed?.Invoke(index);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        ToolTip.SetTip(this, IndexAt(e.GetPosition(this)) is { } index ? Parts![index].Name : null);
    }

    private int? IndexAt(Point point)
    {
        var index = Layout().FindIndex(p => point.X >= p.Place.X && point.X < p.Place.Right + Gap);
        return index < 0 ? null : index;
    }

    private List<(StripPart Part, Rect Place)> Layout()
    {
        var result = new List<(StripPart, Rect)>();
        if (Parts is not { Count: > 0 } parts)
        {
            return result;
        }

        var room = Math.Max(0, Bounds.Width - (Gap * (parts.Count - 1)));
        var total = parts.Sum(p => p.Weight);
        var x = 0.0;
        foreach (var part in parts)
        {
            var width = room * part.Weight / total;
            result.Add((part, new Rect(x, 0, width, Bounds.Height)));
            x += width + Gap;
        }

        return result;
    }
}
