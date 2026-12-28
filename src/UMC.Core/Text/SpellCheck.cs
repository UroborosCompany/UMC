// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Text;

/// <summary>Слово из текста: где оно стоит и какой у него номер в строке.</summary>
/// <param name="Word">Само слово, как написано.</param>
/// <param name="Index">С какого знака в тексте начинается.</param>
/// <param name="Length">Сколько знаков занимает.</param>
public sealed record SpellWord(string Word, int Index, int Length);

/// <summary>Ошибка: слово, его место в тексте и варианты замены.</summary>
public sealed record SpellMistake(string Word, int Index, int Length, IReadOnlyList<string> Suggestions);

/// <summary>Проверка правописания по словарям Hunspell и своим словам.</summary>
/// <remarks>Теги ASS (<c>{\i1}</c>), переносы и разметку не проверяем: они не текст для зрителя.</remarks>
public sealed class SpellChecker
{
    private readonly IReadOnlyList<HunspellDictionary> _dictionaries;
    private readonly HashSet<string> _own;

    public SpellChecker(IReadOnlyList<HunspellDictionary> dictionaries, IEnumerable<string> ownWords)
    {
        _dictionaries = dictionaries;
        _own = new HashSet<string>(ownWords.Where(w => w.Trim().Length > 0).Select(w => w.Trim()), StringComparer.CurrentCultureIgnoreCase);
    }

    /// <summary>Словарей нет — проверять нечем, и об этом надо сказать человеку.</summary>
    public bool IsEmpty => _dictionaries.Count == 0 && _own.Count == 0;

    /// <summary>Названия словарей по порядку: «ru_RU, en_US».</summary>
    public IReadOnlyList<string> Names => [.. _dictionaries.Select(d => d.Name)];

    /// <summary>Свои слова: имена, названия, термины.</summary>
    public IReadOnlyCollection<string> Own => _own;

    /// <summary>Правильно ли написано слово само по себе.</summary>
    public bool IsCorrect(string word)
    {
        var clean = word.Trim();
        if (clean.Length == 0 || _own.Contains(clean))
        {
            return true;
        }

        return _dictionaries.Any(d => d.IsCorrect(clean));
    }

    /// <summary>Ошибки в тексте по порядку, с вариантами замены.</summary>
    public IReadOnlyList<SpellMistake> Check(string text) =>
        [.. Find(text).Select(w => new SpellMistake(w.Word, w.Index, w.Length, Suggest(w.Word)))];

    /// <summary>Слова, которых нет в словарях. Варианты замены не подбираются: это долго.</summary>
    public IReadOnlyList<SpellWord> Find(string text)
    {
        var found = new List<SpellWord>();
        if (IsEmpty || text.Length == 0)
        {
            return found;
        }

        foreach (var word in Words(text))
        {
            if (!IsCorrect(word.Word))
            {
                found.Add(word);
            }
        }

        return found;
    }

    /// <summary>Варианты замены: из всех словарей, без повторов.</summary>
    public IReadOnlyList<string> Suggest(string word, int limit = 8)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var dictionary in _dictionaries)
        {
            foreach (var one in dictionary.Suggest(word, limit))
            {
                if (found.Count < limit && seen.Add(one))
                {
                    found.Add(one);
                }
            }
        }

        return found;
    }

    /// <summary>Слова текста по порядку. То, что зритель не читает, пропускается.</summary>
    public static IEnumerable<SpellWord> Words(string text)
    {
        var clean = Mask(text);
        var i = 0;
        while (i < clean.Length)
        {
            if (!char.IsLetter(clean[i]))
            {
                i++;
                continue;
            }

            var start = i;
            while (i < clean.Length && (char.IsLetter(clean[i]) || (IsInnerMark(clean, i))))
            {
                i++;
            }

            var word = clean[start..i].Trim('\'', '’');
            if (word.Length < 2 || Abbreviation(word))
            {
                continue;
            }

            yield return new SpellWord(word, start, i - start);
        }
    }

    /// <summary>Апостроф внутри слова — часть слова: «don’t», «п’ять».</summary>
    private static bool IsInnerMark(string text, int i) =>
        text[i] is '\'' or '’' && i > 0 && i + 1 < text.Length && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1]);

    /// <summary>Короткое слово целиком заглавными — это сокращение или инициалы, а не ошибка.</summary>
    private static bool Abbreviation(string word) =>
        word.Length <= 4 && word.All(c => !char.IsLetter(c) || char.IsUpper(c));

    /// <summary>Заменяет пробелами теги и переносы, чтобы их не проверять, но места слов не сдвинулись.</summary>
    private static string Mask(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '{')
            {
                var close = text.IndexOf('}', i);
                if (close > i)
                {
                    Blank(chars, i, close);
                    i = close;
                }

                continue;
            }

            if (chars[i] == '<')
            {
                var close = text.IndexOf('>', i);
                if (close > i && !text[(i + 1)..close].Any(char.IsLetter) == false)
                {
                    Blank(chars, i, close);
                    i = close;
                }
            }

            // Перенос строки внутри субтитра: «\N».
            if (chars[i] == '\\' && i + 1 < chars.Length && chars[i + 1] is 'N' or 'n' or 'h')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                i++;
            }
        }

        return new string(chars);
    }

    private static void Blank(char[] chars, int from, int to)
    {
        for (var i = from; i <= to && i < chars.Length; i++)
        {
            chars[i] = ' ';
        }
    }
}
