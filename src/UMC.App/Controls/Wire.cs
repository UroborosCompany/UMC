// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace UMC.App.Controls;

/// <summary>Линия между дорожкой исходника и дорожкой результата.</summary>
public sealed class Wire : Control
{
    public static readonly StyledProperty<bool> HasArrowProperty = AvaloniaProperty.Register<Wire, bool>(nameof(HasArrow));

    /// <summary>Дорожка не войдёт в файл: линия обрывается.</summary>
    public static readonly StyledProperty<bool> IsBrokenProperty = AvaloniaProperty.Register<Wire, bool>(nameof(IsBroken));

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Wire>();

    static Wire() => AffectsRender<Wire>(HasArrowProperty, IsBrokenProperty, ForegroundProperty);

    public bool HasArrow
    {
        get => GetValue(HasArrowProperty);
        set => SetValue(HasArrowProperty, value);
    }

    public bool IsBroken
    {
        get => GetValue(IsBrokenProperty);
        set => SetValue(IsBrokenProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, y) = (Bounds.Width, Math.Round(Bounds.Height / 2));
        if (IsBroken)
        {
            if (!HasArrow)
            {
                context.DrawLine(new Pen(Foreground, 2, new ImmutableDashStyle([2, 2], 0)), new Point(0, y), new Point(width, y));
            }

            return;
        }

        context.DrawLine(new Pen(Foreground, 2), new Point(0, y), new Point(HasArrow ? width - 6 : width, y));
        if (HasArrow)
        {
            context.DrawGeometry(
                Foreground,
                null,
                new PolylineGeometry([new Point(width - 7, y - 5), new Point(width, y), new Point(width - 7, y + 5)], isFilled: true));
        }
    }
}
