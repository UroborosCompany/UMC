// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using UMC.Core.Subtitles;

namespace UMC.App.Controls;

/// <summary>
/// Миниатюра стиля: настоящий кадр видео с образцом текста в этом стиле.
/// Рисуется тем же пером, что и плеер, поэтому миниатюра не врёт.
/// </summary>
public sealed class StyleTile : Control
{
    public static readonly StyledProperty<Bitmap?> FrameProperty =
        AvaloniaProperty.Register<StyleTile, Bitmap?>(nameof(Frame));

    public static readonly StyledProperty<string> SampleProperty =
        AvaloniaProperty.Register<StyleTile, string>(nameof(Sample), "Туман сегодня не рассеется.");

    public static readonly StyledProperty<AssStyle?> StyleProperty =
        AvaloniaProperty.Register<StyleTile, AssStyle?>(nameof(Style));

    static StyleTile() => AffectsRender<StyleTile>(FrameProperty, SampleProperty, StyleProperty);

    public Bitmap? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    /// <summary>Что написать на кадре.</summary>
    public string Sample
    {
        get => GetValue(SampleProperty);
        set => SetValue(SampleProperty, value);
    }

    public AssStyle? Style
    {
        get => GetValue(StyleProperty);
        set => SetValue(StyleProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, box);
        var place = box;
        if (Frame is { } frame && frame.Size.Width > 0 && frame.Size.Height > 0)
        {
            var scale = Math.Min(box.Width / frame.Size.Width, box.Height / frame.Size.Height);
            place = box.CenterRect(new Rect(frame.Size * scale));
            context.DrawImage(frame, place);
        }

        if (Style is { } style && place.Width > 0)
        {
            // На маленькой миниатюре те же размеры, но буквы не мельче читаемых.
            CaptionPen.Draw(context, place, Sample, style, new Size(AssWriter.Width, AssWriter.Height), minSize: 11);
        }
    }
}
