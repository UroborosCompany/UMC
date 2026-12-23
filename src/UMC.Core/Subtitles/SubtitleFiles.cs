// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Nikse.SubtitleEdit.Core.Common;
using Nikse.SubtitleEdit.Core.SubtitleFormats;

namespace UMC.Core.Subtitles;

public enum SubtitleError
{
    /// <summary>Ни один формат не подошёл.</summary>
    Unknown,

    /// <summary>Субтитры хранятся картинками: чтобы получить текст, их нужно распознавать.</summary>
    Pictures,

    /// <summary>Для субтитров файл слишком велик.</summary>
    TooLarge,
}

public sealed class SubtitleException(SubtitleError error) : Exception(error.ToString())
{
    public SubtitleError Error { get; } = error;
}

/// <summary>Открытый файл субтитров.</summary>
/// <param name="FormatName">Как называется формат файла.</param>
/// <param name="CanSaveSame">Можно ли сохранить в том же формате. Если нет, содержимое уже переведено в SubRip.</param>
/// <param name="Encoding">null у двоичных форматов.</param>
/// <param name="UnreadLines">Сколько строк файла разобрать не удалось.</param>
/// <param name="NeedsFrameRate">Время записано кадрами, а частоты в файле нет: взята обычная для кино.</param>
public sealed record SubtitleFile(
    string Path,
    SubtitleContent Content,
    string FormatName,
    bool CanSaveSame,
    TextEncoding? Encoding,
    int UnreadLines,
    bool NeedsFrameRate);

/// <summary>Читает и записывает файлы субтитров.</summary>
public static partial class SubtitleFiles
{
    // Самые длинные субтитры занимают несколько мегабайт.
    private const long MaxSize = 50_000_000;

    /// <param name="encoding">null — определить самостоятельно.</param>
    /// <param name="frameRate">Частота кадров видео для форматов, где время записано кадрами.</param>
    /// <exception cref="SubtitleException">Это не субтитры, или прочитать их нельзя.</exception>
    /// <exception cref="IOException">Файл не открылся.</exception>
    public static SubtitleFile Read(string path, TextEncoding? encoding = null, double? frameRate = null)
    {
        if (new FileInfo(path).Length > MaxSize)
        {
            throw new SubtitleException(SubtitleError.TooLarge);
        }

        var data = File.ReadAllBytes(path);
        if (IsPictures(data))
        {
            throw new SubtitleException(SubtitleError.Pictures);
        }

        encoding ??= TextEncoding.Detect(data);
        var lines = encoding.Decode(data).SplitToLines();

        // Первая строка MicroDVD бывает не субтитром, а частотой кадров: {1}{1}25.000.
        if (lines.FindIndex(l => l.Length > 0) is >= 0 and var first && FrameRateLine().Match(lines[first]) is { Success: true } match)
        {
            frameRate ??= double.Parse(match.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            lines.RemoveAt(first);
        }

        lock (SubtitleContent.Libse)
        {
            Configuration.Settings.General.CurrentFrameRate = frameRate ?? SubtitleContent.DefaultFrameRate;
            var (subtitle, format, isText) = lines.Exists(l => l.Contains('\0'))
                ? (null, null, false)
                : Parse(path, lines, SubtitleFormat.AllSubtitleFormats, isText: true);
            if (subtitle is null)
            {
                (subtitle, format, isText) = Parse(path, lines, SubtitleFormat.GetTextOtherFormats(), isText: true);
            }

            if (subtitle is null)
            {
                (subtitle, format, isText) = Parse(path, lines, SubtitleFormat.GetBinaryFormats(false), isText: false);
            }

            if (subtitle is null || format is null)
            {
                throw new SubtitleException(SubtitleError.Unknown);
            }

            // TTML и подобные называют частоту внутри файла, и libse её запоминает.
            var current = Configuration.Settings.General.CurrentFrameRate;
            frameRate ??= format.DeclaredFrameRate ?? (current == SubtitleContent.DefaultFrameRate ? null : current);
            var kind = SubtitleKind.Of(format);
            if (kind is null)
            {
                format.RemoveNativeFormatting(subtitle, SubtitleKind.SubRip.Format);
                subtitle.Header = subtitle.Footer = null;
            }

            var content = new SubtitleContent(
                kind ?? SubtitleKind.SubRip,
                [.. subtitle.Paragraphs.Select(SubtitleLine.From)],
                frameRate)
            {
                Header = subtitle.Header,
                Footer = subtitle.Footer,
            };
            return new SubtitleFile(
                path,
                content,
                kind?.Name ?? format.Name,
                kind is not null,
                isText ? encoding : null,
                format.ErrorCount,
                format.IsFrameBased && frameRate is null);
        }
    }

    /// <summary>В какой кодировке сохранится файл: XML, JSON и WebVTT бывают только в UTF-8.</summary>
    public static TextEncoding EncodingFor(SubtitleKind kind, TextEncoding wanted) =>
        kind == SubtitleKind.WebVtt || kind.Format is TimedText10 ||
        kind.Extension.ToLowerInvariant() is ".xml" or ".json" or ".dfxp" or ".itt" or ".fcpxml" or ".ttml"
            ? TextEncoding.Utf8
            : wanted;

    /// <summary>Записывает файл целиком или не трогает прежний.</summary>
    public static void Write(string path, string text, TextEncoding encoding)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        var temporary = System.IO.Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                if (encoding.HasBom)
                {
                    file.Write(encoding.Encoding.GetPreamble());
                }

                file.Write(encoding.Encoding.GetBytes(text.ReplaceLineEndings()));
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static (Subtitle?, SubtitleFormat?, bool IsText) Parse(
        string path,
        List<string> lines,
        IEnumerable<SubtitleFormat> formats,
        bool isText)
    {
        foreach (var format in formats)
        {
            try
            {
                if (!SubtitleKind.Fresh(format).IsMine(lines, path))
                {
                    continue;
                }

                var subtitle = new Subtitle();
                var parser = SubtitleKind.Fresh(format);
                parser.LoadSubtitle(subtitle, lines, path);
                if (subtitle.Paragraphs.Count > 0)
                {
                    return (subtitle, parser, isText);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Чужой файл: разбор может споткнуться о что угодно, пробуем следующий формат.
            }
        }

        return (null, null, isText);
    }

    /// <summary>Blu-ray PGS начинается с «PG», VobSub — это поток MPEG, а его список — текст «# VobSub».</summary>
    private static bool IsPictures(ReadOnlySpan<byte> data) =>
        data.StartsWith("PG"u8) && data.Length > 13 && data[10] is >= 0x14 and <= 0x17 or 0x80 ||
        data.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0xBA]) ||
        data.StartsWith("# VobSub"u8);

    [GeneratedRegex(@"^\{[01]\}\{[01]\}(\d{2,3}(?:[.,]\d+)?)\s*$")]
    private static partial Regex FrameRateLine();
}
