// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using UMC.App.ViewModels;
using UMC.Core.Conversion;

namespace UMC.App.Controls;

/// <summary>Кнопки форматов в четыре столбца. Форматы только со звуком отделены промежутком.</summary>
public sealed class FormatGrid : Panel
{
    private const int Columns = 4;
    private const double Gap = 9;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width / Columns, double.PositiveInfinity));
        }

        return new Size(availableSize.Width, Place(availableSize.Width, null));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, (child, place) => child.Arrange(place));
        return finalSize;
    }

    /// <returns>Высота всех рядов.</returns>
    private double Place(double width, Action<Control, Rect>? arrange)
    {
        var top = 0.0;
        foreach (var group in Children.GroupBy(c => c.DataContext is Choice { Value: Container format } && ContainerRules.IsAudioOnly(format)))
        {
            top += top > 0 ? Gap : 0;
            foreach (var row in group.Chunk(Columns))
            {
                var height = row.Max(c => c.DesiredSize.Height);
                for (var i = 0; i < row.Length; i++)
                {
                    arrange?.Invoke(row[i], new Rect(width / Columns * i, top, width / Columns, height));
                }

                top += height;
            }
        }

        return top;
    }
}
