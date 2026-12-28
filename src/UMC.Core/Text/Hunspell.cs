// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;

namespace UMC.Core.Text;

/// <summary>Словарь Hunspell из пары файлов <c>.aff</c> и <c>.dic</c> — те же, что у LibreOffice.</summary>
/// <remarks>
/// Разбирается то, чем пользуются настоящие словари: <c>SET</c>, <c>TRY</c>, <c>FLAG</c>,
/// <c>ICONV</c>, приставки и окончания с условиями, <c>NEEDAFFIX</c>, <c>ONLYINCOMPOUND</c>,
/// <c>FORBIDDENWORD</c>. Сложные слова (<c>COMPOUNDRULE</c>) и <c>KEEPCASE</c> не разбираются:
/// без них проверка только строже, ни одно верное слово не пропадает зря.
/// </remarks>
public sealed class HunspellDictionary
{
    private readonly Dictionary<string, string> _stems = new(StringComparer.Ordinal);
    private readonly List<Affix> _prefixes = [];
    private readonly List<Affix> _suffixes = [];
    private readonly Dictionary<char, List<Affix>> _byFirst = [];
    private readonly Dictionary<char, List<Affix>> _byLast = [];
    private readonly List<(string From, string To)> _conversions = [];

    private HunspellDictionary(string name) => Name = name;

    /// <summary>Как называется словарь: «ru_RU», «en_US» — по имени файла.</summary>
    public string Name { get; }

    /// <summary>Буквы словаря в порядке частоты: из них собираются варианты замены.</summary>
    public string Try { get; private set; } = "";

    /// <summary>Знаков, которые входят в слово, помимо букв: «’», дефис.</summary>
    public string WordChars { get; private set; } = "";

    /// <summary>Сколько основ в словаре.</summary>
    public int Count => _stems.Count;

    /// <summary>Открывает словарь по имени в папке: «ru_RU» → <c>ru_RU.aff</c> и <c>ru_RU.dic</c>.</summary>
    /// <returns>null, если файлов нет или они не читаются.</returns>
    public static HunspellDictionary? Open(string folder, string name)
    {
        var aff = Path.Combine(folder, name + ".aff");
        var dic = Path.Combine(folder, name + ".dic");
        return File.Exists(aff) && File.Exists(dic) ? Read(aff, dic) : null;
    }

    /// <summary>Все словари в папке: рядом могут лежать русский и английский.</summary>
    public static IReadOnlyList<HunspellDictionary> ReadFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var found = new List<HunspellDictionary>();
        foreach (var aff in Directory.EnumerateFiles(folder, "*.aff").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var dic = Path.ChangeExtension(aff, ".dic");
            if (!File.Exists(dic) || Read(aff, dic) is not { } one)
            {
                continue;
            }

            found.Add(one);
        }

