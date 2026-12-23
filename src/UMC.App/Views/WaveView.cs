// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.Core.Media;

namespace UMC.App.Views;

/// <summary>Звуковая волна со строками субтитров. Время строк меняется мышью.</summary>
/// <remarks>Цвета одинаковы в обеих темах, как у экрана видео.</remarks>
public sealed class WaveView : Control
{
    // Дальше этого мышь уже тянет, а не нажимает.
    private const double DragDistance = 4;

    // Уже этого строка только закрашена: когда виден весь фильм, её краёв не разглядеть и не взять мышью.
    private const double NarrowLine = 10;

    private static readonly IBrush Back = Brush.Parse("#040605");
    private static readonly IBrush LineBack = Brush.Parse("#1d2120");
    private static readonly IBrush SelectedBack = Brush.Parse("#1b2447");
    private static readonly IBrush RangeBack = Brush.Parse("#2bffffff");
    private static readonly IBrush Tick = Brush.Parse("#c9d2cd");
    private static readonly IBrush NoteText = Brush.Parse("#a8b3ad");
    private static readonly IBrush StartEdge = Brush.Parse("#27b04a");
    private static readonly IBrush EndEdge = Brush.Parse("#d8372c");
    private static readonly IBrush Here = Brush.Parse("#6ff0e0");
    // Через сколько секунд подписывать время.
    private static readonly int[] Steps = [1, 2, 5, 10, 30, 60, 120, 300, 600, 1800, 3600];
    private static readonly Cursor Beam = new(StandardCursorType.Ibeam);
    private static readonly Cursor Edge = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Grab = new(StandardCursorType.Hand);

    private WriteableBitmap? _sound;
    private object? _soundKey;
    private Press? _press;

