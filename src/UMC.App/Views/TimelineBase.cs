// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using UMC.App.Resources;
using UMC.App.Controls;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.Views;

/// <summary>Общее у простой дорожки и у многих: линейка, кадры, звук, указатель, колесо мыши.</summary>
public abstract class TimelineBase : Control
{
    protected const double RulerHeight = 26;
    protected const double HandleWidth = 11;

    // Дальше этого мышь уже тянет, а не нажимает.
    protected const double DragDistance = 5;

    // Через сколько секунд подписывать время.
    private static readonly double[] Steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];
    private static readonly IBrush FrameBack = Brushes.Black;
    private static readonly IBrush TransitionVeil = Brush.Parse("#a0000000");
    private static readonly IBrush TransitionMark = Brush.Parse("#5fd6a0");

    private readonly MenuFlyout _menu = new();

    protected TimelineBase()
    {
        Focusable = true;
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        PropertyChanged += (_, e) =>
        {
            // Дорожек две, а ширина в модели одна: её задаёт та, что видна.
            if (e.Property == IsVisibleProperty && IsVisible)
            {
                UseSize(Bounds.Size);
            }
        };
    }

    protected static Cursor Edge { get; } = new(StandardCursorType.SizeWestEast);
    protected static Cursor Grab { get; } = new(StandardCursorType.Hand);

    protected MontageViewModel? Model { get; private set; }

    /// <summary>Мышь что-то держит: колесо пока не работает.</summary>
    protected abstract bool IsHeld { get; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MontageViewModel model && model != Model)
        {
            Model = model;
            UseSize(Bounds.Size);
            model.Timeline.Changed += InvalidateVisual;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UseSize(e.NewSize);
    }

    protected virtual void UseSize(Size size)
    {
        if (Model is { } model && IsVisible && size.Width > 0)
        {
            model.Timeline.Width = size.Width;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Model is not { HasClips: true, Timeline: var timeline } || IsHeld)
        {
            return;
        }

        e.Handled = true;
        var steps = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            timeline.ZoomAt(timeline.At(e.GetPosition(this).X), timeline.Zoom + (steps * 6));
        }
        else if (!Scroll(steps, e.KeyModifiers))
        {
            timeline.Start -= steps * timeline.Seen * 0.12;
        }
    }

    /// <summary>Прокручивает сами дорожки, если не помещаются по высоте.</summary>
    protected virtual bool Scroll(double steps, KeyModifiers keys) => false;

    protected void DrawRuler(DrawingContext context, TimelineViewModel timeline)
    {
        context.FillRectangle(Find("Line"), new Rect(0, RulerHeight - 1, Bounds.Width, 1));
        var step = Array.Find(Steps, s => s * timeline.PixelsPerSecond > 74) is var found && found > 0 ? found : 7200;
        var (tick, text) = (Find("Edge"), Find("Dim"));
        for (var i = (long)Math.Max(0, Math.Ceiling(timeline.At(-60) / step)); i * step <= timeline.Length + 0.001; i++)
        {
            var x = Math.Round(timeline.X(i * step));
            if (x > Bounds.Width)
            {
                break;
            }

            context.FillRectangle(tick, new Rect(x, 6, 1, RulerHeight - 7));
            var time = TimeSpan.FromSeconds(i * step);
            var fraction = step < 1 ? $"{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{time.Milliseconds / 100}" : "";
            context.DrawText(Format(Texts.Clock(time) + fraction, text), new Point(x + 6, 5));
        }
    }

    protected void DrawFrames(DrawingContext context, MontageViewModel model, MontageClip clip, double start, Rect strip)
    {
        context.FillRectangle(FrameBack, strip);
        var width = strip.Height * 16 / 9;
        var step = width / model.Timeline.PixelsPerSecond * clip.Speed;
        var first = Math.Max(0, (int)Math.Floor(-strip.Left / width));
        using var _ = context.PushClip(strip);
        for (var n = first; strip.Left + (n * width) < Math.Min(strip.Right, Bounds.Width); n++)
        {
            var cell = new Rect(strip.Left + (n * width), strip.Top, width, strip.Height);
            var time = Math.Clamp(TimeAt(model, clip, start, Math.Min(cell.Center.X, strip.Right)), clip.Start.TotalSeconds, clip.End.TotalSeconds);
            if (model.Files.Frame(clip.Source, time, step) is not { } frame)
            {
                continue;
            }

            // Вертикальное видео не растягиваем: вокруг него чёрные поля.
            var scale = Math.Min(cell.Width / frame.Size.Width, cell.Height / frame.Size.Height);
            var size = frame.Size * scale;
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
            {
                context.DrawImage(frame, cell.CenterRect(new Rect(size)));
            }
        }
    }

    protected void DrawSound(DrawingContext context, MontageViewModel model, MontageClip clip, double start, Rect place)
    {
        var (top, height) = (place.Top, place.Height);
        if (height < 8 || model.Files.Sound(clip.Source) is not { } sound)
        {
            return;
        }

        var middle = top + (height / 2);
        var loudness = Math.Max(0.02, sound.Loudness);
        var volume = clip.Effects.Volume / 100.0;
        var lines = new StreamGeometry();
        using (var path = lines.Open())
        {
            for (var x = Math.Max(0, Math.Floor(place.Left)); x < Math.Min(Bounds.Width, place.Right); x += 2)
            {
                var from = TimeAt(model, clip, start, x);
                var (high, low) = sound.Between(from, from + (2 / model.Timeline.PixelsPerSecond * clip.Speed));
                var half = Math.Min(1, Math.Max(high, low) / loudness * volume) * height * 0.43;
                path.BeginFigure(new Point(x + 0.5, middle - Math.Max(0.5, half)), false);
                path.LineTo(new Point(x + 0.5, middle + Math.Max(0.5, half)));
                path.EndFigure(false);
            }
        }

        using var _ = context.PushOpacity(0.75);
        context.DrawGeometry(null, new Pen(Find("Acc"), 1.3), lines);
    }

    protected void DrawHandles(DrawingContext context, Rect place, bool isSelected)
    {
        var width = Math.Min(HandleWidth, place.Width / 4);
        var mark = Find(isSelected ? "Win" : "Dim");
        foreach (var x in (double[])[place.Left, place.Right - width])
        {
            if (isSelected)
            {
                context.FillRectangle(Find("Acc"), new Rect(x, place.Top, width, place.Height));
            }

            if (width > 6)
            {
                context.FillRectangle(mark, new Rect(x + (width / 2) - 1, place.Top + (place.Height / 2) - 14, 2, 28), 1);
            }
        }
    }

    protected void DrawTransition(DrawingContext context, Rect place)
    {
        var brush = TransitionMark;
        context.DrawRectangle(TransitionVeil, new Pen(brush, 1.5), new RoundedRect(place, 4));
        var (middle, y) = (place.Center.X, place.Center.Y);
        var bow = new StreamGeometry();
        using (var path = bow.Open())
        {
            // Два треугольника вершинами друг к другу: обычный знак перехода.
            path.BeginFigure(new Point(middle - 7, y - 6), true);
            path.LineTo(new Point(middle, y));
            path.LineTo(new Point(middle - 7, y + 6));
            path.EndFigure(true);
            path.BeginFigure(new Point(middle + 7, y - 6), true);
            path.LineTo(new Point(middle, y));
            path.LineTo(new Point(middle + 7, y + 6));
            path.EndFigure(true);
        }

        context.DrawGeometry(brush, null, bow);
    }

    protected void DrawPointer(DrawingContext context, double x)
    {
        if (x < -8 || x > Bounds.Width + 8)
        {
            return;
        }

        var brush = Find("Text");
        x = Math.Round(x);
        context.FillRectangle(brush, new Rect(x - 1, 4, 2, Bounds.Height - 4));
        context.DrawRectangle(brush, null, new RoundedRect(new Rect(x - 7, 3, 14, 13), 3, 3, 7, 7));
    }

    /// <summary>Какая секунда исходного файла в этом месте экрана.</summary>
    protected static double TimeAt(MontageViewModel model, MontageClip clip, double start, double x) =>
        clip.Start.TotalSeconds + ((model.Timeline.At(x) - start) * clip.Speed);

    protected IBrush Find(string name) => this.FindResource(ActualThemeVariant, name) as IBrush ?? Brushes.Gray;

    protected static FormattedText Format(string text, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), 12, brush);
    /// <summary>
    /// Меню по правой кнопке — как в Kdenlive: значки слева, клавиши справа, группы через черту.
    /// Список строк собирает модель, здесь они превращаются в пункты.
    /// </summary>
    protected void ShowMenu(MontageViewModel model, bool isClip, bool isMark)
    {
        _menu.Items.Clear();
        foreach (var row in model.ClipMenu(isClip, isMark))
        {
            _menu.Items.Add(Row(row));
        }

        _menu.ShowAt(this, showAtPointer: true);
    }

    private static Control Row(MenuRow row)
    {
        if (row.Kind == MenuRowKind.Separator)
        {
            return new Separator();
        }

        var item = new MenuItem
        {
            Header = row.Hint is { } hint ? WithHint(row.Header, hint) : row.Header,
            Command = row.Command,
            CommandParameter = row.Parameter,
            IsEnabled = row.IsOn,
            InputGesture = row.Keys is { } keys ? KeyGesture.Parse(keys) : null,
            Icon = row.Icon is { } icon ? Glyph(icon) : null,
            ToggleType = row.Kind == MenuRowKind.Toggle ? MenuItemToggleType.CheckBox : MenuItemToggleType.None,
            IsChecked = row.IsChecked,
        };
        foreach (var child in row.Items ?? [])
        {
            item.Items.Add(Row(child));
        }

        return item;
    }

    /// <summary>Название и пояснение под ним, как «звук уйдёт на дорожку A1» в макете.</summary>
    private static StackPanel WithHint(string header, string hint) => new()
    {
        Children =
        {
            new TextBlock { Text = header },
            new TextBlock { Text = hint, Classes = { "small" }, FontSize = 11.5 },
        },
    };

    private static Icon Glyph(IconKind kind) => new() { Kind = kind, Width = 16, Height = 16 };
}
