// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class MontageView : UserControl
{
    // Ниже этого у дорожки остаётся меньше места под звук, чтобы видео не стало совсем маленьким.
    private const double LowHeight = 640;

    public MontageView()
    {
        InitializeComponent();
        foreach (var box in (TextBox[])[StartBox, EndBox])
        {
            box.LostFocus += (_, _) => Apply(box);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Apply(box);
                    box.SelectAll();
                    e.Handled = true;
                }
            };
        }
    }

    private MontageViewModel? Model => DataContext as MontageViewModel;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Work.ColumnDefinitions[1].Width = new GridLength(Math.Clamp((e.NewSize.Width + 80) * 0.25, 300, 352));
        Track.Height = e.NewSize.Height < LowHeight ? 150 : 174;
        var isNarrow = e.NewSize.Width < 980;
        ZoomLabel.IsVisible = !isNarrow;
        PlayerRow.ColumnDefinitions[7].Width = PlayerRow.ColumnDefinitions[10].Width = new GridLength(isNarrow ? 60 : 84);
    }

    private void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is { Player: { HasMedia: true } player } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            (e.ClickCount == 2 ? player.ToggleFullScreenCommand : player.PlayCommand).Execute(null);
        }
    }

    private void Apply(TextBox box)
    {
        if (Model is { } model)
        {
            var isStart = box == StartBox;
            model.SetEdge(isStart, box.Text ?? "");
            box.Text = isStart ? model.StartText : model.EndText;
        }
    }
}
