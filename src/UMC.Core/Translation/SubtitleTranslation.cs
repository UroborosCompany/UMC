// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;

namespace UMC.Core.Translation;

/// <summary>Что не так с переведённой строкой.</summary>
public enum TranslationFlaw
{
    /// <summary>Модель ничего не ответила.</summary>
    Empty,

    /// <summary>Строка осталась на исходном языке.</summary>
    Unchanged,

    /// <summary>Слишком длинно для отведённого времени.</summary>
    TooLong,

    /// <summary>Заметно длиннее исходной — скорее всего, разошлось.</summary>
    Longer,
}

/// <summary>Строка, которую надо вычитать.</summary>
/// <param name="Line">Номер строки по порядку, с единицы.</param>
public sealed record TranslationNote(int Line, string Source, string Result, TranslationFlaw Flaw);

/// <summary>Правила, по которым видно, что строка не годится.</summary>
/// <param name="CharsPerSecond">Сколько знаков зритель успевает прочитать за секунду.</param>
/// <param name="CharsPerLine">Сколько знаков помещается в строке кадра.</param>
public sealed record TranslationLimits(double CharsPerSecond, int CharsPerLine)
{
    public static TranslationLimits Standard { get; } = new(20, 42);
}

/// <summary>Итог перевода: субтитры и список того, что требует вычитки.</summary>
public sealed record TranslationOutcome(SubtitleContent Content, IReadOnlyList<TranslationNote> Notes)
{
    /// <summary>Строк переведено.</summary>
    public int Lines => Content.Lines.Count;

    /// <summary>Сколько строк требует вычитки.</summary>
    public int Doubtful => Notes.Count;
}

/// <summary>Переводит субтитры целиком, сохраняя время и разметку.</summary>
/// <remarks>
/// Одинаковые строки переводятся один раз: в фильмах «Да.» и «Что?» повторяются десятками.
/// Перевод всегда черновик — модель ошибается в именах, латинице и игре слов, поэтому
/// сомнительные строки возвращаются списком, а не прячутся.
/// </remarks>
public sealed class SubtitleTranslator(ITranslator translator)
{
    /// <summary>Переводит все строки по порядку.</summary>
    /// <param name="progress">Доля готового: линии переводятся по одной.</param>
    public async Task<TranslationOutcome> TranslateAsync(
        SubtitleContent content,
        TranslationLimits limits,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var cache = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = new List<SubtitleLine>(content.Lines.Count);
        var notes = new List<TranslationNote>();

        for (var i = 0; i < content.Lines.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = content.Lines[i];
            var source = line.PlainText.Trim();
            if (source.Length == 0)
            {
                lines.Add(line);
                progress?.Report((i + 1.0) / content.Lines.Count);
                continue;
            }

            if (!cache.TryGetValue(source, out var result))
            {
                result = (await translator.TranslateAsync(source, cancellationToken).ConfigureAwait(false)).Trim();
                cache[source] = result;
            }

            var text = result.Length == 0 ? line.Text : KeepItalic(line.Text, result);
            lines.Add(line with { Text = text });

            if (Flaw(source, result, line, limits) is { } flaw)
            {
                notes.Add(new TranslationNote(i + 1, source, result, flaw));
            }

            progress?.Report((i + 1.0) / content.Lines.Count);
        }

        return new TranslationOutcome(content with { Lines = lines }, notes);
    }

    /// <summary>Италику исходной строки сохраняем: она значит «голос за кадром» или «по радио».</summary>
    private static string KeepItalic(string original, string result) =>
        original.Contains("<i>", StringComparison.OrdinalIgnoreCase) || original.Contains("{\\i1", StringComparison.Ordinal)
            ? $"<i>{result}</i>"
            : result;

    /// <summary>Что не так с этой строкой; null, если всё в порядке.</summary>
    private static TranslationFlaw? Flaw(string source, string result, SubtitleLine line, TranslationLimits limits)
    {
        if (result.Length == 0)
        {
            return TranslationFlaw.Empty;
        }

        if (string.Equals(source, result, StringComparison.CurrentCultureIgnoreCase))
        {
            return TranslationFlaw.Unchanged;
        }

        var seconds = Math.Max(0.1, line.Duration.TotalSeconds);
        if (result.Length > limits.CharsPerLine * 1.5 || result.Length / seconds > limits.CharsPerSecond * 1.5)
        {
            return TranslationFlaw.TooLong;
        }

        // Русский текст в переводе на английский короче, наоборот — длиннее; вдвое — уже подозрительно.
        return result.Length > (source.Length * 2.4) + 12 ? TranslationFlaw.Longer : null;
    }
}
