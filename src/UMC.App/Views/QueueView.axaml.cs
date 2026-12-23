// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using UMC.App.ViewModels;
using UMC.Core.Conversion;

namespace UMC.App.Views;

/// <summary>Фирменный цвет устройства; для копирования — основной цвет программы.</summary>
public sealed class DeviceBrush : IValueConverter
{
    public static DeviceBrush Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            VideoDevice.Nvidia => "NvidiaBrush",
            VideoDevice.Amd => "AmdBrush",
            VideoDevice.Intel => "IntelBrush",
            VideoDevice.Cpu => "CpuBrush",
            _ => "Acc",
        };
        return Application.Current!.FindResource(Application.Current!.ActualThemeVariant, key) as IBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public partial class QueueView : UserControl
{
    private JobViewModel? _dragged;

    public QueueView()
    {
        InitializeComponent();
        Strip.PartPressed += index => (DataContext as QueueViewModel)?.SelectPart(index);
        Table.AddHandler(PointerPressedEvent, OnGripPressed, RoutingStrategies.Tunnel);
        Table.PointerMoved += OnTablePointerMoved;
        Table.PointerReleased += (_, _) => _dragged = null;
        Table.PointerCaptureLost += (_, _) => _dragged = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is QueueViewModel queue)
        {
            queue.SelectionNeedsView += () => Table.ScrollIntoView(queue.Selected!);
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("narrow", e.NewSize.Width < 1120);
        Classes.Set("tight", e.NewSize.Width < 920);
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source
            && source.GetSelfAndVisualAncestors().OfType<Border>().Any(b => b.Classes.Contains("grip"))
            && JobAt(source) is { IsWaiting: true } job)
        {
            // Мышь держит вся таблица: строка при переезде создаётся заново и потеряла бы её.
            _dragged = job;
            e.Pointer.Capture(Table);
            e.Handled = true;
        }
    }

    private void OnTablePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is { } job
            && Table.InputHitTest(e.GetPosition(Table)) is Visual under
            && JobAt(under) is { IsWaiting: true } place
            && place != job)
        {
            (DataContext as QueueViewModel)?.Move(job, place);
        }
    }

    private static JobViewModel? JobAt(Visual visual) =>
        visual.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext as JobViewModel;
}
