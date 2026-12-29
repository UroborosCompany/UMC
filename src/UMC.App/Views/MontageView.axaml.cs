// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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

    // Кирпичик на полке, за который взялись мышью, и потащили ли его.
    private EffectKind? _shelfKind;
    private Point _shelfStart;
    private bool _shelfMoved;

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

        // Вкладки справа делят одну прокрутку: без сброса новая вкладка открывалась с середины.
        TabBox.SelectionChanged += (_, _) => ScrollEffectsToTop();
        // Указатель могли отобрать посреди перетаскивания: эффект тогда не бросаем наугад.
        AddHandler(PointerCaptureLostEvent, OnShelfCaptureLost, RoutingStrategies.Bubble);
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

    /// <summary>Какую строку эффекта сейчас ведут за ручку; null — не ведут.</summary>
    public EffectKind? DraggedRow => _draggedEffect;


    private MontageViewModel? Model => DataContext as MontageViewModel;

    /// <summary>
    /// Прокрутка панели наверх после смены раздела: иначе новый раздел открывается с середины
    /// и ползунков не видно. Ждём расчёта размеров – до него прокрутка возвращается обратно.
    /// </summary>
    private void ScrollEffectsToTop() => Dispatcher.UIThread.Post(
        () => EffectsScroll.Offset = default,
        DispatcherPriority.Background);

    /// <summary>
    /// Куда встанет брошенный файл. Место важно в обоих режимах: и на многих дорожках,
    /// и на единственной дорожке простого режима.
    /// </summary>
    public (int Row, double At)? PlaceAt(DragEventArgs e)
    {
        if (Model is not { HasClips: true } model)
        {
            return null;
        }

        if (model.IsExtended)
        {
            return new Rect(Lines.Bounds.Size).Contains(e.GetPosition(Lines)) ? Lines.PlaceAt(e.GetPosition(Lines)) : null;
        }

        var at = e.GetPosition(SingleTrack);
        return new Rect(SingleTrack.Bounds.Size).Contains(at) ? (0, Math.Max(0, model.Timeline.At(at.X))) : null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model || model == _model)
        {
            return;
        }

        _model = model;
        // Только что поставили метку или текст: сразу можно печатать.
        // Открыли другой раздел эффектов — прокрутка наверх: иначе ползунки остаются за краем.
        model.Part.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(Picker.Selected))
            {
                ScrollEffectsToTop();
            }
        };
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

    /// <summary>Взялись за кирпичик на полке эффектов: дальше его либо тащат на кусок, либо кладут щелчком.</summary>
    private void OnShelfPressed(object? sender, PointerPressedEventArgs e)
    {
        _shelfKind = null;
        _shelfMoved = false;
        if (Model is not { } model || sender is not Control chip || chip.DataContext is not Choice { Value: EffectKind kind } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Указатель держим сами: тогда движение и отпускание придут сюда, даже когда мышь уже над дорожкой.
        _shelfKind = kind;
        _shelfStart = e.GetPosition(this);
        e.Pointer.Capture(chip);
        e.Handled = true;
        model.BeginEffectDrag(kind);
    }

    /// <summary>Ведут эффект к дорожке: кусок под мышью загорается рамкой.</summary>
    private void OnShelfMoved(object? sender, PointerEventArgs e)
    {
        if (Model is not { } model || _shelfKind is null)
        {
            return;
        }

        if (!_shelfMoved)
        {
            var at = e.GetPosition(this);
            if (Math.Abs(at.X - _shelfStart.X) < DragReach && Math.Abs(at.Y - _shelfStart.Y) < DragReach)
            {
                return;
            }

            _shelfMoved = true;
            model.AnnounceEffectDrag();
        }

        model.EffectDropClip = ClipUnder(e);
    }

    /// <summary>Отпустили: на куске — эффект встаёт в его стопку, на полке — на выбранный кусок.</summary>
    private void OnShelfReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (kind, moved) = (_shelfKind, _shelfMoved);
        _shelfKind = null;
        _shelfMoved = false;
        if (Model is not { } model || kind is not { } picked)
        {
            return;
        }

        if (moved)
        {
            model.DropEffect(ClipUnder(e));
            return;
        }

        // Просто щёлкнули: эффект кладётся на кусок, который сейчас выбран.
        model.CancelEffectDrag();
        model.AddEffectCommand.Execute(picked);
    }

    /// <summary>Указатель отобрали: бросок отменяется, а не срабатывает где попало.</summary>
    private void OnShelfCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_shelfKind is null)
        {
            return;
        }

        _shelfKind = null;
        _shelfMoved = false;
        Model?.CancelEffectDrag();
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

    /// <summary>
    /// Строку эффекта берут нажатием на неё саму, а не только за ручку: так перетаскивание
    /// работает в любом окне, где у ручки бывает своя область нажатия.
    /// </summary>
    private void OnEffectRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: EffectRow row } && !IsByButton(e.Source as Visual))
        {
            _draggedEffect = row.Kind;
        }
    }

    /// <summary>Отпустили на строке: если вели эффект, он меняется местами со строкой под указателем.</summary>
    private void OnEffectRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggedEffect is { } kind)
        {
            MoveEffectUnder(e, kind);
            _draggedEffect = null;
        }
    }

    /// <summary>Нажали на кнопку или флажок строки: это их дело, а не перетаскивание.</summary>
    private static bool IsByButton(Visual? source)
    {
        for (var at = source; at is not null; at = at.GetVisualParent())
        {
            if (at is Button or ToggleButton)
            {
                return true;
            }

            if (at is Border border && border.Classes.Contains("fx"))
            {
                return false;
            }
        }

        return false;
    }

    private void OnEffectGripPressed(object? sender, PointerPressedEventArgs e)
    {
        // Состояние кнопки не спрашиваем: в проверке с настоящим окном оно приходит не всегда,
        // а нажатие на ручку и так означает «взяли строку».
        if (sender is Control { DataContext: EffectRow row } grip)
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
        if (_draggedEffect is { } kind)
        {
            MoveEffectUnder(e, kind);
        }
    }

    private void OnEffectGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Отпустили над соседней строкой — меняем местами, даже если движение не дошло.
        if (_draggedEffect is { } kind)
        {
            MoveEffectUnder(e, kind);
        }

        _draggedEffect = null;
        e.Pointer.Capture(null);
    }

    /// <summary>Меняет местами эффект, который ведут за ручку, и строку под указателем.</summary>
    private void MoveEffectUnder(PointerEventArgs e, EffectKind kind)
    {
        var box = EffectKinds.IsAudio(kind) ? AudioEffectsBox : VideoEffectsBox;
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
