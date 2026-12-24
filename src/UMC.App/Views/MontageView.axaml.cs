// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class MontageView : UserControl
{
    // Ниже этого у дорожки остаётся меньше места под звук, чтобы видео не стало совсем маленьким.
    private const double LowHeight = 640;

    public MontageView()
    {
        InitializeComponent();
        TracksSplitter.DragCompleted += (_, _) =>
        {
            if (Model is { } model)
            {
                model.App.Settings.MontageHeight = Stage.RowDefinitions[2].Height.Value;
            }
        };
        BinBox.AddHandler(PointerPressedEvent, OnBinPressed, RoutingStrategies.Tunnel);
        BinBox.PointerMoved += OnBinMoved;
        BinBox.PointerReleased += (_, e) => EndBinDrag(isDropped: true);
        BinBox.PointerCaptureLost += (_, _) => EndBinDrag(isDropped: false);
        BinBox.DoubleTapped += (_, e) =>
        {
            if ((e.Source as StyledElement)?.DataContext is BinFile file)
            {
                Model?.Put(file.Media);
            }
        };
        foreach (var box in (TextBox[])[StartBox, EndBox, AtBox, LengthBox])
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

    private MontageViewModel? _model;
    private (BinFile File, Point From, bool HasMoved)? _bin;

    private MontageViewModel? Model => DataContext as MontageViewModel;

    /// <summary>На какую дорожку бросили файлы; null, если не на дорожки.</summary>
    public (int Row, double At)? PlaceAt(DragEventArgs e) =>
        Model is { IsExtended: true, HasClips: true } && new Rect(Lines.Bounds.Size).Contains(e.GetPosition(Lines)) ? Lines.PlaceAt(e.GetPosition(Lines)) : null;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model || model == _model)
        {
            return;
        }

        _model = model;
        // Только что поставили метку или текст: сразу можно печатать.
        model.WantsText += isMark => Dispatcher.UIThread.Post(
            () =>
            {
                var box = isMark ? MarkBox : CaptionBox;
                box.Focus();
                box.SelectAll();
            },
            DispatcherPriority.Background);
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MontageViewModel.IsExtended))
            {
                Arrange(Bounds.Size, isModeChanged: true);
            }
        };
        model.Timeline.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(TimelineViewModel.Top))
            {
                Canvas.SetTop(RowsBox, -model.Timeline.Top);
            }
        };
        Arrange(Bounds.Size, isModeChanged: true);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Arrange(e.NewSize, isModeChanged: false);
    }

    /// <summary>Делит место между плеером, настройками и дорожками.</summary>
    private void Arrange(Size size, bool isModeChanged)
    {
        if (size.Width <= 0)
        {
            return;
        }

        var isExtended = Model?.IsExtended == true;
        Work.ColumnDefinitions[2].Width = new GridLength(Math.Clamp((size.Width + 80) * 0.25, 300, 352));
        var tracks = Stage.RowDefinitions[2];
        // Плееру и настройкам остаётся не меньше половины высоты.
        var most = Math.Max(150, size.Height * 0.55);
        if (isExtended)
        {
            tracks.MinHeight = 110;
            tracks.MaxHeight = most;
            tracks.Height = new GridLength(Math.Clamp(isModeChanged || tracks.Height.Value < 110 ? Model!.App.Settings.MontageHeight ?? Math.Min(262, size.Height * 0.45) : tracks.Height.Value, 110, most));
        }
        else
        {
            tracks.MinHeight = 0;
            tracks.MaxHeight = double.PositiveInfinity;
            tracks.Height = new GridLength(size.Height < LowHeight ? 150 : 174);
        }

        var isNarrow = size.Width < (isExtended ? 1180 : 980);
        Tools.Classes.Set("tight", isExtended && isNarrow);
        BinPane.Width = isNarrow ? 176 : 236;
        BinHint.IsVisible = size.Height > LowHeight;
        ZoomLabel.IsVisible = !isNarrow && !isExtended;
        // В узком окне важнее видеть время: качество есть и на вкладке «Весь ролик», масштаб меняет колесо мыши.
        var isTight = isExtended && isNarrow;
        ViewBox.IsVisible = isExtended && !isNarrow;
        (ShortTime.IsVisible, FullTime.IsVisible) = (isTight, !isTight);
        PlayerLine.IsVisible = !isTight;
        PlayerRow.ColumnDefinitions[8].Width = new GridLength(isTight ? 40 : isNarrow ? 60 : 84);
        PlayerRow.ColumnDefinitions[11].Width = new GridLength(isTight ? 0 : isNarrow ? 60 : 84);
    }

    private void OnRowMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.FindAncestorOfType<Border>() is { ContextFlyout: { } menu })
        {
            menu.ShowAt(button);
        }
    }

    private void OnBinPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(BinBox).Properties.IsLeftButtonPressed && (e.Source as StyledElement)?.DataContext is BinFile file)
        {
            _bin = (file, e.GetPosition(this), false);
        }
    }

    private void OnBinMoved(object? sender, PointerEventArgs e)
    {
        if (_bin is not { } drag)
        {
            return;
        }

        var away = e.GetPosition(this) - drag.From;
        if (drag.HasMoved || Math.Abs(away.X) + Math.Abs(away.Y) > 8)
        {
            if (!drag.HasMoved)
            {
                e.Pointer.Capture(BinBox);
                _bin = drag with { HasMoved = true };
                BinBox.Cursor = new Cursor(StandardCursorType.DragCopy);
            }

            Lines.DragFile(drag.File, e.GetPosition(Lines));
        }
    }

    private void EndBinDrag(bool isDropped)
    {
        if (_bin is { HasMoved: true } drag)
        {
            BinBox.Cursor = null;
            if (isDropped)
            {
                Lines.DropFile(drag.File);
            }
            else
            {
                Lines.DropGhost();
            }
        }

        _bin = null;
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
            if (box == AtBox || box == LengthBox)
            {
                model.SetItemTime(box == LengthBox, box.Text ?? "");
                box.Text = box == LengthBox ? model.LengthText : model.AtText;
                return;
            }

            var isStart = box == StartBox;
            model.SetEdge(isStart, box.Text ?? "");
            box.Text = isStart ? model.StartText : model.EndText;
        }
    }
}
