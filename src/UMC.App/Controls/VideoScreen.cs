// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Threading;
using UMC.App.ViewModels;
using UMC.Core.Subtitles;

namespace UMC.App.Controls;

/// <summary>Показывает кадр плеера и поверх него текущую строку субтитров.</summary>
public sealed class VideoScreen : Control
{
    public static readonly StyledProperty<PlayerViewModel?> PlayerProperty =
        AvaloniaProperty.Register<VideoScreen, PlayerViewModel?>(nameof(Player));

    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<VideoScreen, string?>(nameof(Caption));

    /// <summary>Показывать видео здесь. У плеера два экрана: в редакторе и на весь экран.</summary>
    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<VideoScreen, bool>(nameof(IsActive));

    /// <summary>В каких единицах внутри субтитров заданы точки.</summary>
    public static readonly StyledProperty<Size> CaptionCanvasProperty =
        AvaloniaProperty.Register<VideoScreen, Size>(nameof(CaptionCanvas), new Size(384, 288));

    /// <summary>Текст можно перетащить мышью.</summary>
    public static readonly StyledProperty<bool> CanMoveCaptionProperty =
        AvaloniaProperty.Register<VideoScreen, bool>(nameof(CanMoveCaption));

    // Отступы от краёв картинки в её долях.
    private const double SideMargin = 0.05;
    private const double EdgeMargin = 0.06;

