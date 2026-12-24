// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.Views;

/// <summary>Дорожка монтажа: куски с кадрами и звуком, указатель, перестановка и края мышью.</summary>
public sealed class TimelineView : Control
{
    private const double RulerHeight = 26;
    private const double ClipTop = 34;
    private const double HeaderHeight = 24;
    private const double FrameHeight = 54;
    private const double FrameWidth = 96;
    private const double HandleWidth = 11;

    // Место под прокруткой.
    private const double BottomSpace = 16;

    // Дальше этого мышь уже тянет, а не нажимает.
    private const double DragDistance = 5;

    // Через сколько секунд подписывать время.
    private static readonly double[] Steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];
    private static readonly IBrush FrameBack = Brushes.Black;
    private static readonly IBrush LiftedVeil = Brush.Parse("#80000000");
    private static readonly IBrush TransitionVeil = Brush.Parse("#a0000000");
    private static readonly IBrush TransitionMark = Brush.Parse("#5fd6a0");
    private static readonly IPen KeyPen = new Pen(Brush.Parse("#b0ffffff"), 1, new DashStyle([3, 3], 0));
    private static readonly Cursor Edge = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Grab = new(StandardCursorType.Hand);

    private MontageViewModel? _model;
    private Press? _press;

    public TimelineView()
    {
        Focusable = true;
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    private enum Part
    {
        /// <summary>Линейка или свободное место: мышь ведёт указатель.</summary>
        Time,
        Clip,
        Start,
        End,
        Transition,
    }

    private sealed record Press(double X, int Clip, Part Part, double Start)
    {
        public bool HasMoved { get; set; }

        /// <summary>Перед каким куском встанет тот, что тянут.</summary>
        public int? To { get; set; }
    }

    private double ClipHeight => Bounds.Height - ClipTop - BottomSpace;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Find("Bg"), new Rect(Bounds.Size));
        if (_model is not { HasClips: true } model || Bounds.Width <= 0)
        {
            return;
        }

        model.Files.ForgetWanted();
        DrawRuler(context, model.Timeline);
        var montage = model.Shown;
        for (var i = 0; i < montage.Clips.Count; i++)
        {
            var place = PlaceOf(i);
            if (place.Right > 0 && place.Left < Bounds.Width)
            {
                DrawClip(context, model, i, place);
            }
        }

        for (var i = 0; i < montage.Clips.Count - 1; i++)
        {
            if (JointOf(i) is { } joint && joint.Right > 0 && joint.Left < Bounds.Width)
            {
                DrawTransition(context, joint);
            }
        }

        if (_press?.To is { } to)
        {
            var x = to < montage.Clips.Count ? PlaceOf(to).Left : PlaceOf(to - 1).Right;
            context.FillRectangle(Find("Warn"), new Rect(x - 1.5, ClipTop - 4, 3, ClipHeight + 8));
        }

        DrawPointer(context, model.Timeline.X(model.Player.Position));
        if (_press is { HasMoved: true, Part: Part.Start or Part.End } press)
        {
            DrawEdgeTime(context, model, press);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MontageViewModel model && model != _model)
        {
            _model = model;
            model.Timeline.Width = Bounds.Width;
            model.Timeline.Changed += InvalidateVisual;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_model is { } model)
        {
            model.Timeline.Width = e.NewSize.Width;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_model is not { HasClips: true } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        e.Handled = true;
        var point = e.GetPosition(this);
        var (clip, part) = Hit(point);
        _press = new Press(point.X, clip, part, model.Timeline.Start);
        switch (part)
        {
            case Part.Time:
                model.Seek(model.Timeline.At(point.X));
                break;
            case Part.Start or Part.End:
                model.Select(clip);
                break;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_model is not { HasClips: true } model)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_press is not { } press)
        {
            Cursor = Hit(point).Part switch { Part.Start or Part.End => Edge, Part.Clip or Part.Transition => Grab, _ => null };
            return;
        }

        if (press.Part == Part.Time)
        {
            model.Seek(model.Timeline.At(point.X));
            return;
        }

        if (!press.HasMoved)
        {
            if (Math.Abs(point.X - press.X) < DragDistance)
            {
                return;
            }

            press.HasMoved = true;
            if (press.Part is Part.Start or Part.End)
            {
                model.StartDrag(press.Clip);
            }
        }

        if (press.Part is Part.Start or Part.End)
        {
            var by = (point.X - press.X) / model.Timeline.PixelsPerSecond;
            var before = model.Clip!;
            var length = model.Shown.Length;
            model.Drag(press.Part == Part.Start, by);
            if (press.Part == Part.Start && model.Clip != before)
            {
                // Правый край куска остаётся на месте, а левый идёт за мышью.
                model.Timeline.Start += (model.Shown.Length - length).TotalSeconds;
            }
        }
        else if (press.Part == Part.Clip)
        {
            var clips = model.Shown.Clips.Count;
            press.To = Enumerable.Range(0, clips).Count(i => PlaceOf(i).Center.X < point.X);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_press is not { } press || _model is not { } model)
        {
            return;
        }

        _press = null;
        if (press.Part is Part.Start or Part.End)
        {
            model.EndDrag();
        }
        else if (press.To is { } to)
        {
            // Кусок сначала вынимают, поэтому места правее него сдвигаются.
            model.Move(press.Clip, to > press.Clip ? to - 1 : to);
        }
        else if (press.Part == Part.Transition)
        {
            model.OpenTransition(press.Clip);
        }
        else if (press.Part == Part.Clip)
        {
            model.Seek(model.Timeline.At(press.X));
        }

        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_press is not null)
        {
            _press = null;
            _model?.EndDrag();
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_model is not { HasClips: true, Timeline: var timeline } || _press is not null)
        {
            return;
        }

        e.Handled = true;
        var steps = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            timeline.ZoomAt(timeline.At(e.GetPosition(this).X), timeline.Zoom + (steps * 6));
        }
        else
        {
            timeline.Start -= steps * timeline.Seen * 0.12;
        }
    }

    /// <summary>Где кусок на экране. Переход делится между соседями поровну.</summary>
    private Rect PlaceOf(int index)
    {
        var (montage, timeline) = (_model!.Shown, _model.Timeline);
        var start = montage.StartOf(index);
        var from = timeline.X((start + (montage.Overlap(index - 1) / 2)).TotalSeconds);
        var to = timeline.X((start + montage.Clips[index].Length - (montage.Overlap(index) / 2)).TotalSeconds);
        return new Rect(from, ClipTop, Math.Max(4, to - from - 2), ClipHeight);
    }

    /// <summary>Место, где два куска видны вместе; null, если перехода нет.</summary>
    private Rect? JointOf(int index)
    {
        var (montage, timeline) = (_model!.Shown, _model.Timeline);
        if (montage.Overlap(index) is var overlap && overlap <= TimeSpan.Zero)
        {
            return null;
        }

        var middle = PlaceOf(index).Right + 1;
        var width = Math.Max(22, overlap.TotalSeconds * timeline.PixelsPerSecond);
        return new Rect(middle - (width / 2), ClipTop + HeaderHeight + 14, width, 26);
    }

    private (int Clip, Part Part) Hit(Point point)
    {
        if (_model is not { HasClips: true } model || point.Y < RulerHeight || point.Y > ClipTop + ClipHeight)
        {
            return (0, Part.Time);
        }

        var count = model.Shown.Clips.Count;
        for (var i = 0; i < count - 1; i++)
        {
            if (JointOf(i)?.Contains(point) == true)
            {
                return (i, Part.Transition);
            }
        }

        for (var i = 0; i < count; i++)
        {
            var place = PlaceOf(i);
            if (point.X < place.Left - 1 || point.X > place.Right + 1)
            {
                continue;
            }

            // У короткого куска края уже, чтобы его можно было взять и за середину.
            var handle = Math.Min(HandleWidth, place.Width / 4);
            return (i, point.X < place.Left + handle ? Part.Start : point.X > place.Right - handle ? Part.End : Part.Clip);
        }

        return (0, Part.Time);
    }

    private void DrawRuler(DrawingContext context, TimelineViewModel timeline)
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

    private void DrawClip(DrawingContext context, MontageViewModel model, int index, Rect place)
    {
        var clip = model.Shown.Clips[index];
        var isSelected = index == model.Selected;
        var border = new RoundedRect(place, 4);
        using (context.PushClip(border))
        {
            context.FillRectangle(Find("Panel"), place);
            context.FillRectangle(Find(isSelected ? "Sel" : "Head"), place.WithHeight(HeaderHeight));
            DrawHeader(context, clip, index, place, isSelected);
            DrawFrames(context, model, clip, index, place);
            DrawSound(context, model, clip, index, place);
            if (model.IsCopied)
            {
                DrawKeyframes(context, model, clip, index, place);
            }

            DrawHandles(context, place, isSelected);
            if (_press is { To: not null } press && press.Clip == index)
            {
                context.FillRectangle(LiftedVeil, place);
            }
        }

        context.DrawRectangle(null, new Pen(Find(isSelected ? "Acc" : "Edge"), isSelected ? 2 : 1), border.Deflate(isSelected ? 1 : 0.5, isSelected ? 1 : 0.5));
    }

    private void DrawHeader(DrawingContext context, MontageClip clip, int index, Rect place, bool isSelected)
    {
        var left = Math.Max(0, place.Left) + 14;
        var right = Math.Min(Bounds.Width, place.Right) - 14;
        if (right - left < 24)
        {
            return;
        }

        var foreground = Find("Text");
        var length = Texts.Clock(clip.Length)
            + (clip.Speed == 1 ? "" : $"  {clip.Speed.ToString("0.##", CultureInfo.CurrentCulture)}×");
        if (right - left > 120)
        {
            var time = Format(length, isSelected ? foreground : Find("Dim"));
            context.DrawText(time, new Point(right - time.Width, place.Top + 4));
            right -= time.Width + 10;
        }

        var name = Format($"{index + 1}. {Path.GetFileName(clip.Source.Path)}", foreground, FontWeight.SemiBold);
        name.MaxTextWidth = right - left;
        name.MaxLineCount = 1;
        name.Trimming = TextTrimming.CharacterEllipsis;
        context.DrawText(name, new Point(left, place.Top + 4));
    }

    private void DrawFrames(DrawingContext context, MontageViewModel model, MontageClip clip, int index, Rect place)
    {
        var strip = new Rect(place.Left, place.Top + HeaderHeight, place.Width, FrameHeight);
        context.FillRectangle(FrameBack, strip);
        var step = FrameWidth / model.Timeline.PixelsPerSecond * clip.Speed;
        var first = Math.Max(0, (int)Math.Floor(-strip.Left / FrameWidth));
        using var _ = context.PushClip(strip);
        for (var n = first; strip.Left + (n * FrameWidth) < Math.Min(strip.Right, Bounds.Width); n++)
        {
            var cell = new Rect(strip.Left + (n * FrameWidth), strip.Top, FrameWidth, FrameHeight);
            var time = Math.Clamp(TimeAt(model, clip, index, Math.Min(cell.Center.X, strip.Right)), clip.Start.TotalSeconds, clip.End.TotalSeconds);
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

    private void DrawSound(DrawingContext context, MontageViewModel model, MontageClip clip, int index, Rect place)
    {
        var top = place.Top + HeaderHeight + FrameHeight;
        var height = place.Bottom - top;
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
                var from = TimeAt(model, clip, index, x);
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

    /// <summary>Пунктиром отмечает места, с которых можно начать кусок без потерь.</summary>
    private void DrawKeyframes(DrawingContext context, MontageViewModel model, MontageClip clip, int index, Rect place)
    {
        var from = TimeAt(model, clip, index, Math.Max(0, place.Left));
        var to = TimeAt(model, clip, index, Math.Min(Bounds.Width, place.Right));
        var times = model.Files.KeyframesBetween(clip.Source, from, to);
        if (times.Count > (Math.Min(Bounds.Width, place.Right) - Math.Max(0, place.Left)) / 9)
        {
            // Слишком часто: пунктир закрыл бы кадры.
            return;
        }

        var start = model.Shown.StartOf(index).TotalSeconds;
        foreach (var time in times)
        {
            var x = Math.Round(model.Timeline.X(start + ((time - clip.Start.TotalSeconds) / clip.Speed))) + 0.5;
            context.DrawLine(KeyPen, new Point(x, place.Top + HeaderHeight), new Point(x, place.Bottom));
        }
    }

    private void DrawHandles(DrawingContext context, Rect place, bool isSelected)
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

    private void DrawTransition(DrawingContext context, Rect place)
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

    private void DrawPointer(DrawingContext context, double x)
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

    private void DrawEdgeTime(DrawingContext context, MontageViewModel model, Press press)
    {
        var isStart = press.Part == Part.Start;
        var place = PlaceOf(press.Clip);
        var clip = model.Shown.Clips[press.Clip];
        var text = Format(
            $"{(isStart ? Strings.MontageStart : Strings.MontageEnd)} {Texts.Position(isStart ? clip.Start : clip.End)}",
            Find("Text"),
            FontWeight.SemiBold);
        var x = Math.Clamp(isStart ? place.Left + 16 : place.Right - text.Width - 32, 4, Math.Max(4, Bounds.Width - text.Width - 20));
        var box = new Rect(x, place.Bottom - 34, text.Width + 16, 24);
        context.DrawRectangle(Find("Head"), new Pen(Find("Edge"), 1), new RoundedRect(box, 4));
        context.DrawText(text, new Point(box.Left + 8, box.Top + 4));
    }

    /// <summary>Какая секунда исходного файла в этом месте экрана.</summary>
    private static double TimeAt(MontageViewModel model, MontageClip clip, int index, double x) =>
        clip.Start.TotalSeconds + ((model.Timeline.At(x) - model.Shown.StartOf(index).TotalSeconds) * clip.Speed);

    private IBrush Find(string name) => this.FindResource(ActualThemeVariant, name) as IBrush ?? Brushes.Gray;

    private static FormattedText Format(string text, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), 12, brush);
}
