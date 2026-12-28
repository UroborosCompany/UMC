// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.Core.Montages;

namespace UMC.App.Views;

/// <summary>Дорожки расширенного режима: видео, звук, текст и метки. Куски ставят на место и подрезают мышью.</summary>
public sealed class TracksView : TimelineBase
{
    private const double HeaderHeight = 17;
    private const double Gap = 3;

    // Место под прокруткой.
    private const double BottomSpace = 14;

    // С какого расстояния куски липнут, точек.
    private const double Reach = 8;

    private static readonly IBrush TextFill = Brush.Parse("#3a2f18");
    private static readonly IBrush TextEdge = Brush.Parse("#e8b04a");
    private static readonly IBrush Light = Brush.Parse("#edf1ef");
    private static readonly IBrush Dark = Brush.Parse("#171a19");

    private Press? _press;
    private Ghost? _ghost;

    private enum Part
    {
        /// <summary>Линейка: мышь ведёт указатель.</summary>
        Time,
        Empty,
        Body,
        Start,
        End,
        Transition,
        Mark,
    }

    /// <summary>Что под мышью.</summary>
    /// <param name="Row">Номер дорожки.</param>
    /// <param name="Index">Номер куска главной дорожки.</param>
    /// <param name="Item">Номер куска другой дорожки.</param>
    private sealed record Found(Part Part, int Row = 0, int Index = 0, int? Item = null, TimeSpan Mark = default);

    private sealed record Press(Point Point, Found What, double Grab)
    {
        public bool HasMoved { get; set; }
    }

    /// <summary>Куда встанет то, что тянут.</summary>
    /// <param name="Row">Номер дорожки или <see cref="MontageViewModel.NewRow"/>.</param>
    /// <param name="Snap">Место, к которому прилип край.</param>
    /// <param name="Before">Перед каким куском главной дорожки встанет, если они раздвигаются.</param>
    private sealed record Ghost(int Row, double At, double Length, string Name, double? Snap, int? Before);

    protected override bool IsHeld => _press is not null;

    private double RowsTop => RulerHeight + (Model?.Timeline.MarkLane ?? 0);

    /// <summary>Номер куска главной дорожки под точкой; null — не кусок.</summary>
    public int? ClipUnder(Point point)
    {
        if (Model is not { HasClips: true } || point.Y < RowsTop)
        {
            return null;
        }

        var what = Hit(point);
        return what.Item is null && what.Part is Part.Body or Part.Start or Part.End ? what.Index : null;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Find("Bg"), new Rect(Bounds.Size));
        if (Model is not { HasClips: true, IsExtended: true } model || Bounds.Width <= 0)
        {
            return;
        }

        model.Files.ForgetWanted();
        DrawRuler(context, model.Timeline);
        using (context.PushClip(new Rect(0, RowsTop, Bounds.Width, Math.Max(0, Bounds.Height - RowsTop - BottomSpace))))
        {
            foreach (var row in model.Rows)
            {
                DrawRow(context, model, row);
            }

            DrawGhost(context, model);
        }

        foreach (var mark in model.Shown.Marks)
        {
            DrawMark(context, model, mark);
        }

