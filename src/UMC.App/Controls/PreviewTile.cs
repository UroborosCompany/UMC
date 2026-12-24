// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using UMC.App.ViewModels;
using UMC.Core.Montages;

namespace UMC.App.Controls;

/// <summary>Миниатюра эффекта. Переход оживает под мышью, а в покое стоит на кадре, по которому его можно узнать.</summary>
public sealed class PreviewTile : Control
{
    public static readonly StyledProperty<TileSheet?> SheetProperty = AvaloniaProperty.Register<PreviewTile, TileSheet?>(nameof(Sheet));
    public static readonly StyledProperty<int> IndexProperty = AvaloniaProperty.Register<PreviewTile, int>(nameof(Index));
    public static readonly StyledProperty<int> RestProperty = AvaloniaProperty.Register<PreviewTile, int>(nameof(Rest));
    public static readonly StyledProperty<bool> IsMovingProperty = AvaloniaProperty.Register<PreviewTile, bool>(nameof(IsMoving));

    // Сколько кадров постоять в начале и в конце, чтобы было видно, что на что меняется.
    private const int Pause = MontagePreviews.Rate / 2;

    private readonly DispatcherTimer _timer;
    private int _tick;

    static PreviewTile() => AffectsRender<PreviewTile>(SheetProperty, IndexProperty, RestProperty);

    public PreviewTile()
    {
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / MontagePreviews.Rate), DispatcherPriority.Render, (_, _) =>
        {
            _tick++;
            InvalidateVisual();
        });
        _timer.Stop();
    }

    public TileSheet? Sheet
    {
        get => GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    /// <summary>Которая по счёту миниатюра.</summary>
    public int Index
    {
        get => GetValue(IndexProperty);
        set => SetValue(IndexProperty, value);
    }

    /// <summary>Кадр, который виден без движения.</summary>
    public int Rest
    {
        get => GetValue(RestProperty);
        set => SetValue(RestProperty, value);
    }

    public bool IsMoving
    {
        get => GetValue(IsMovingProperty);
        set => SetValue(IsMovingProperty, value);
    }

    /// <summary>Кадр, который сейчас виден.</summary>
    public int Frame
    {
        get
        {
            var count = Sheet?.Frames.Count ?? 0;
            return count < 2 ? 0
                : !_timer.IsEnabled ? Math.Clamp(Rest, 0, count - 1)
                : Math.Clamp((_tick % (count + (2 * Pause))) - Pause, 0, count - 1);
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (Sheet is not { } sheet || Index >= sheet.Count)
        {
            return;
        }

        using var _ = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality });
        context.DrawImage(
            sheet.Frames[Frame],
            new Rect(0, Index * MontagePreviews.Height, MontagePreviews.Width, MontagePreviews.Height),
            new Rect(Bounds.Size));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MontagePreviews.Width;
        return new Size(width, Math.Round(width * MontagePreviews.Height / MontagePreviews.Width));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsMovingProperty || change.Property == SheetProperty)
        {
            Watch(TopLevel.GetTopLevel(this) is not null);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(false);
    }

    private void Watch(bool isVisible)
    {
        var isMoving = isVisible && IsMoving && Sheet is { Frames.Count: > 1 };
        if (isMoving != _timer.IsEnabled)
        {
            _tick = 0;
            _timer.IsEnabled = isMoving;
            InvalidateVisual();
        }
    }
}