    // Пока мышь не сдвинулась на столько точек, это щелчок.
    private const double DragStart = 4;

    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);

    // Плеер перезапускает FFmpeg под новый размер, поэтому ждём, пока границу панели перестанут двигать.
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private WriteableBitmap? _picture;
    private Rect _screen;
    private Rect _caption;
    private Point _anchor;
    private CaptionDrag? _drag;

    static VideoScreen() => AffectsRender<VideoScreen>(CaptionProperty, CaptionCanvasProperty);

    public VideoScreen()
    {
        ClipToBounds = true;
        _resize.Tick += (_, _) =>
        {
            _resize.Stop();
            SendSize();
        };
    }

    public PlayerViewModel? Player
    {
        get => GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public Size CaptionCanvas
    {
        get => GetValue(CaptionCanvasProperty);
        set => SetValue(CaptionCanvasProperty, value);
    }

    public bool CanMoveCaption
    {
        get => GetValue(CanMoveCaptionProperty);
        set => SetValue(CanMoveCaptionProperty, value);
    }

    /// <summary>Текст перетащили на новое место.</summary>
    public event Action<CaptionMove>? CaptionMoved;

    /// <summary>По тексту щёлкнули, но не потащили.</summary>
    public event Action? CaptionClicked;

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        var place = new Rect(Bounds.Size);
        if (_picture is not null)
        {
            var scale = Math.Min(place.Width / _picture.Size.Width, place.Height / _picture.Size.Height);
            place = place.CenterRect(new Rect(_picture.Size * scale));
            context.DrawImage(_picture, place);
        }

        _screen = place;
        _caption = default;
        if (!string.IsNullOrEmpty(Caption) && place.Width > 0)
        {
            DrawCaption(context, place, Caption);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlayerProperty)
        {
            if (change.OldValue is PlayerViewModel old)
            {
                old.FrameChanged -= ShowFrame;
            }

            if (Player is not null)
            {
                Player.FrameChanged += ShowFrame;
            }

            ShowFrame();
        }
        else if (change.Property == IsActiveProperty)
        {
            SendSize();
            ShowFrame();
        }
        else if (change.Property == BoundsProperty)
        {
            _resize.Stop();
            _resize.Start();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);
        if (CanMoveCaption && e.ClickCount == 1 && _caption.Contains(point) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _drag = new CaptionDrag(point, _anchor, _caption, SubtitlePlace.Of(Caption ?? "").Zone, false);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_drag is not { } drag)
        {
            Cursor = CanMoveCaption && _caption.Contains(point) ? MoveCursor : null;
            return;
        }

        var shift = point - drag.Start;
        if (!drag.IsMoving && Math.Max(Math.Abs(shift.X), Math.Abs(shift.Y)) < DragStart)
        {
            return;
        }

        // Текст не выходит за картинку, а рядом с серединой сам встаёт ровно.
        var x = Keep(shift.X, _screen.Left - drag.Box.Left, _screen.Right - drag.Box.Right);
        var y = Keep(shift.Y, _screen.Top - drag.Box.Top, _screen.Bottom - drag.Box.Bottom);
        var middle = _screen.Center.X - drag.Box.Center.X;
        if (Math.Abs(x - middle) < _screen.Width * 0.012)
        {
            x = middle;
        }

        var anchor = drag.Anchor + new Point(x, y) - _screen.TopLeft;
        var center = drag.Box.Center + new Point(x, y) - _screen.TopLeft;
        _drag = drag with { IsMoving = true };
        CaptionMoved?.Invoke(new CaptionMove(
            new SubtitlePlace(
                drag.Zone,
                Math.Round(anchor.X / _screen.Width * CaptionCanvas.Width),
                Math.Round(anchor.Y / _screen.Height * CaptionCanvas.Height)),
            1 + Third(center.X / _screen.Width) + (3 * (2 - Third(center.Y / _screen.Height))),
            !drag.IsMoving));

        static double Keep(double value, double from, double to) => from <= to ? Math.Clamp(value, from, to) : (from + to) / 2;
        static int Third(double part) => Math.Clamp((int)(part * 3), 0, 2);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is { } drag)
        {
            _drag = null;
            e.Pointer.Capture(null);
            if (!drag.IsMoving)
            {
                CaptionClicked?.Invoke();
            }
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
    }

    private void DrawCaption(DrawingContext context, Rect place, string caption)
    {
        var wanted = SubtitlePlace.Of(caption);
        var parts = Rich.Parts(caption).ToList();
        var size = Math.Max(13, place.Width * 0.043);
        var text = new FormattedText(
            string.Concat(parts.Select(p => p.Text)),
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface("Arial", FontStyle.Normal, FontWeight.Bold),
            size,
            Brushes.White)
        {
            TextAlignment = wanted.Column switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right },
            MaxTextWidth = place.Width * (1 - (2 * SideMargin)),
            LineHeight = size * 1.24,
        };
        var start = 0;
        foreach (var part in parts)
        {
            if (part.IsItalic)
            {
                text.SetFontStyle(FontStyle.Italic, start, part.Text.Length);
            }

            start += part.Text.Length;
        }

        // Точка, к которой текст прижат своей стороной или углом.
        _anchor = wanted.IsPoint
            ? new Point(
                place.Left + (wanted.X!.Value / CaptionCanvas.Width * place.Width),
                place.Top + (wanted.Y!.Value / CaptionCanvas.Height * place.Height))
            : new Point(
                place.Left + (place.Width * wanted.Column switch { 0 => SideMargin, 1 => 0.5, _ => 1 - SideMargin }),
                place.Top + (place.Height * wanted.Row switch { 0 => 1 - EdgeMargin, 1 => 0.5, _ => EdgeMargin }));
        var corner = new Point(_anchor.X - (text.MaxTextWidth * wanted.Column / 2), _anchor.Y - (text.Height * (2 - wanted.Row) / 2));
        if (text.BuildGeometry(corner) is { } letters)
        {
            _caption = letters.Bounds.Inflate(size * 0.2);
            context.DrawGeometry(null, new Pen(Brushes.Black, size * 0.2, lineJoin: PenLineJoin.Round), letters);
            context.DrawGeometry(Brushes.White, null, letters);
        }
    }

    private void SendSize()
    {
        if (IsActive && Bounds is { Width: > 0, Height: > 0 } && TopLevel.GetTopLevel(this) is { } window)
        {
            Player?.SetViewSize((int)(Bounds.Width * window.RenderScaling), (int)(Bounds.Height * window.RenderScaling));
        }
    }

    private void ShowFrame()
    {
        if (!IsActive)
        {
            return;
        }

        if (Player?.Frame is not { } frame)
        {
            _picture?.Dispose();
            _picture = null;
            InvalidateVisual();
            return;
        }

        var size = new PixelSize(frame.Width, frame.Height);
        if (_picture?.PixelSize != size)
        {
            _picture?.Dispose();
            _picture = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using (var target = _picture.Lock())
        {
            var row = frame.Width * 4;
            for (var y = 0; y < frame.Height; y++)
            {
                Marshal.Copy(frame.Pixels, y * row, target.Address + (y * target.RowBytes), row);
            }
        }

        InvalidateVisual();
    }

    /// <param name="Anchor">Точка, к которой текст был прижат.</param>
    /// <param name="Box">Где текст был на экране.</param>
    private sealed record CaptionDrag(Point Start, Point Anchor, Rect Box, int Zone, bool IsMoving);
}

/// <summary>Куда перетащили текст.</summary>
/// <param name="Point">Точное место.</param>
/// <param name="Zone">Ближайшее из девяти мест, для форматов без точных.</param>
/// <param name="IsFirst">Перетаскивание только началось.</param>
public sealed record CaptionMove(SubtitlePlace Point, int Zone, bool IsFirst);