        DrawPointer(context, model.Timeline.X(model.Player.Position));
        if (_press is { HasMoved: true, What.Part: Part.Start or Part.End } press && PlaceOf(press.What) is { } place)
        {
            DrawEdgeTime(context, model, press.What.Part == Part.Start, place);
        }
    }

    /// <summary>Файл из списка тянут над дорожками.</summary>
    public void DragFile(BinFile file, Point point)
    {
        if (Model is not { } model || !new Rect(Bounds.Size).Contains(point))
        {
            DropGhost();
            return;
        }

        var length = file.Media.Duration?.TotalSeconds ?? 1;
        ShowGhost(TargetFor(point, file.HasVideo ? LayerKind.Video : LayerKind.Audio, canAdd: true), model.Timeline.At(point.X), length, file.Name, point.X);
    }

    /// <summary>Файл из списка отпустили.</summary>
    public void DropFile(BinFile file)
    {
        if (_ghost is { } ghost)
        {
            DropGhost();
            Model?.Put(file.Media, ghost.Row, ghost.Before is null ? ghost.At : BeforeTime(ghost.Before.Value));
        }
    }

    /// <summary>На какую дорожку и на какое место попадут файлы, брошенные в эту точку.</summary>
    public (int Row, double At) PlaceAt(Point point) =>
        (RowAt(point.Y)?.Id ?? MontageViewModel.NewRow, Math.Max(0, Model!.Timeline.At(point.X)));

    protected override void UseSize(Size size)
    {
        base.UseSize(size);
        if (Model is { } model && IsVisible)
        {
            model.Timeline.Height = Math.Max(0, size.Height - RowsTop - BottomSpace);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        var before = Model;
        base.OnDataContextChanged(e);
        if (Model is { } model && model != before)
        {
            model.Timeline.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(TimelineViewModel.MarkLane))
                {
                    UseSize(Bounds.Size);
                }
            };
        }
    }

    protected override bool Scroll(double steps, KeyModifiers keys)
    {
        if (Model is not { Timeline: { IsCut: true } timeline } || keys.HasFlag(KeyModifiers.Shift))
        {
            return false;
        }

        timeline.Top -= steps * 30;
        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Model is not { HasClips: true } model)
        {
            return;
        }

        Focus();
        var point = e.GetPosition(this);
        var what = Hit(point);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed)
        {
            e.Handled = true;
            Choose(model, what);
            ShowMenu(model, what.Part is Part.Body or Part.Start or Part.End, what.Part == Part.Mark);
            return;
        }

        if (!buttons.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        Choose(model, what);
        _press = new Press(point, what, PlaceOf(what) is { } place ? model.Timeline.At(point.X) - model.Timeline.At(place.Left) : 0);
        if (what.Part == Part.Time)
        {
            model.Seek(model.Timeline.At(point.X));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Model is not { HasClips: true } model)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_press is not { } press)
        {
            var under = Hit(point);
            Cursor = under.Part switch { Part.Start or Part.End => Edge, Part.Body or Part.Transition or Part.Mark => Grab, _ => null };
            ToolTip.SetTip(this, under.Part switch
            {
                Part.Mark => model.Shown.Marks.FirstOrDefault(m => m.At == under.Mark)?.Note is { Length: > 0 } note ? note : null,
                Part.Body => NoteOf(model, under) is { Length: > 0 } note ? note : null,
                _ => null,
            });
            return;
        }

        var (what, timeline) = (press.What, model.Timeline);
        if (what.Part == Part.Time)
        {
            model.Seek(timeline.At(point.X));
            return;
        }

        if (!press.HasMoved)
        {
            if (Math.Abs(point.X - press.Point.X) < DragDistance && Math.Abs(point.Y - press.Point.Y) < DragDistance * 2)
            {
                return;
            }

            if (what.Part is Part.Start or Part.End or Part.Body && model.IsLockedRow(what.Row))
            {
                model.StartLocked();
                _press = null;
                return;
            }

            press.HasMoved = true;
            if (what.Part is Part.Start or Part.End)
            {
                if (what.Item is { } id)
                {
                    model.StartItemDrag(id);
                }
                else
                {
                    model.StartDrag(what.Index);
                }
            }
        }

        if (what.Part is Part.Start or Part.End)
        {
            DragEdge(model, press, point);
        }
        else if (what.Part == Part.Body)
        {
            var (kind, length, name) = what.Item is { } id && model.Shown.Find(id) is { } item
                ? (model.Shown.LayerOf(id)!.Kind, item.Length.TotalSeconds, NameOf(item))
                : (LayerKind.Video, model.Shown.Clips[what.Index].Length.TotalSeconds, Path.GetFileName(model.Shown.Clips[what.Index].Source.Path));
            var row = TargetFor(point, kind, canAdd: point.Y > RowsTop + timeline.Rows - timeline.Top, what.Row);
            ShowGhost(row, timeline.At(point.X) - press.Grab, length, name, point.X, what);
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
        var what = press.What;
        if (what.Part is Part.Start or Part.End)
        {
            if (press.HasMoved)
            {
                model.EndDrag();
            }
        }
        else if (_ghost is { } ghost)
        {
            DropGhost();
            if (ghost.Row == 0 && what.Item is null && ghost.Before is { } to)
            {
                // Кусок сначала вынимают, поэтому места правее него сдвигаются.
                model.Move(what.Index, to > what.Index ? to - 1 : to);
            }
            else
            {
                model.MoveTo(ghost.Row, ghost.Before is { } before ? BeforeTime(before) : ghost.At);
            }
        }
        else if (what.Part == Part.Transition)
        {
            model.OpenTransition(what.Index);
        }
        else if (what.Part == Part.Mark)
        {
            model.Seek(what.Mark.TotalSeconds);
        }
        else if (what.Part is Part.Body or Part.Empty)
        {
            model.Seek(model.Timeline.At(press.Point.X));
            // На куске с эффектами сразу показываем, что на него наложено.
            if (what.Item is null && model.ClipEffectsAt(what.Index) > 0)
            {
                model.OpenEffects();
            }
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
            DropGhost();
        }
    }

    /// <summary>Что написать в подсказке над куском: заметка и наложенные эффекты.</summary>
    private static string? NoteOf(MontageViewModel model, Found what)
    {
        var clip = what.Item is { } id ? model.Shown.Find(id)?.Clip : model.Shown.Clips.ElementAtOrDefault(what.Index);
        if (clip is null)
        {
            return null;
        }

        var effects = clip.EffectStack.Items.Where(item => item.IsEnabled).Select(item => model.EffectNameOf(item.Kind)).ToList();
        var list = effects.Count == 0 ? Strings.MontageFxNone : string.Join(", ", effects);
        var about = Texts.Fill(Strings.MontageFxOnClip, list);
        return clip.Note.Length == 0 ? about : clip.Note + "\n" + about;
    }

    private static string NameOf(LayerItem item) => item.Text is { } text ? text.Text.ReplaceLineEndings(" ") : Path.GetFileName(item.Clip!.Source.Path);

    private void Choose(MontageViewModel model, Found what)
    {
        if (what.Part == Part.Mark)
        {
            model.SelectMark(what.Mark);
        }
        else if (what.Item is { } id)
        {
            model.SelectItem(id);
        }
        else if (what.Part is Part.Body or Part.Start or Part.End)
        {
            model.Select(what.Index);
        }
        else if (what.Part == Part.Empty)
        {
            model.Unselect();
        }
    }

    private void DragEdge(MontageViewModel model, Press press, Point point)
    {
        var (what, timeline) = (press.What, model.Timeline);
        var isStart = what.Part == Part.Start;
        var by = (point.X - press.Point.X) / timeline.PixelsPerSecond;
        var edge = model.EdgeBefore(isStart);
        // Если остальное сдвигается следом, начало куска на экране стоит на месте, и липнуть ему не к чему.
        if (!(isStart && what.Item is null && model.IsRipple)
            && model.Near(edge + by, Reach / timeline.PixelsPerSecond, what.Item, what.Item is null ? what.Index : null) is { } near)
        {
            by = near - edge;
        }

        var length = model.Shown.MainLength;
        model.Drag(isStart, by);
        if (isStart && what.Item is null && model.IsRipple)
        {
            // Правый край куска остаётся на месте, а левый идёт за мышью.
            timeline.Start += (model.Shown.MainLength - length).TotalSeconds;
        }
    }

    /// <param name="what">Кусок, который тянут; null, если это файл из списка.</param>
    private void ShowGhost(int row, double at, double length, string name, double x, Found? what = null)
    {
        var model = Model!;
        var timeline = model.Timeline;
        if (row == 0 && model.IsRipple)
        {
            var montage = model.Shown;
            var before = Enumerable.Range(0, montage.Clips.Count).Count(i => (montage.StartOf(i) + (montage.Clips[i].Length / 2)).TotalSeconds < timeline.At(x));
            _ghost = new Ghost(row, Math.Max(0, at), length, name, null, before);
            InvalidateVisual();
            return;
        }

        at = Math.Max(0, at);
        double? snap = null;
        var reach = Reach / timeline.PixelsPerSecond;
        var clip = what is { Item: null } ? what.Index : (int?)null;
        var (left, right) = (model.Near(at, reach, what?.Item, clip), model.Near(at + length, reach, what?.Item, clip));
        if (left is { } l && (right is not { } r || Math.Abs(l - at) <= Math.Abs(r - at - length)))
        {
            (at, snap) = (l, l);
        }
        else if (right is { } end && end >= length)
        {
            (at, snap) = (end - length, end);
        }

        _ghost = new Ghost(row, at, length, name, snap, null);
        InvalidateVisual();
    }

    public void DropGhost()
    {
        _ghost = null;
        InvalidateVisual();
    }

    private double BeforeTime(int index)
    {
        var montage = Model!.Shown;
        return (index < montage.Clips.Count ? montage.StartOf(index) : montage.MainLength).TotalSeconds;
    }

    private LayerRow? RowAt(double y) => y < RowsTop ? null
        : Model!.Rows.FirstOrDefault(r => y - RowsTop + Model.Timeline.Top >= r.Top && y - RowsTop + Model.Timeline.Top < r.Top + r.Height);

    /// <summary>Дорожка под мышью, если кусок на неё годится.</summary>
    /// <param name="stay">Дорожка, на которой он остаётся, если нет.</param>
    private int TargetFor(Point point, LayerKind kind, bool canAdd, int stay = MontageViewModel.NewRow) =>
        RowAt(point.Y) is { } row && row.Kind == kind ? row.Id : canAdd ? MontageViewModel.NewRow : stay;

    private double TopOf(int row) => RowsTop - Model!.Timeline.Top + (Model.Rows.FirstOrDefault(r => r.Id == row)?.Top ?? Model.Timeline.Rows);

    private Rect PlaceIn(LayerRow row, double from, double to)
    {
        var left = Model!.Timeline.X(from);
        return new Rect(left, TopOf(row.Id) + Gap, Math.Max(4, Model.Timeline.X(to) - left - 1), row.Height - (2 * Gap));
    }

    /// <summary>Где кусок главной дорожки на экране. Переход делится между соседями поровну.</summary>
    private Rect PlaceOf(LayerRow row, int index)
    {
        var montage = Model!.Shown;
        var start = montage.StartOf(index);
        return PlaceIn(
            row,
            (start + (montage.Overlap(index - 1) / 2)).TotalSeconds,
            (start + montage.Clips[index].Length - (montage.Overlap(index) / 2)).TotalSeconds);
    }

    private Rect? PlaceOf(Found what)
    {
        if (Model!.Rows.FirstOrDefault(r => r.Id == what.Row) is not { } row || what.Part is Part.Time or Part.Empty or Part.Mark)
        {
            return null;
        }

        return what.Item is { } id ? Model.Shown.Find(id) is { } item ? PlaceIn(row, item.At.TotalSeconds, item.End.TotalSeconds) : null
            : what.Index < Model.Shown.Clips.Count ? PlaceOf(row, what.Index) : null;
    }

    private Rect? JointOf(LayerRow row, int index)
    {
        if (Model!.Shown.Overlap(index) is var overlap && overlap <= TimeSpan.Zero)
        {
            return null;
        }

        var place = PlaceOf(row, index);
        var width = Math.Max(20, overlap.TotalSeconds * Model.Timeline.PixelsPerSecond);
        return new Rect(place.Right + 0.5 - (width / 2), place.Center.Y - 6, width, 20);
    }

    private Rect MarkPlace(MontageViewModel model, MontageMark mark, out FormattedText text)
    {
        text = Format(mark.Note.Length > 0 ? mark.Note.ReplaceLineEndings(" ") : Strings.MontageMark, Dark, FontWeight.SemiBold);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        // Соседняя метка не должна закрыть подпись.
        var next = model.Shown.Marks.Where(m => m.At > mark.At).Select(m => m.At).DefaultIfEmpty(TimeSpan.FromDays(9)).Min();
        var room = (next - mark.At).TotalSeconds * model.Timeline.PixelsPerSecond;
        text.MaxTextWidth = Math.Clamp(room - 18, 1, 220);
        return new Rect(Math.Round(model.Timeline.X(mark.At.TotalSeconds)), RulerHeight + 1, Math.Max(9, Math.Min(text.Width + 14, room - 2)), 19);
    }

    private Found Hit(Point point)
    {
        if (Model is not { HasClips: true } model || point.Y < RulerHeight)
        {
            return new Found(Part.Time);
        }

        if (point.Y < RowsTop)
        {
            var mark = model.Shown.Marks.LastOrDefault(m => MarkPlace(model, m, out _).Contains(point));
            return mark is null ? new Found(Part.Time) : new Found(Part.Mark, Mark: mark.At);
        }

        if (RowAt(point.Y) is not { } row)
        {
            return new Found(Part.Empty);
        }

        if (!row.IsMain)
        {
            foreach (var item in model.Shown.Layers.FirstOrDefault(l => l.Id == row.Id)?.Items ?? [])
            {
                if (Side(PlaceIn(row, item.At.TotalSeconds, item.End.TotalSeconds), point.X) is { } side)
                {
                    return new Found(side, row.Id, Item: item.Id);
                }
            }

            return new Found(Part.Empty, row.Id);
        }

        var count = model.Shown.Clips.Count;
        for (var i = 0; i < count - 1; i++)
        {
            if (JointOf(row, i)?.Contains(point) == true)
            {
                return new Found(Part.Transition, Index: i);
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (Side(PlaceOf(row, i), point.X) is { } side)
            {
                return new Found(side, Index: i);
            }
        }

        return new Found(Part.Empty);

        static Part? Side(Rect place, double x)
        {
            if (x < place.Left - 1 || x > place.Right + 1)
            {
                return null;
            }

            // У короткого куска края уже, чтобы его можно было взять и за середину.
            var handle = Math.Min(HandleWidth, place.Width / 4);
            return x < place.Left + handle ? Part.Start : x > place.Right - handle ? Part.End : Part.Body;
        }
    }

    private void DrawRow(DrawingContext context, MontageViewModel model, LayerRow row)
    {
        var top = TopOf(row.Id);
        context.FillRectangle(Find("Line"), new Rect(0, top + row.Height - 1, Bounds.Width, 1));
        using var _ = context.PushOpacity(row.IsOff ? 0.4 : 1);
        if (!row.IsMain)
        {
            foreach (var item in model.Shown.Layers.FirstOrDefault(l => l.Id == row.Id)?.Items ?? [])
            {
                var place = PlaceIn(row, item.At.TotalSeconds, item.End.TotalSeconds);
                if (place.Right > 0 && place.Left < Bounds.Width)
                {
                    var isSelected = model.Item?.Id == item.Id && model.Mark is null;
                    if (item.Text is not null)
                    {
                        DrawText(context, item, place, isSelected);
                    }
                    else
                    {
                        DrawClip(context, model, item.Clip!, item.At.TotalSeconds, place, isSelected, row.Kind == LayerKind.Video, IsLifted(item.Id, 0));
                    }
                }
            }

            return;
        }

        var montage = model.Shown;
        for (var i = 0; i < montage.Clips.Count; i++)
        {
            var place = PlaceOf(row, i);
            if (place.Right > 0 && place.Left < Bounds.Width)
            {
                var isSelected = i == model.Selected && model.Item is null && model.Mark is null;
                DrawClip(context, model, montage.Clips[i], montage.StartOf(i).TotalSeconds, place, isSelected, hasPicture: true, IsLifted(null, i));
                if (model.DraggedEffect is not null && model.EffectDropClip == i)
                {
                    // Сюда встанет эффект, если отпустить мышь.
                    context.DrawRectangle(null, new Pen(Find("SelBar"), 3), new RoundedRect(place, 4));
                }
            }
        }

        for (var i = 0; i < montage.Clips.Count - 1; i++)
        {
            if (JointOf(row, i) is { } joint && joint.Right > 0 && joint.Left < Bounds.Width)
            {
                DrawTransition(context, joint);
            }
        }

        bool IsLifted(int? item, int index) => _ghost is not null && _press is { What: var what } && what.Item == item && what.Index == index;
    }

    private void DrawClip(DrawingContext context, MontageViewModel model, MontageClip clip, double start, Rect place, bool isSelected, bool hasPicture, bool isLifted)
    {
        var border = new RoundedRect(place, 4);
        using (context.PushClip(border))
        {
            context.FillRectangle(Find("Panel"), place);
            context.FillRectangle(Find(isSelected ? "Sel" : "Head"), place.WithHeight(HeaderHeight));
            DrawHeader(context, clip, place, isSelected);
            var top = place.Top + HeaderHeight;
            var frames = hasPicture ? 25 : 0;
            if (hasPicture)
            {
                DrawFrames(context, model, clip, start, new Rect(place.Left, top, place.Width, frames));
            }

            DrawSound(context, model, clip, start, new Rect(place.Left, top + frames, place.Width, Math.Max(0, place.Bottom - top - frames)));
            if (isSelected)
            {
                DrawHandles(context, place, isSelected);
            }

            if (isLifted)
            {
                context.FillRectangle(Brush.Parse("#80000000"), place);
            }
        }

        DrawBorder(context, border, isSelected, Find("Edge"));
    }

    private void DrawHeader(DrawingContext context, MontageClip clip, Rect place, bool isSelected)
    {
        var left = Math.Max(0, place.Left) + (isSelected ? 15 : 7);
        var right = Math.Min(Bounds.Width, place.Right) - (isSelected ? 15 : 7);
        if (right - left < 16)
        {
            return;
        }

        if (clip.Note.Length > 0)
        {
            var note = Format(clip.Note.ReplaceLineEndings(" "), Dark, FontWeight.SemiBold);
            Fit(note, right - left - 10);
            var box = new Rect(left - 3, place.Top + 1, note.Width + 10, HeaderHeight - 2);
            context.DrawRectangle(Brush.Parse("#" + clip.NoteColor), null, new RoundedRect(box, 3));
            context.DrawText(note, new Point(left + 2, place.Top));
            left = box.Right + 6;
        }

        var count = clip.EffectStack.Items.Count(item => item.IsEnabled);
        if (count > 0)
        {
            // Сколько эффектов наложено на кусок — видно прямо на дорожке.
            var badge = Format($"{Strings.MontageFxChip} {count}", Dark, FontWeight.SemiBold);
            var box = new Rect(right - badge.Width - 8, place.Top + 2, badge.Width + 8, HeaderHeight - 4);
            if (box.Left > left + 6)
            {
                context.DrawRectangle(Find("Acc"), null, new RoundedRect(box, 3));
                context.DrawText(badge, new Point(box.Left + 4, place.Top + 1));
                right = box.Left - 6;
            }
        }

        if (right - left > 30)
        {
            var speed = clip.Speed == 1 ? "" : $"  {clip.Speed.ToString("0.##", CultureInfo.CurrentCulture)}×";
            var name = Format(Path.GetFileName(clip.Source.Path) + speed, Find("Text"), FontWeight.SemiBold);
            Fit(name, right - left);
            context.DrawText(name, new Point(left, place.Top));
        }
    }

    private void DrawText(DrawingContext context, LayerItem item, Rect place, bool isSelected)
    {
        var border = new RoundedRect(place, 4);
        context.DrawRectangle(TextFill, null, border);
        using (context.PushClip(border))
        {
            if (isSelected)
            {
                DrawHandles(context, place, isSelected);
            }

            var left = Math.Max(0, place.Left) + (isSelected ? 15 : 8);
            var right = Math.Min(Bounds.Width, place.Right) - (isSelected ? 15 : 8);
            if (right - left > 8)
            {
                var text = Format(NameOf(item), Light, FontWeight.SemiBold);
                Fit(text, right - left);
                context.DrawText(text, new Point(left, place.Center.Y - (text.Height / 2)));
            }
        }

        DrawBorder(context, border, isSelected, TextEdge);
    }

    private void DrawBorder(DrawingContext context, RoundedRect border, bool isSelected, IBrush edge)
    {
        var inside = isSelected ? 1 : 0.5;
        context.DrawRectangle(null, new Pen(isSelected ? Find("Acc") : edge, isSelected ? 2 : 1), border.Deflate(inside, inside));
    }

    private void DrawMark(DrawingContext context, MontageViewModel model, MontageMark mark)
    {
        var place = MarkPlace(model, mark, out var text);
        if (place.Right < 0 || place.Left > Bounds.Width)
        {
            return;
        }

        var brush = Brush.Parse("#" + mark.Color);
        using (context.PushOpacity(0.55))
        {
            context.FillRectangle(brush, new Rect(place.Left, place.Bottom, 1, Math.Max(0, Bounds.Height - place.Bottom - BottomSpace)));
        }

        var isSelected = model.Mark?.At == mark.At;
        context.DrawRectangle(brush, isSelected ? new Pen(Find("Text"), 2) : null, new RoundedRect(place, 0, 4, 4, 4));
        if (place.Width > 20)
        {
            context.DrawText(text, new Point(place.Left + 7, place.Top + 1));
        }
    }

    private void DrawGhost(DrawingContext context, MontageViewModel model)
    {
        if (_ghost is not { } ghost)
        {
            return;
        }

        var row = model.Rows.FirstOrDefault(r => r.Id == ghost.Row);
        var (left, right) = (model.Timeline.X(ghost.At), model.Timeline.X(ghost.At + ghost.Length));
        // Новой дорожки ещё нет, поэтому показываем её внизу.
        var top = row is null ? Math.Min(TopOf(MontageViewModel.NewRow), Bounds.Height - BottomSpace - 28) : TopOf(row.Id);
        var place = new Rect(left, top + Gap, Math.Max(6, right - left), (row?.Height ?? 28) - (2 * Gap));
        context.DrawRectangle(new SolidColorBrush(Colors.White, 0.16), new Pen(Find("Warn"), 1.5, DashStyle.Dash), new RoundedRect(place, 4));
        var name = Format(ghost.Name, Light, FontWeight.SemiBold);
        Fit(name, Math.Max(40, place.Width - 12));
        context.DrawText(name, new Point(Math.Max(4, place.Left + 8), place.Top + 1));
        if (ghost.Before is { } before)
        {
            context.FillRectangle(Find("Warn"), new Rect(model.Timeline.X(BeforeTime(before)) - 2, top, 3, row!.Height));
        }
        else if (ghost.Snap is { } snap)
        {
            context.FillRectangle(Find("Warn"), new Rect(Math.Round(model.Timeline.X(snap)) - 0.5, RowsTop, 1, Bounds.Height));
        }
    }

    private void DrawEdgeTime(DrawingContext context, MontageViewModel model, bool isStart, Rect place)
    {
        var time = model.Clip is { } clip ? isStart ? clip.Start : clip.End
            : model.Item is { } item ? isStart ? item.At : item.End : TimeSpan.Zero;
        var text = Format($"{(isStart ? Strings.MontageStart : Strings.MontageEnd)} {Texts.Position(time)}", Find("Text"), FontWeight.SemiBold);
        var x = Math.Clamp(isStart ? place.Left : place.Right - text.Width - 16, 4, Math.Max(4, Bounds.Width - text.Width - 20));
        var y = place.Bottom + 30 < Bounds.Height ? place.Bottom + 4 : place.Top - 26;
        var box = new Rect(x, y, text.Width + 16, 22);
        context.DrawRectangle(Find("Head"), new Pen(Find("Edge"), 1), new RoundedRect(box, 4));
        context.DrawText(text, new Point(box.Left + 8, box.Top + 3));
    }

    private static void Fit(FormattedText text, double width)
    {
        text.MaxTextWidth = Math.Max(1, width);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
    }
}
