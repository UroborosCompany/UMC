// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text.RegularExpressions;
using Nikse.SubtitleEdit.Core.Common;
using Nikse.SubtitleEdit.Core.SubtitleFormats;

namespace UMC.Core.Subtitles;

/// <summary>Одна строка субтитров.</summary>
/// <param name="Text">Текст с разметкой того формата, в котором открыт файл.</param>
public sealed partial record SubtitleLine(TimeSpan Start, TimeSpan End, string Text)
{
    /// <summary>То, что libse знает о строке кроме времени и текста: стиль, отступы, слой.</summary>
    internal Paragraph? Origin { get; init; }

    public TimeSpan Duration => End - Start;

    /// <summary>Текст без разметки.</summary>
    public string PlainText => Tags().Replace(Text, "");

    /// <summary>Теги «&lt;i&gt;» и блоки «{\i1}». Знак «меньше» в самом тексте тегом не считается.</summary>
    [GeneratedRegex(@"</?[A-Za-z][^<>]*>|\{\\[^{}]*\}")]
    public static partial Regex Tags();

    internal static SubtitleLine From(Paragraph paragraph) => new(
        TimeSpan.FromMilliseconds(paragraph.StartTime.TotalMilliseconds),
        TimeSpan.FromMilliseconds(paragraph.EndTime.TotalMilliseconds),
        paragraph.Text.ReplaceLineEndings("\n"))
    {
        Origin = paragraph,
    };

    internal Paragraph ToParagraph()
    {
        var paragraph = Origin is null ? new Paragraph() : new Paragraph(Origin, generateNewId: false);
        paragraph.StartTime.TotalMilliseconds = Start.TotalMilliseconds;
        paragraph.EndTime.TotalMilliseconds = End.TotalMilliseconds;
        // libse ищет в тексте переводы строк своей системы: с другими форматы в Windows теряют переносы.
        paragraph.Text = Text.ReplaceLineEndings();
        return paragraph;
    }
}

/// <summary>Субтитры целиком. Не меняются: правка создаёт новые, а прежние остаются для отмены.</summary>
/// <param name="FrameRate">Частота кадров видео, если она известна.</param>
public sealed partial record SubtitleContent(SubtitleKind Kind, IReadOnlyList<SubtitleLine> Lines, double? FrameRate = null)
{
    /// <summary>Если частота кадров неизвестна.</summary>
    public const double DefaultFrameRate = 23.976;

    // libse держит частоту кадров и счётчики ошибок в общих объектах, поэтому к нему обращаемся по очереди.
    internal static readonly Lock Libse = new();

    /// <summary>Заголовок файла: стили ASS, метаданные WebVTT.</summary>
    internal string? Header { get; init; }

    internal string? Footer { get; init; }

    /// <summary>Те же субтитры в другом формате. Оформление, которого в нём нет, пропадает.</summary>
    public SubtitleContent ConvertTo(SubtitleKind kind)
    {
        if (kind == Kind)
        {
            return this;
        }

        var keepsStyles = Kind.HasAssTags && kind.HasAssTags;
        var lines = Lines.AsEnumerable();
        if (Kind.HasAssTags && !keepsStyles)
        {
            // Комментарии ASS не показываются, а рисунки в других форматах стали бы набором цифр.
            lines = lines.Where(l => l.Origin?.IsComment != true && !Drawing().IsMatch(l.Text)).OrderBy(l => l.Start);
        }

        lock (Libse)
        {
            var subtitle = ToSubtitle(lines);
            Kind.NewFormat().RemoveNativeFormatting(subtitle, kind.Format);
            return new SubtitleContent(kind, [.. subtitle.Paragraphs.Select(SubtitleLine.From)], FrameRate)
            {
                Header = keepsStyles ? subtitle.Header : null,
                Footer = keepsStyles ? subtitle.Footer : null,
            };
        }
    }

    /// <summary>Файл в виде текста.</summary>
    /// <param name="title">Название внутри файла, если в формате оно есть.</param>
    public string ToText(string title)
    {
        lock (Libse)
        {
            var rate = FrameRate ?? DefaultFrameRate;
            Configuration.Settings.General.CurrentFrameRate = rate;
            var subtitle = ToSubtitle(Lines);
            var text = Kind.NewFormat().ToText(subtitle, title).ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
            if (Kind == SubtitleKind.MicroDvd)
            {
                // Без этой строки другая программа не узнает, на какую частоту рассчитаны номера кадров.
                text = $"{{1}}{{1}}{rate.ToString("0.0##", CultureInfo.InvariantCulture)}\n{text}";
            }
            else if (Kind == SubtitleKind.Ttml && Header is null &&
                     LanguageAutoDetect.AutoDetectGoogleLanguageOrNull(subtitle) is { } language)
            {
                text = text.Replace("xml:lang=\"en\"", $"xml:lang=\"{language}\"", StringComparison.Ordinal);
            }

            return text;
        }
    }

    /// <summary>Не пропадёт ли текст: например, в Scenarist SCC нет русских букв.</summary>
    /// <param name="text">Результат <see cref="ToText"/>.</param>
    public bool IsTextKept(string text)
    {
        lock (Libse)
        {
            Configuration.Settings.General.CurrentFrameRate = FrameRate ?? DefaultFrameRate;
            var read = new Subtitle();
            Kind.NewFormat().LoadSubtitle(read, text.SplitToLines(), null);
            var was = Lines.Sum(l => l.PlainText.Count(char.IsLetterOrDigit));
            var now = read.Paragraphs.Sum(p => SubtitleLine.Tags().Replace(p.Text, "").Count(char.IsLetterOrDigit));
            return now >= was * 0.9;
        }
    }

    /// <summary>Определяет язык по словам.</summary>
    /// <returns>Код из трёх букв, как в видеофайлах; null, если язык не ясен.</returns>
    public string? DetectLanguage()
    {
        lock (Libse)
        {
            return LanguageAutoDetect.AutoDetectGoogleLanguageOrNull(ToSubtitle(Lines)) is { Length: > 0 } code
                ? CultureInfo.GetCultureInfo(code).ThreeLetterISOLanguageName
                : null;
        }
    }

    private Subtitle ToSubtitle(IEnumerable<SubtitleLine> lines)
    {
        var subtitle = new Subtitle([.. lines.Select(l => l.ToParagraph())]) { Header = Header ?? "", Footer = Footer ?? "" };
        subtitle.Renumber();
        return subtitle;
    }

    [GeneratedRegex(@"\\p[1-9]")]
    internal static partial Regex Drawing();
}
