// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.Core.Montages;

namespace UMC.App.Views;

/// <summary>Дорожка монтажа: куски с кадрами и звуком, указатель, перестановка и края мышью.</summary>
public sealed class TimelineView : TimelineBase
{
    private const double ClipTop = 34;
    private const double HeaderHeight = 24;
    private const double FrameHeight = 54;

    // Место под прокруткой.
    private const double BottomSpace = 16;

    private static readonly IBrush LiftedVeil = Brush.Parse("#80000000");
    private static readonly IPen KeyPen = new Pen(Brush.Parse("#b0ffffff"), 1, new DashStyle([3, 3], 0));

    private Press? _press;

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

    protected override bool IsHeld => _press is not null;

    private double ClipHeight => Bounds.Height - ClipTop - BottomSpace;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Find("Bg"), new Rect(Bounds.Size));
        if (Model is not { HasClips: true, IsExtended: false } model || Bounds.Width <= 0)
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Model is not { HasClips: true, IsExtended: false } model)
        {
            return;
        }

        var point = e.GetPosition(this);
        var (clip, part) = Hit(point);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed)
        {
            // Меню то же, что и у многих дорожек: пункты собирает модель.
            e.Handled = true;
            Focus();
            if (part is Part.Clip or Part.Start or Part.End)
            {
                model.Select(clip);
            }

            ShowMenu(model, part is Part.Clip or Part.Start or Part.End, isMark: false);
            return;
        }

        if (!buttons.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        e.Handled = true;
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
        if (Model is not { HasClips: true, IsExtended: false } model)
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
        if (_press is not { } press || Model is not { } model)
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
            Model?.EndDrag();
            InvalidateVisual();
        }
    }

    /// <summary>Где кусок на экране. Переход делится между соседями поровну.</summary>
    private Rect PlaceOf(int index)
    {
        var (montage, timeline) = (Model!.Shown, Model.Timeline);
        var start = montage.StartOf(index);
        var from = timeline.X((start + (montage.Overlap(index - 1) / 2)).TotalSeconds);
        var to = timeline.X((start + montage.Clips[index].Length - (montage.Overlap(index) / 2)).TotalSeconds);
        return new Rect(from, ClipTop, Math.Max(4, to - from - 2), ClipHeight);
    }

    /// <summary>Место, где два куска видны вместе; null, если перехода нет.</summary>
    private Rect? JointOf(int index)
    {
        var (montage, timeline) = (Model!.Shown, Model.Timeline);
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
        if (Model is not { HasClips: true, IsExtended: false } model || point.Y < RulerHeight || point.Y > ClipTop + ClipHeight)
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
            var start = model.Shown.StartOf(index).TotalSeconds;
            var top = place.Top + HeaderHeight;
            DrawFrames(context, model, clip, start, new Rect(place.Left, top, place.Width, FrameHeight));
            DrawSound(context, model, clip, start, new Rect(place.Left, top + FrameHeight, place.Width, Math.Max(0, place.Bottom - top - FrameHeight)));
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

    /// <summary>Пунктиром отмечает места, с которых можно начать кусок без потерь.</summary>
    private void DrawKeyframes(DrawingContext context, MontageViewModel model, MontageClip clip, int index, Rect place)
    {
        var start = model.Shown.StartOf(index).TotalSeconds;
        var from = TimeAt(model, clip, start, Math.Max(0, place.Left));
        var to = TimeAt(model, clip, start, Math.Min(Bounds.Width, place.Right));
        var times = model.Files.KeyframesBetween(clip.Source, from, to);
        if (times.Count > (Math.Min(Bounds.Width, place.Right) - Math.Max(0, place.Left)) / 9)
        {
            // Слишком часто: пунктир закрыл бы кадры.
            return;
        }

        foreach (var time in times)
        {
            var x = Math.Round(model.Timeline.X(start + ((time - clip.Start.TotalSeconds) / clip.Speed))) + 0.5;
            context.DrawLine(KeyPen, new Point(x, place.Top + HeaderHeight), new Point(x, place.Bottom));
        }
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
}
