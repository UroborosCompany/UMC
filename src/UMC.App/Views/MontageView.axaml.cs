// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UMC.App.ViewModels;
using UMC.Core.Montages;

namespace UMC.App.Views;

public partial class MontageView : UserControl
{
    // Ниже этого у дорожки остаётся меньше места под звук, чтобы видео не стало совсем маленьким.
    private const double LowHeight = 640;

    // С какого расстояния нажатие на вид эффекта становится перетаскиванием.
    private const double DragReach = 6;

    // Вид эффекта, за который взялись мышью, и потащили ли его.
    private EffectKind? _fxPick;
    private Point _fxStart;
    private bool _fxMoved;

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
        // Строку стопки эффектов ведут по всему списку: за ручку берутся, а двигают где угодно.
        foreach (var box in (ItemsControl[])[VideoEffectsBox, AudioEffectsBox])
        {
            box.PointerMoved += OnEffectGripMoved;
        }

        // Эффект тащат из списка на кусок: слушаем окно целиком, потому что кнопка держит указатель
        // и сама помечает нажатие обработанным — поэтому смотрим туннель и уже обработанные события.
        AddHandler(PointerPressedEvent, OnFxPickPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnFxDragMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnFxDragReleased, RoutingStrategies.Tunnel, handledEventsToo: true);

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

    // Перетаскивание строки стопки эффектов: за какую ручку взялись.
    private EffectKind? _draggedEffect;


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

    /// <summary>Взялись за вид эффекта в списке: с этого начинается перетаскивание на дорожку.</summary>
    private void OnFxPickPressed(object? sender, PointerPressedEventArgs e)
    {
        _fxPick = null;
        _fxMoved = false;
        if (Model is not { } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Кнопка вида эффекта в списке «добавить».
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not { } button ||
            !button.Classes.Contains("fxpick") || button.DataContext is not Choice { Value: EffectKind kind })
        {
            return;
        }

        // Взялись за вид: если дальше поведут мышь, эффект поедет на дорожку.
        (_fxPick, _fxStart) = (kind, e.GetPosition(this));
        model.BeginEffectDrag(kind);
    }

    /// <summary>Пока тащат эффект, под куском под мышью загорается рамка: туда он и встанет.</summary>
    private void OnFxDragMoved(object? sender, PointerEventArgs e)
    {
        if (Model is not { } model)
        {
            return;
        }

        if (_fxPick is { } picked && !_fxMoved)
        {
            var at = e.GetPosition(this);
            if (Math.Abs(at.X - _fxStart.X) < DragReach && Math.Abs(at.Y - _fxStart.Y) < DragReach)
            {
                return;
            }

            _fxMoved = true;
            model.BeginEffectDrag(picked);
            model.AnnounceEffectDrag();
        }

        if (model.DraggedEffect is not null)
        {
            model.EffectDropClip = ClipUnder(e);
        }
    }

    /// <summary>Отпустили эффект: он встаёт в стопку куска, над которым отпустили.</summary>
    private void OnFxDragReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (picked, moved) = (_fxPick is not null, _fxMoved);
        _fxPick = null;
        _fxMoved = false;
        if (Model is not { DraggedEffect: not null } model)
        {
            return;
        }

        // Просто щёлкнули по виду: добавление в текущий кусок делает сама кнопка.
        if (!picked || !moved)
        {
            model.CancelEffectDrag();
            return;
        }

        model.DropEffect(ClipUnder(e));
    }

    /// <summary>Кусок дорожки под мышью; null — мышь не над куском.</summary>
    private int? ClipUnder(PointerEventArgs e) =>
        this.GetVisualDescendants().OfType<TracksView>().FirstOrDefault(track => track.IsEffectivelyVisible) is { } view
            ? view.ClipUnder(e.GetPosition(view))
            : null;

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

    private void OnEffectGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: EffectRow row } grip && e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
        {
            _draggedEffect = row.Kind;
            e.Pointer.Capture(grip);
            e.Handled = true;
        }
    }

    private void OnEffectGripMoved(object? sender, PointerEventArgs e)
    {
        // Кнопку не спрашиваем: в headless-проверке состояние кнопки между событиями не переносится,
        // а конец перетаскивания и так приходит отдельным событием.
        if (_draggedEffect is not { } kind || sender is not ItemsControl box)
        {
            return;
        }

        var rows = box.GetRealizedContainers().Where(c => c.DataContext is EffectRow).ToList();
        var dragged = rows.FindIndex(c => c.DataContext is EffectRow row && row.Kind == kind);
        if (dragged < 0)
        {
            return;
        }

        for (var at = 0; at < rows.Count; at++)
        {
            // Строку ведут до соседней: там и меняются местами.
            var inside = e.GetPosition(rows[at]);
            if (at != dragged && inside.Y >= 0 && inside.Y <= rows[at].Bounds.Height && inside.X >= 0 && inside.X <= rows[at].Bounds.Width)
            {
                Model?.MoveEffectTo(((EffectRow)rows[dragged].DataContext!).Index, ((EffectRow)rows[at].DataContext!).Index);
                return;
            }
        }
    }

    private void OnEffectGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        _draggedEffect = null;
        e.Pointer.Capture(null);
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