    public WaveView()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Beam;
    }

    /// <param name="Line">Номер строки под мышью; null — свободное место.</param>
    private sealed record Press(double X, double Seconds, int? Line, LinePart Part)
    {
        public bool HasMoved { get; set; }

        /// <summary>Начало строки до перетаскивания.</summary>
        public double LineStart { get; init; }
    }

    private SubtitlesViewModel? Model => DataContext as SubtitlesViewModel;

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        context.FillRectangle(Back, new Rect(Bounds.Size));
        if (Model is not { } model || width <= 0)
        {
            return;
        }

        var wave = model.Wave;
        var visible = model.Rows
            .Select(r => (Row: r, From: wave.X(r.Line.Start.TotalSeconds), To: wave.X(r.Line.End.TotalSeconds)))
            .Where(r => r.To > 0 && r.From < width)
            .ToList();
        foreach (var (row, from, to) in visible)
        {
            context.FillRectangle(row == model.Selected ? SelectedBack : LineBack, new Rect(from, 0, Math.Max(1, to - from), height));
        }

        if (wave.Range is { } range)
        {
            context.FillRectangle(RangeBack, new Rect(wave.X(range.From), 0, (range.To - range.From) * wave.PixelsPerSecond, height));
        }

        DrawSound(context, model);
        DrawTicks(context, wave, height);
        foreach (var (row, from, to) in visible)
        {
            if (to - from < NarrowLine)
            {
                continue;
            }

            context.FillRectangle(StartEdge, new Rect(Math.Round(from), 0, 1, height));
            context.FillRectangle(EndEdge, new Rect(Math.Round(to) - 1, 0, 1, height));
            var left = Math.Max(0, from);
            if (to - left > 12)
            {
                using var _ = context.PushClip(new Rect(left, 0, to - left - 3, height));
                var text = Format(row.Line.PlainText.Replace('\n', ' '), Brushes.White);
                if (text.BuildGeometry(new Point(left + 5, 3)) is { } letters)
                {
                    context.DrawGeometry(null, new Pen(Brushes.Black, 2.5, lineJoin: PenLineJoin.Round), letters);
                }

                context.DrawText(text, new Point(left + 5, 3));
            }
        }

        var here = Math.Round(wave.X(model.Player.Position));
        if (here >= 0 && here <= width)
        {
            context.FillRectangle(Here, new Rect(here, 0, 1.5, height));
        }

        if ((model.Rows.Count == 0 && wave.Range is null && model.Player.HasMedia ? Strings.WaveEmpty : wave.Note) is { } note)
        {
            context.DrawText(Format(note, NoteText), new Point(12, model.Rows.Count == 0 ? 8 : 24));
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is { } model)
        {
            model.Wave.Width = Bounds.Width;
            model.Wave.Changed += InvalidateVisual;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (Model is { } model)
        {
            model.Wave.Width = e.NewSize.Width;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Model is not { } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        e.Handled = true;
        var x = e.GetPosition(this).X;
        var (line, part) = Hit(x);
        if (e.ClickCount == 2 && line is { } wanted)
        {
            model.Select(wanted);
            model.EditTextCommand.Execute(null);
            _press = null;
            return;
        }

        _press = new Press(x, model.Wave.At(x), line, part) { LineStart = line is { } i ? model.Rows[i].Line.Start.TotalSeconds : 0 };
        if (line is { } edge && part != LinePart.Whole)
        {
            model.Select(edge, seek: false);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Model is not { } model)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        if (_press is not { } press)
        {
            var (line, part) = Hit(x);
            Cursor = line is null ? Beam : part == LinePart.Whole ? Grab : Edge;
            return;
        }

        if (!press.HasMoved)
        {
            if (Math.Abs(x - press.X) < DragDistance)
            {
                return;
            }

            press.HasMoved = true;
            if (press.Line is { } line)
            {
                model.StartDrag(line);
            }
        }

        var seconds = Math.Clamp(model.Wave.At(x), 0, model.Player.Length);
        if (press.Line is null)
        {
            model.Wave.Range = (Math.Min(press.Seconds, seconds), Math.Max(press.Seconds, seconds));
        }
        else
        {
            model.Drag(press.Part, press.Part == LinePart.Whole ? press.LineStart + model.Wave.At(x) - press.Seconds : seconds);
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
        if (!press.HasMoved)
        {
            model.Wave.Range = null;
            if (press.Line is null || press.Part == LinePart.Whole)
            {
                if (press.Line is { } line)
                {
                    model.Select(line, seek: false);
                }

                model.Player.Seek(press.Seconds);
            }
        }
        else if (press.Line is null)
        {
            // Дрогнувшая рука — не выделение.
            if (model.Wave.Range is { } range && range.To - range.From < 0.15)
            {
                model.Wave.Range = null;
            }
            else
            {
                model.SayRangeSet();
            }
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _press = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Model is not { } model)
        {
            return;
        }

        e.Handled = true;
        var steps = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            model.Wave.ZoomAt(model.Wave.At(e.GetPosition(this).X), steps);
        }
        else
        {
            model.Wave.Start -= steps * model.Wave.Seen * 0.12;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var by = e.Key switch
        {
            Key.Left => -0.1,
            Key.Right => 0.1,
            _ => 0,
        };
        if (by != 0 && Model is { } model && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            model.Player.Seek(model.Player.Position + (e.KeyModifiers == KeyModifiers.Shift ? by * 10 : by));
            model.Wave.Show(model.Player.Position, model.Player.Position);
            e.Handled = true;
        }
    }

    private static FormattedText Format(string text, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, brush);

    /// <summary>Что под мышью. Края выбранной строки важнее соседних.</summary>
    private (int? Line, LinePart Part) Hit(double x)
    {
        (int? Line, LinePart Part) best = (null, LinePart.Whole);
        if (Model is not { } model)
        {
            return best;
        }

        for (var i = 0; i < model.Rows.Count; i++)
        {
            var row = model.Rows[i];
            var from = model.Wave.X(row.Line.Start.TotalSeconds);
            var to = model.Wave.X(row.Line.End.TotalSeconds);
            if (to - from < NarrowLine)
            {
                continue;
            }

            var isSelected = row == model.Selected;
            var near = isSelected ? 7 : 5;
            var part = Math.Abs(x - from) < near && Math.Abs(x - from) <= Math.Abs(x - to) ? LinePart.Start
                : Math.Abs(x - to) < near ? LinePart.End
                : x > from && x < to ? LinePart.Whole
                : (LinePart?)null;
            if (part is { } found && (best.Line is null || (isSelected && found != LinePart.Whole)))
            {
                best = (i, found);
            }
        }

        return best;
    }

    private static void DrawTicks(DrawingContext context, WaveViewModel wave, double height)
    {
        // Подписи не должны слипаться: между ними не меньше 80 точек.
        var step = Steps.FirstOrDefault(s => s * wave.PixelsPerSecond >= 80, Steps[^1]);
        var full = step <= 5 ? 1 : step;
        for (var half = (int)Math.Ceiling(wave.Start * 2 / full); half * full / 2.0 < wave.Start + wave.Seen; half++)
        {
            var isFull = half % 2 == 0;
            var x = Math.Round(wave.X(half * full / 2.0));
            var length = isFull ? 9 : 4;
            context.FillRectangle(Tick, new Rect(x, height - length, 1, length));
            var seconds = half / 2 * full;
            if (isFull && seconds % step == 0)
            {
                var label = seconds < 60 ? seconds.ToString(CultureInfo.InvariantCulture) : Texts.Clock(TimeSpan.FromSeconds(seconds));
                context.DrawText(Format(label, Brushes.White), new Point(x + 4, height - 17));
            }
        }
    }

    /// <summary>Рисует звук. Картинка строится заново, только если изменилось то, что на ней видно.</summary>
    private void DrawSound(DrawingContext context, SubtitlesViewModel model)
    {
        var wave = model.Wave;
        if (wave.Sound is not { } sound)
        {
            return;
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = new PixelSize((int)Math.Ceiling(Bounds.Width * scale), (int)Math.Ceiling(Bounds.Height * scale));
        var line = model.Selected?.Line;
        var key = (sound, sound.Count, wave.Start, wave.PixelsPerSecond, wave.ScaleY, size, line?.Start, line?.End);
        if (_sound?.PixelSize != size)
        {
            _sound?.Dispose();
            _sound = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _soundKey = null;
        }

        if (!key.Equals(_soundKey))
        {
            _soundKey = key;
            var pixels = Paint(wave, sound, size, scale, line?.Start.TotalSeconds ?? -1, line?.End.TotalSeconds ?? -1);
            using var target = _sound.Lock();
            for (var y = 0; y < size.Height; y++)
            {
                Marshal.Copy(pixels, y * size.Width, target.Address + (y * target.RowBytes), size.Width);
            }
        }

        context.DrawImage(_sound, new Rect(0, 0, size.Width / scale, size.Height / scale));
    }

    private static int[] Paint(WaveViewModel wave, Waveform sound, PixelSize size, double scale, double lineStart, double lineEnd)
    {
        var pixels = new int[size.Width * size.Height];
        var middle = (int)(size.Height * 0.48);
        var loudness = sound.Loudness;
        var full = size.Height * 0.5 * 0.92 * wave.ScaleY / Math.Max(0.05, loudness);
        // Громче этого — вероятно, речь: её рисуем оранжевым, а тихую середину зелёным.
        var loud = 0.2 * loudness;
        var core = Math.Min(0.15 * full * loudness, size.Height * 0.16);
        var step = 1 / (wave.PixelsPerSecond * scale);
        for (var x = 0; x < size.Width; x++)
        {
            var time = wave.Start + (x * step);
            var (high, low) = sound.Between(time, time + step);
            var up = Math.Min(middle, (int)Math.Round(high * full));
            var down = Math.Min(size.Height - middle - 1, (int)Math.Round(low * full));
            var isLoud = high > loud || low > loud;
            var isSelected = time >= lineStart && time < lineEnd;
            for (var y = -up; y <= down && up + down > 0; y++)
            {
                var isCore = Math.Abs(y) <= core;
                if (!isCore && !isLoud)
                {
                    continue;
                }

                pixels[((middle + y) * size.Width) + x] = (isCore, isSelected) switch
                {
                    (true, true) => unchecked((int)0xff3f7fd6),
                    (true, false) => unchecked((int)0xff157a2e),
                    (false, true) => unchecked((int)0xffd9a55e),
                    // От середины к краям оранжевый светлеет.
                    _ => Mix(Math.Min(1, Math.Abs(y) / (size.Height * 0.48))),
                };
            }
        }

        return pixels;

        static int Mix(double share)
        {
            var red = (int)(0xb4 + ((0xf7 - 0xb4) * share));
            var green = (int)(0x73 + ((0xa9 - 0x73) * share));
            var blue = (int)(0x0c + ((0x1b - 0x0c) * share));
            return unchecked((int)0xff000000) | (red << 16) | (green << 8) | blue;
        }
    }
}
