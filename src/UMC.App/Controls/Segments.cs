// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;

namespace UMC.App.Controls;

/// <summary>Ставит части в ряд и делит между ними лишнюю ширину поровну: короткие подписи занимают меньше места.</summary>
public sealed class Segments : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var extra = (finalSize.Width - Children.Sum(c => c.DesiredSize.Width)) / Math.Max(1, Children.Count);
        var x = 0.0;
        foreach (var child in Children)
        {
            var width = Math.Max(0, child.DesiredSize.Width + extra);
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }
}
