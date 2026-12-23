// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace UMC.App.Controls;

/// <summary>Значок цвета окружающего текста.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<IconKind> KindProperty =
        AvaloniaProperty.Register<Icon, IconKind>(nameof(Kind));

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), 1.5);

    /// <summary>Закрасить контур, например выбранную звёздочку.</summary>
    public static readonly StyledProperty<bool> IsFilledProperty =
        AvaloniaProperty.Register<Icon, bool>(nameof(IsFilled));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    private static readonly Dictionary<string, Geometry> Parsed = [];

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, StrokeWidthProperty, ForegroundProperty, IsFilledProperty);
        WidthProperty.OverrideDefaultValue<Icon>(20);
        HeightProperty.OverrideDefaultValue<Icon>(20);
    }

    public IconKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public bool IsFilled
    {
        get => GetValue(IsFilledProperty);
        set => SetValue(IsFilledProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (!IconShapes.All.TryGetValue(Kind, out var shapes) || Foreground is not { } brush)
        {
            return;
        }

        using var _ = context.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24));
        foreach (var (kind, path) in shapes)
        {
            var dash = kind == StrokeKind.Dash ? new ImmutableDashStyle([1.7, 1.5], 0) : null;
            var color = kind == StrokeKind.Cut ? this.FindResource(ActualThemeVariant, "Bg") as IBrush : brush;
            var pen = kind == StrokeKind.Fill ? null : new Pen(color, StrokeWidth, dash, PenLineCap.Round, PenLineJoin.Round);
            var fill = IsFilled || kind is StrokeKind.Fill or StrokeKind.Both ? brush : null;
            context.DrawGeometry(fill, pen, Parse(path));
        }
    }

    private static Geometry Parse(string path)
    {
        if (!Parsed.TryGetValue(path, out var geometry))
        {
            Parsed[path] = geometry = Geometry.Parse(path);
        }

        return geometry;
    }
}
