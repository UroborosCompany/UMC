// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Threading;
using UMC.App.Services;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class SubtitlesView : UserControl
{
    // Доли ширины таблицы и высоты волны, между которыми можно двигать границы.
    private const double MinTable = 28;
    private const double MaxTable = 70;
    private const double MinWave = 70;
    private const double MaxWave = 360;
    private const int SplitterSize = 7;

    private SubtitlesViewModel? _model;

    public SubtitlesView()
    {
        InitializeComponent();
        Bar.SetValue(AccessText.ShowAccessKeyProperty, true);
        SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Width < 1000);
            ArrangePanes();
        };
        TablePane.SizeChanged += (_, e) =>
        {
            TablePane.Classes.Set("narrow", e.NewSize.Width < 540);
            TablePane.Classes.Set("tight", e.NewSize.Width < 420);
            TablePane.Classes.Set("short", e.NewSize.Height < 330);
        };

        // После перехода к другой строке и смены размера выбранная строка должна быть видна.
        Lines.SelectionChanged += (_, _) => ShowSelected();
        Lines.SizeChanged += (_, _) => Dispatcher.UIThread.Post(ShowSelected, DispatcherPriority.Background);
        Lines.DoubleTapped += (_, _) => _model?.EditTextCommand.Execute(null);
        // Сам список тоже забирает Enter, поэтому клавиша нужна раньше него.
        Lines.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None })
            {
                _model?.EditTextCommand.Execute(null);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        foreach (var box in (TextBox[])[StartBox, DurationBox])
        {
            box.AddHandler(KeyDownEvent, OnTimeKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            box.LostFocus += (_, _) => TimeBinding(box)?.UpdateTarget();
        }

        TextField.GotFocus += (_, _) => SetTyping(true);
        TextField.LostFocus += (_, _) => SetTyping(false);
        Screen.CaptionMoved += move => _model?.MoveCaption(move);
        Screen.CaptionClicked += () => _model?.Player.PlayCommand.Execute(null);
        FindBar.KeyDown += OnFindKey;
        TableSplitter.DragCompleted += (_, _) => KeepSizes();
        TableSplitter.KeyUp += (_, _) => KeepSizes();
        WaveSplitter.DragCompleted += (_, _) => KeepSizes();
        WaveSplitter.KeyUp += (_, _) => KeepSizes();
    }

    /// <summary>Ставит клавиатуру на таблицу: стрелки сразу переключают строки.</summary>
    public void FocusLines()
    {
        if (_model?.HasRows == true)
        {
            // Список получает фокус через выбранную строку, а она появляется после разметки.
            Dispatcher.UIThread.Post(() => (Lines.ContainerFromIndex(Lines.SelectedIndex) ?? Lines).Focus(), DispatcherPriority.Background);
        }
        else
        {
            Wave.Focus();
        }
    }

    private void ShowSelected()
    {
        if (Lines.SelectedItem is { } row)
        {
            Lines.ScrollIntoView(row);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null || DataContext is not SubtitlesViewModel model)
        {
            return;
        }

        _model = model;
        model.TextWanted += () => Dispatcher.UIThread.Post(() =>
        {
            TextField.Focus();
            TextField.SelectAll();
        });
        model.FindWanted += () => Dispatcher.UIThread.Post(() =>
        {
            FindBox.Focus();
            FindBox.SelectAll();
        });
        model.PropertyChanged += OnModelChanged;
        ArrangePanes();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SubtitlesViewModel.Layout))
        {
            ArrangePanes();
        }
        else if (e.PropertyName == nameof(SubtitlesViewModel.Selected) && Lines.IsKeyboardFocusWithin)
        {
            // Удалённая строка уносит с собой фокус, и клавиши перестали бы работать.
            FocusLines();
        }
    }

    private void SetTyping(bool isTyping)
    {
        if (_model is not null)
        {
            _model.IsTyping = isTyping;
        }
    }

    /// <summary>Ставит панели по местам и задаёт их размеры.</summary>
    private void ArrangePanes()
    {
        if (_model is not { Layout: var layout, Settings: var settings } || Bounds.Width <= 0)
        {
            return;
        }

        var hasVideo = layout != EditorLayout.NoVideo;
        var hasWave = layout != EditorLayout.NoWave;
        var isLeft = layout == EditorLayout.VideoLeft;
        VideoPane.IsVisible = TableSplitter.IsVisible = hasVideo;
        WaveSplitter.IsVisible = Wave.IsVisible = WaveBar.IsVisible = hasWave;

        var table = hasVideo ? Math.Clamp(settings.EditorTableWidth, MinTable, MaxTable) : 100;
        var columns = Body.ColumnDefinitions;
        var (tableColumn, videoColumn) = isLeft ? (columns[2], columns[0]) : (columns[0], columns[2]);
        tableColumn.Width = new GridLength(table, GridUnitType.Star);
        tableColumn.MinWidth = Bounds.Width * MinTable / 100;
        videoColumn.Width = new GridLength(100 - table, GridUnitType.Star);
        videoColumn.MinWidth = hasVideo ? Bounds.Width * (100 - MaxTable) / 100 : 0;
        columns[1].Width = new GridLength(hasVideo ? SplitterSize : 0);
        Grid.SetColumn(TablePane, isLeft ? 2 : 0);
        Grid.SetColumn(VideoPane, isLeft ? 0 : 2);

        // Без сохранённой высоты волна занимает пятую часть редактора.
        var rows = Body.RowDefinitions;
        var height = Math.Clamp(settings.EditorWaveHeight ?? Math.Clamp(Bounds.Height * 0.2, 80, 220), MinWave, MaxWave);
        rows[0].MinHeight = 170;
        rows[1].Height = new GridLength(hasWave ? SplitterSize : 0);
        rows[2].Height = new GridLength(hasWave ? height : 0);
        rows[2].MinHeight = hasWave ? MinWave : 0;
        rows[2].MaxHeight = MaxWave;
    }

    private void KeepSizes()
    {
        if (_model is not { Settings: var settings })
        {
            return;
        }

        var video = VideoPane.Bounds.Width;
        if (video > 0)
        {
            settings.EditorTableWidth = Math.Round(TablePane.Bounds.Width / (TablePane.Bounds.Width + video) * 100, 1);
        }

        if (Wave.IsVisible && Math.Abs(Wave.Bounds.Height - Body.RowDefinitions[2].Height.Value) < 1)
        {
            settings.EditorWaveHeight = Math.Round(Wave.Bounds.Height);
        }
    }

    private static BindingExpressionBase? TimeBinding(TextBox box) =>
        BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty);

    private void OnTimeKey(object? sender, KeyEventArgs e)
    {
        var box = (TextBox)sender!;
        var direction = e.Key switch { Key.Up => "+", Key.Down => "-", _ => null };
        // Ctrl+S должен сохранить и то, что ещё набирают.
        if (e.Key == Key.Enter || direction is not null || e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            // Непонятное время программа не принимает и показывает прежнее.
            TimeBinding(box)?.UpdateSource();
            TimeBinding(box)?.UpdateTarget();
        }

        if (direction is not null)
        {
            _model?.NudgeCommand.Execute(box.Tag + direction);
        }

        e.Handled = e.Key == Key.Enter || direction is not null;
    }

    private void OnFindKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _model?.CloseFindCommand.Execute(null);
            FocusLines();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.Source is TextBox)
        {
            _model?.FindNextCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_model is { Player: { HasMedia: true } player } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            (e.ClickCount == 2 ? player.ToggleFullScreenCommand : player.PlayCommand).Execute(null);
        }
    }
}
