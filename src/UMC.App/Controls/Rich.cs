// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using UMC.Core.Subtitles;

namespace UMC.App.Controls;

/// <summary>Текст с простой разметкой: **жирный**, а «→» рисуется значком, как в макете.</summary>
public static class Rich
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Text", typeof(Rich));

    /// <summary>Субтитр в одну строку: переносы видны как «↵», курсив показан курсивом, остальная разметка скрыта.</summary>
    public static readonly AttachedProperty<string?> SubtitleProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Subtitle", typeof(Rich));

    /// <summary>Что подсветить в субтитре.</summary>
    public static readonly AttachedProperty<string?> QueryProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Query", typeof(Rich));

    static Rich()
    {
        TextProperty.Changed.AddClassHandler<TextBlock>((block, _) => Fill(block, GetText(block) ?? ""));
        SubtitleProperty.Changed.AddClassHandler<TextBlock>((block, _) => FillSubtitle(block, GetSubtitle(block) ?? ""));
        QueryProperty.Changed.AddClassHandler<TextBlock>((block, _) => FillSubtitle(block, GetSubtitle(block) ?? ""));
    }

    public static string? GetQuery(TextBlock block) => block.GetValue(QueryProperty);

    public static void SetQuery(TextBlock block, string? value) => block.SetValue(QueryProperty, value);

    public static string? GetSubtitle(TextBlock block) => block.GetValue(SubtitleProperty);

    public static void SetSubtitle(TextBlock block, string? value) => block.SetValue(SubtitleProperty, value);

    public static string? GetText(TextBlock block) => block.GetValue(TextProperty);

    public static void SetText(TextBlock block, string? value) => block.SetValue(TextProperty, value);

    /// <summary>Делит субтитр на куски с курсивом и без него. Остальная разметка пропускается.</summary>
    public static IEnumerable<(int Index, string Text, bool IsItalic)> Parts(string text)
    {
        var isItalic = false;
        var start = 0;
        foreach (Match tag in SubtitleLine.Tags().Matches(text))
        {
            if (tag.Index > start)
            {
                yield return (start, text[start..tag.Index], isItalic);
            }

            start = tag.Index + tag.Length;
            isItalic = tag.Value switch
            {
                "<i>" => true,
                "</i>" => false,
                _ when tag.Value.Contains("\\i1", StringComparison.Ordinal) => true,
                _ when tag.Value.Contains("\\i0", StringComparison.Ordinal) => false,
                _ => isItalic,
            };
        }

        if (start < text.Length)
        {
            yield return (start, text[start..], isItalic);
        }
    }

    private static void FillSubtitle(TextBlock block, string text)
    {
        var inlines = new InlineCollection();
        var found = SubtitleEditing.Find(text, GetQuery(block) ?? "");
        foreach (var (index, part, isItalic) in Parts(text))
        {
            // Кусок делится ещё раз: по переносам и по найденному.
            var start = 0;
            for (var i = 1; i <= part.Length; i++)
            {
                if (i == part.Length || part[i] == '\n' || part[start] == '\n' || IsFound(index + i) != IsFound(index + start))
                {
                    inlines.Add(Piece(part[start..i], isItalic, IsFound(index + start)));
                    start = i;
                }
            }
        }

        block.Inlines = inlines;

        bool IsFound(int at) => found.Any(f => at >= f.Index && at < f.Index + f.Length);

        Run Piece(string piece, bool isItalic, bool isFound)
        {
            if (piece == "\n")
            {
                var mark = new Run(" ↵ ");
                mark.Bind(TextElement.ForegroundProperty, block.GetResourceObservable("Faint"));
                return mark;
            }

            var run = new Run(piece) { FontStyle = isItalic ? FontStyle.Italic : FontStyle.Normal };
            if (isFound)
            {
                run.Bind(TextElement.BackgroundProperty, block.GetResourceObservable("Warn"));
                run.Bind(TextElement.ForegroundProperty, block.GetResourceObservable("Bg"));
            }

            return run;
        }
    }

    private static void Fill(TextBlock block, string text)
    {
        var inlines = new InlineCollection();
        var bold = false;
        foreach (var part in text.Split("**"))
        {
            var pieces = part.Split('→');
            for (var i = 0; i < pieces.Length; i++)
            {
                if (i > 0)
                {
                    inlines.Add(new InlineUIContainer(new Icon
                    {
                        Kind = IconKind.Arrow,
                        Width = 14,
                        Height = 14,
                        StrokeWidth = 1.6,
                        Margin = new Thickness(3, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    })
                    { BaselineAlignment = BaselineAlignment.Center });
                }

                if (pieces[i].Length > 0)
                {
                    inlines.Add(new Run(pieces[i]) { FontWeight = bold ? FontWeight.SemiBold : block.FontWeight });
                }
            }

            bold = !bold;
        }

        block.Inlines = inlines;
    }
}
