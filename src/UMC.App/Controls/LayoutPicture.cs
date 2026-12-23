// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using UMC.App.Services;

namespace UMC.App.Controls;

/// <summary>Схема панелей редактора: видео закрашено цветом программы.</summary>
public sealed class LayoutPicture : Control
{
    public static readonly StyledProperty<EditorLayout> LayoutProperty =
        AvaloniaProperty.Register<LayoutPicture, EditorLayout>(nameof(Layout));

    public static readonly StyledProperty<IBrush?> PanelBrushProperty =
        AvaloniaProperty.Register<LayoutPicture, IBrush?>(nameof(PanelBrush));

    public static readonly StyledProperty<IBrush?> VideoBrushProperty =
        AvaloniaProperty.Register<LayoutPicture, IBrush?>(nameof(VideoBrush));

    static LayoutPicture() => AffectsRender<LayoutPicture>(LayoutProperty, PanelBrushProperty, VideoBrushProperty);

    public EditorLayout Layout
    {
        get => GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    public IBrush? PanelBrush
    {
        get => GetValue(PanelBrushProperty);
        set => SetValue(PanelBrushProperty, value);
    }

    public IBrush? VideoBrush
    {
        get => GetValue(VideoBrushProperty);
        set => SetValue(VideoBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        const double Gap = 2;
        var half = (width - Gap) / 2;
        var top = Layout == EditorLayout.NoWave ? height : height * 0.64;
        var left = new Rect(0, 0, half, top);
        var right = new Rect(half + Gap, 0, half, top);
        if (Layout == EditorLayout.NoVideo)
        {
            context.FillRectangle(PanelBrush ?? Brushes.Gray, new Rect(0, 0, width, top));
        }
        else
        {
            var isLeft = Layout == EditorLayout.VideoLeft;
            context.FillRectangle(VideoBrush ?? Brushes.Green, isLeft ? left : right);
            context.FillRectangle(PanelBrush ?? Brushes.Gray, isLeft ? right : left);
        }

        if (Layout != EditorLayout.NoWave)
        {
            context.FillRectangle(PanelBrush ?? Brushes.Gray, new Rect(0, top + Gap, width, height - top - Gap));
        }
    }
}
