// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class ConverterView : UserControl
{
    // Ширина окна 1200 минус колонка разделов.
    private const double NarrowWidth = 1120;

    private static readonly FuncTemplate<Panel?> Column = new(() => new VirtualizingStackPanel());
    private static readonly FuncTemplate<Panel?> Row = new(() => new VirtualizingStackPanel { Orientation = Orientation.Horizontal });

    private bool? _isNarrow;

    public ConverterView() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Arrange(e.NewSize);
    }

    private void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is ConverterViewModel { Player: { HasMedia: true } player } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            (e.ClickCount == 2 ? player.ToggleFullScreenCommand : player.PlayCommand).Execute(null);
        }
    }

    /// <summary>В узком окне файлы переезжают наверх, в одну строку.</summary>
    private void Arrange(Size size)
    {
        var isNarrow = size.Width < NarrowWidth;
        if (_isNarrow != isNarrow)
        {
            _isNarrow = isNarrow;
            Grid.SetColumnSpan(FilesPane, isNarrow ? 3 : 1);
            Grid.SetRowSpan(FilesPane, isNarrow ? 1 : 2);
            FilesPane.BorderThickness = isNarrow ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
            foreach (var pane in new Control[] { Middle, SettingsPane })
            {
                Grid.SetRow(pane, isNarrow ? 1 : 0);
                Grid.SetRowSpan(pane, isNarrow ? 1 : 2);
            }

            Grid.SetColumn(Middle, isNarrow ? 0 : 1);
            Grid.SetColumnSpan(Middle, isNarrow ? 2 : 1);
            DockPanel.SetDock(List, isNarrow ? Dock.Left : Dock.Top);
            List.ItemsPanel = isNarrow ? Row : Column;
            List.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, isNarrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
            ModeBox.Classes.Set("tight", isNarrow);
            DropIcon.IsVisible = PresetLabel.IsVisible = !isNarrow;
        }

        var side = isNarrow ? 0 : Math.Clamp((size.Width + 80) * 0.23, 264, 330);
        var settings = isNarrow ? 330 : Math.Clamp((size.Width + 80) * 0.27, 326, 370);
        Work.ColumnDefinitions[0].Width = new GridLength(side);
        Work.ColumnDefinitions[2].Width = new GridLength(settings);

        // Списку оставляем место под рамку, куда бросают файлы.
        const double bars = 102;
        List.MaxHeight = isNarrow ? double.PositiveInfinity : Math.Max(120, size.Height - bars - 98);
        List.MaxWidth = isNarrow ? size.Width - 170 : double.PositiveInfinity;
        Screen.Height = Math.Min((size.Width - side - settings) * 9 / 16, (size.Height + 34) * 0.46);
    }
}
