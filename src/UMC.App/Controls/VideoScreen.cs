// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Threading;
using UMC.App.ViewModels;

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

    // Плеер перезапускает FFmpeg под новый размер, поэтому ждём, пока границу панели перестанут двигать.
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private WriteableBitmap? _picture;

    static VideoScreen() => AffectsRender<VideoScreen>(CaptionProperty);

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

    private static void DrawCaption(DrawingContext context, Rect place, string caption)
    {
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
            TextAlignment = TextAlignment.Center,
            MaxTextWidth = place.Width * 0.9,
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

        // «{\an8}» — строка у верхнего края.
        var margin = place.Height * 0.06;
        var top = caption.Contains(@"\an8", StringComparison.Ordinal) ? place.Top + margin : place.Bottom - margin - text.Height;
        if (text.BuildGeometry(new Point(place.Left + (place.Width * 0.05), top)) is { } letters)
        {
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
}
