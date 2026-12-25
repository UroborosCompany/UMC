// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;

namespace UMC.App.Controls;

/// <summary>
/// Ряд переключателей во всю ширину. Если подписей много и они не помещаются, они переносятся
/// на следующую строку: так части эффектов остаются читаемыми в узкой панели.
/// </summary>
public sealed class Segments : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
        }

        var rows = Rows(availableSize.Width);
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Sum(c => c.DesiredSize.Width));
        var height = rows.Sum(r => r.Max(c => c.DesiredSize.Height));
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            var extra = (finalSize.Width - row.Sum(c => c.DesiredSize.Width)) / Math.Max(1, row.Count);
            var x = 0.0;
            foreach (var child in row)
            {
                var width = Math.Max(0, child.DesiredSize.Width + extra);
                child.Arrange(new Rect(x, y, width, height));
                x += width;
            }

            y += height;
        }

        return finalSize;
    }

    /// <summary>Делит подписи на строки так, чтобы каждая помещалась по ширине.</summary>
    private List<List<Control>> Rows(double most)
    {
        var rows = new List<List<Control>>();
        List<Control>? row = null;
        double width = 0;
        foreach (var child in Children)
        {
            var w = child.DesiredSize.Width;
            if (row is null || (!double.IsInfinity(most) && width + w > most && row.Count > 0))
            {
                rows.Add(row = []);
                width = 0;
            }

            row.Add(child);
            width += w;
        }

        return rows;
    }
}