        return found;
    }

    /// <summary>Читает словарь из двух файлов.</summary>
    /// <returns>null, если файл не похож на словарь Hunspell.</returns>
    public static HunspellDictionary? Read(string affPath, string dicPath)
    {
        try
        {
            var one = new HunspellDictionary(Path.GetFileNameWithoutExtension(dicPath));
            one.ReadAff(File.ReadAllLines(affPath, Encoding.UTF8));
            one.ReadDic(File.ReadAllLines(dicPath, Encoding.UTF8));
            one.Index();
            return one.Count > 0 ? one : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Есть ли такое слово в словаре. Регистр и «ё» прощаются, как в LibreOffice.</summary>
    public bool IsCorrect(string word) => IsCorrect(word, deep: true);

    /// <summary>Проверка без «окончание на окончание»: для вариантов замены этого хватает, а стоит в разы дешевле.</summary>
    private bool IsCorrect(string word, bool deep)
    {
        foreach (var variant in Variants(word))
        {
            if (Known(variant, deep))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Варианты замены: сначала в одну правку, потом в две, что чаще встречаются в словаре.</summary>
    public IReadOnlyList<string> Suggest(string word, int limit = 8)
    {
        if (word.Length < 2 || limit <= 0)
        {
            return [];
        }

        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var budget = 3000;

        bool Full() => found.Count >= limit || budget <= 0;
        void Take(string candidate)
        {
            budget--;
            if (string.Equals(candidate, word, StringComparison.Ordinal) || !seen.Add(candidate))
            {
                return;
            }

            if (IsCorrect(candidate, deep: false))
            {
                found.Add(candidate);
            }
        }

        var near = new List<string>();
        foreach (var one in OneEdit(word))
        {
            if (Full())
            {
                break;
            }

            Take(one);
            if (near.Count < 16)
            {
                near.Add(one);
            }
        }

        // В две правки — только если в одну ничего не нашлось: это дорого.
        foreach (var one in found.Count == 0 ? near : [])
        {
            foreach (var two in OneEdit(one))
            {
                if (Full())
                {
                    break;
                }

                Take(two);
            }
        }

        return found;
    }

    private void ReadAff(string[] lines)
    {
        var kind = "";
        var flag = "";
        var cross = false;
        var conditionDefault = ".";

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var head = parts[0];

            // Строка правила приставки или окончания: «SFX A 0 re .».
            if (head is "PFX" or "SFX" && parts.Length >= 4 && parts[1] == flag)
            {
                Add(new Affix(
                    head == "PFX" ? AffixKind.Prefix : AffixKind.Suffix,
                    flag[0],
                    Clean(parts[2]),
                    Clean(parts[3]),
                    parts.Length > 4 ? parts[4] : conditionDefault,
                    cross));
                continue;
            }

            switch (head)
            {
                case "SET":
                    // Все словари в UTF-8; другая кодировка тоже читается как UTF-8.
                    break;
                case "FLAG":
                    // Короткие флаги (по букве) — то, чем пользуются ru_RU и en_US.
                    break;
                case "TRY" when parts.Length > 1:
                    Try = parts[1];
                    break;
                case "WORDCHARS" when parts.Length > 1:
                    WordChars = parts[1];
                    break;
                case "ICONV" when parts.Length >= 3 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _):
                    _conversions.Add((Clean(parts[2]), Clean(parts[3])));
                    break;
                case "NEEDAFFIX" when parts.Length > 1:
                    NeedAffix = parts[1][0];
                    break;
                case "ONLYINCOMPOUND" when parts.Length > 1:
                    OnlyInCompound = parts[1][0];
                    break;
                case "FORBIDDENWORD" when parts.Length > 1:
                    Forbidden = parts[1][0];
                    break;
                case "PFX" or "SFX" when parts.Length >= 4:
                    kind = head == "PFX" ? "PFX" : "SFX";
                    flag = parts[1];
                    cross = parts[2] == "Y";
                    break;
            }
        }

        Add(Affix.None);
        return;

        void Add(Affix one)
        {
            if (one.IsNone || one.Add.Length == 0)
            {
                return;
            }

            (one.Kind == AffixKind.Prefix ? _prefixes : _suffixes).Add(one);
        }

        static string Clean(string text) => text == "0" ? "" : text;
    }

    private void ReadDic(string[] lines)
    {
        // Первая строка — сколько слов; встречаются словари без неё.
        var start = lines.Length > 0 && int.TryParse(lines[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? 1 : 0;
        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || line[0] == '#' || line[0] == '/')
            {
                continue;
            }

            var share = line.IndexOf('/');
            var cut = line.IndexOfAny([' ', '\t']);
            var word = share >= 0 ? line[..share] : cut >= 0 ? line[..cut] : line;
            var flags = share >= 0
                ? cut > share ? line[(share + 1)..cut] : line[(share + 1)..]
                : "";

            word = Convert(word).Trim();
            if (word.Length == 0)
            {
                continue;
            }

            // Одно слово может встретиться дважды: тогда признаки складываются
            // («дом» и «дом/!» вместе дают запрет).
            if (_stems.TryGetValue(word, out var older))
            {
                _stems[word] = older + flags;
                continue;
            }

            _stems[word] = flags;
        }
    }

    private void Index()
    {
        foreach (var one in _suffixes)
        {
            var key = one.Add[^1];
            if (!_byLast.TryGetValue(key, out var list))
            {
                _byLast[key] = list = [];
            }

            list.Add(one);
        }

        foreach (var one in _prefixes)
        {
            var key = one.Add[0];
            if (!_byFirst.TryGetValue(key, out var list))
            {
                _byFirst[key] = list = [];
            }

            list.Add(one);
        }

        if (Try.Length == 0)
        {
            // Без TRY варианты замены собирать не из чего: берём буквы словаря.
            Try = string.Concat(_stems.Keys.SelectMany(w => w).Where(char.IsLetter).Distinct().Take(60));
        }
    }

    private string Convert(string word)
    {
        if (_conversions.Count == 0)
        {
            return word;
        }

        foreach (var (from, to) in _conversions)
        {
            word = word.Replace(from, to, StringComparison.Ordinal);
        }

        return word;
    }

    /// <summary>Написания, которые надо проверить: само слово, без заглавной буквы и с «ё» вместо «е».</summary>
    private IEnumerable<string> Variants(string word)
    {
        yield return word;

        if (word.IndexOf('’') >= 0)
        {
            yield return Convert(word);
        }

        var lower = word.ToLower(CultureInfo.CurrentCulture);
        if (lower != word)
        {
            yield return lower;
        }

        // Целиком заглавное слово — это ещё и первая буква заглавная.
        if (word.Length > 1 && word.ToUpper(CultureInfo.CurrentCulture) == word && lower.Length > 1)
        {
            yield return char.ToUpper(lower[0], CultureInfo.CurrentCulture) + lower[1..];
        }

        if (word.IndexOf('ё') >= 0)
        {
            yield return lower.Replace('ё', 'е');
            yield return word.Replace('ё', 'е');
        }
        else if (word.IndexOf('е') >= 0)
        {
            yield return lower.Replace('е', 'ё');
        }
    }

    /// <summary>Слово есть в словаре как есть или собирается приставками и окончаниями.</summary>
    private bool Known(string word, bool deep)
    {
        if (word.Length == 0)
        {
            return false;
        }

        if (_stems.TryGetValue(word, out var flags))
        {
            return Acceptable(flags) && !Has(flags, NeedAffix);
        }

        if (Stripped(word, '\0', 0, deep))
        {
            return true;
        }

        // Приставка и окончание сразу: «пере+ход+ы».
        if (_byFirst.TryGetValue(word[0], out var prefixes) && prefixes.Count > 0)
        {
            foreach (var prefix in prefixes)
            {
                if (!word.StartsWith(prefix.Add, StringComparison.Ordinal))
                {
                    continue;
                }

                var body = prefix.Strip + word[prefix.Add.Length..];
                if (!prefix.MatchesStart(body))
                {
                    continue;
                }

                if (_stems.TryGetValue(body, out var stemFlags) && Acceptable(stemFlags) && Has(stemFlags, prefix.Flag))
                {
                    return true;
                }

                if (prefix.Cross && Suffixed(body, prefix.Flag, deep))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Отрезает окончания: одно или два подряд.</summary>
    /// <param name="word">Что проверяем.</param>
    /// <param name="outer">Признак уже отрезанного окончания: основа должна нести и его.</param>
    /// <remarks>
    /// Два окончания подряд разрешены только правилами с разными признаками — иначе «домыы»
    /// считалось бы словом. У настоящих словарей такие пары помечены обоими признаками.
    /// </remarks>
    private bool Stripped(string word, char outer, int depth, bool deep)
    {
        if (word.Length < 2 || !_byLast.TryGetValue(word[^1], out var rules))
        {
            return false;
        }

        foreach (var rule in rules)
        {
            if (rule.Flag == outer || !word.EndsWith(rule.Add, StringComparison.Ordinal))
            {
                continue;
            }

            var body = word[..^rule.Add.Length] + rule.Strip;
            if (body.Length == 0 || !rule.MatchesEnd(body))
            {
                continue;
            }

            if (_stems.TryGetValue(body, out var flags) && Acceptable(flags) && Has(flags, rule.Flag) && (outer == '\0' || Has(flags, outer)))
            {
                return true;
            }

            // Второе окончание: не больше двух подряд, и только если слово изменилось —
            // иначе правило, где «отрезать» и «дописать» одно и то же, откусывало бы себя вечно.
            if (deep && depth < 2 && body != word && Stripped(body, rule.Flag, depth + 1, deep))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Окончание на основу, к которой подходит ещё и приставка (перекрёстное правило).</summary>
    private bool Suffixed(string word, char prefixFlag, bool deep)
    {
        if (word.Length < 2 || !_byLast.TryGetValue(word[^1], out var rules))
        {
            return false;
        }

        foreach (var rule in rules)
        {
            if (!rule.Cross || !word.EndsWith(rule.Add, StringComparison.Ordinal))
            {
                continue;
            }

            var body = word[..^rule.Add.Length] + rule.Strip;
            if (body.Length == 0 || !rule.MatchesEnd(body))
            {
                continue;
            }

            if (_stems.TryGetValue(body, out var flags) && Acceptable(flags) && Has(flags, rule.Flag) && Has(flags, prefixFlag))
            {
                return true;
            }

            // Окончание к окончанию, а сверху приставка: «пере+крас+н+ый».
            if (deep && body != word && Stripped(body, rule.Flag, 1, deep))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Можно ли слово употреблять отдельно: без <c>FORBIDDENWORD</c> и не только в сложных.</summary>
    private bool Acceptable(string flags)
    {
        if (Forbidden != '\0' && Has(flags, Forbidden))
        {
            return false;
        }

        return OnlyInCompound == '\0' || !Has(flags, OnlyInCompound);
    }

    private static bool Has(string flags, char flag) => flag != '\0' && flags.IndexOf(flag) >= 0;

    /// <summary>Все написания, отстоящие от слова на одну правку.</summary>
    private IEnumerable<string> OneEdit(string word)
    {
        var letters = Try;
        for (var i = 0; i <= word.Length; i++)
        {
            // Убрать букву.
            if (i < word.Length)
            {
                yield return word.Remove(i, 1);
            }

            // Переставить соседние.
            if (i + 1 < word.Length)
            {
                var swapped = word.ToCharArray();
                (swapped[i], swapped[i + 1]) = (swapped[i + 1], swapped[i]);
                yield return new string(swapped);
            }

            // Вставить и заменить.
            foreach (var letter in letters)
            {
                if (i < word.Length)
                {
                    yield return word[..i] + letter + word[(i + 1)..];
                }

                yield return word[..i] + letter + word[i..];
            }
        }
    }

    /// <summary>Признаки, которые действуют на весь словарь.</summary>
    private char NeedAffix { get; set; }

    private char OnlyInCompound { get; set; }

    private char Forbidden { get; set; }

    private enum AffixKind
    {
        Prefix,
        Suffix,
    }

    /// <summary>Одно правило: что отрезать, что дописать и к каким основам оно подходит.</summary>
    private sealed class Affix(AffixKind kind, char flag, string strip, string add, string condition, bool cross)
    {
        public static readonly Affix None = new(AffixKind.Suffix, '\0', "", "", "", false);

        // Условие разбирается один раз: на каждый вариант замены их проверяются тысячи.
        private List<HashSet<char>>? _tokens;

        public AffixKind Kind { get; } = kind;
        public char Flag { get; } = flag;
        public string Strip { get; } = strip;
        public string Add { get; } = add;
        public string Condition { get; } = condition;
        public bool Cross { get; } = cross;

        public bool IsNone => Flag == '\0';

        /// <summary>Условие проверяется на конце основы.</summary>
        public bool MatchesEnd(string body) => ConditionMatch.At(body, this, fromEnd: true);

        /// <summary>Условие проверяется на начале основы.</summary>
        public bool MatchesStart(string body) => ConditionMatch.At(body, this, fromEnd: false);

        public List<HashSet<char>> Tokens() => _tokens ??= ConditionMatch.Parse(Condition);
    }

    /// <summary>Условие Hunspell: буквы, точка и классы вроде <c>[лнртв]</c> или <c>[^е]</c>.</summary>
    private static class ConditionMatch
    {
        public static bool At(string body, Affix affix, bool fromEnd)
        {
            // «.» и пустое условие годятся к любой основе.
            var tokens = affix.Tokens();
            if (tokens.Count == 0 || affix.Condition is "" or ".")
            {
                return true;
            }

            if (body.Length < tokens.Count)
            {
                return false;
            }

            // Условие читается слева направо, но прикладывается к концу или началу основы.
            var start = fromEnd ? body.Length - tokens.Count : 0;
            for (var i = 0; i < tokens.Count; i++)
            {
                // Пустой набор — точка: подходит любая буква.
                if (tokens[i].Count > 0 && !tokens[i].Contains(body[start + i]))
                {
                    return false;
                }
            }

            return true;
        }

        public static List<HashSet<char>> Parse(string condition)
        {
            var tokens = new List<HashSet<char>>();
            for (var i = 0; i < condition.Length; i++)
            {
                var c = condition[i];
                if (c == '[')
                {
                    var close = condition.IndexOf(']', i + 1);
                    if (close < 0)
                    {
                        break;
                    }

                    tokens.Add(Class(condition[(i + 1)..close]));
                    i = close;
                    continue;
                }

                if (c == '.')
                {
                    // Любая буква.
                    tokens.Add([]);
                    continue;
                }

                tokens.Add([c]);
            }

            return tokens;
        }

        private static HashSet<char> Class(string text)
        {
            var set = new HashSet<char>();
            var negate = text.StartsWith('^');
            if (negate)
            {
                text = text[1..];
            }

            for (var i = 0; i < text.Length; i++)
            {
                if (i + 2 < text.Length && text[i + 1] == '-')
                {
                    for (var c = text[i]; c <= text[i + 2]; c++)
                    {
                        set.Add(c);
                    }

                    i += 2;
                    continue;
                }

                set.Add(text[i]);
            }

            return negate ? Negated(set) : set;
        }

        private static HashSet<char> Negated(HashSet<char> set)
        {
            // Пустой набор значит «любая буква», поэтому запрет записываем через отдельный признак.
            var all = new HashSet<char>();
            for (var c = 'а'; c <= 'я'; c++)
            {
                all.Add(c);
            }

            for (var c = 'a'; c <= 'z'; c++)
            {
                all.Add(c);
                all.Add(char.ToUpperInvariant(c));
            }

            for (var c = 'А'; c <= 'Я'; c++)
            {
                all.Add(c);
            }

            all.Add('ё');
            all.Add('Ё');
            all.ExceptWith(set);
            return all;
        }
    }
}
