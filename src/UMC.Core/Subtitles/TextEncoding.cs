// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using Nikse.SubtitleEdit.Core.Common;

namespace UMC.Core.Subtitles;

/// <summary>Кодировка текстового файла.</summary>
/// <param name="HasBom">В начале файла стоит метка порядка байтов.</param>
public sealed record TextEncoding(Encoding Encoding, bool HasBom = false)
{
    // Как часто встречаются буквы в русском и украинском тексте, в процентах.
    private const string Letters = "оеаинтсрвлкмдпуяыьгзбчйхжшюцщэфъёіїєґўјљњћџђ";
    private static readonly double[] Shares =
    [
        11, 8.5, 8, 7.4, 6.7, 6.3, 5.5, 4.7, 4.5, 4.4, 3.5, 3.2, 3, 2.8, 2.6, 2, 1.9, 1.7, 1.7, 1.7, 1.6, 1.4, 1.2, 1,
        0.9, 0.7, 0.6, 0.5, 0.4, 0.3, 0.3, 0.05, 0.1, 2, 0.5, 0.4, 0.02, 0.2, 0.2, 0.1, 0.1, 0.1, 0.1, 0.1,
    ];

    // Слова из одной буквы и знаки, которые в субтитрах обычны.
    private const string ShortWords = "аиоувксяэбжійєз";
    private const string Vowels = "аеёиоуыэюяіїєў";
    private const string Marks = "«»—–…„“”’‘№°©®·•\u00A0";

    private static readonly Dictionary<char, double> Weights =
        Letters.Zip(Shares).ToDictionary(p => p.First, p => Math.Log2(p.Second / 100));

    static TextEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string[] names =
        [
            "utf-8", "windows-1251", "cp866", "koi8-r", "koi8-u", "x-mac-cyrillic", "utf-16", "utf-16be", "windows-1252", "windows-1250",
            "windows-1253", "windows-1254", "windows-1255", "windows-1256", "windows-1257", "windows-1258", "windows-874",
            "gb18030", "big5", "shift_jis", "euc-jp", "euc-kr",
        ];
        Known = [.. names.Select(Named)];
    }

    public static TextEncoding Utf8 { get; } = new(new UTF8Encoding(false));

    /// <summary>Кодировки, в которых файл можно открыть вручную.</summary>
    public static IReadOnlyList<TextEncoding> Known { get; }

    public string Name => Encoding.WebName switch
    {
        "utf-8" => "UTF-8",
        "utf-16" => "UTF-16",
        "utf-16BE" => "UTF-16 BE",
        "utf-32" => "UTF-32",
        "cp866" or "ibm866" => "DOS 866",
        "x-mac-cyrillic" => "Mac Cyrillic",
        "big5" => "Big5",
        "shift_jis" => "Shift JIS",
        "ks_c_5601-1987" => "EUC-KR",
        var name when name.StartsWith("windows-", StringComparison.Ordinal) => "W" + name[1..],
        var name => name.ToUpperInvariant(),
    };

    public bool IsUnicode => Encoding is UTF8Encoding or UnicodeEncoding or UTF32Encoding;

    /// <param name="name">Имя вроде «windows-1251».</param>
    public static TextEncoding Named(string name) =>
        name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) ? Utf8 : new(Encoding.GetEncoding(name));

    /// <summary>Определяет кодировку: по метке, по строению UTF-8 и UTF-16, затем по буквам.</summary>
    public static TextEncoding Detect(byte[] data)
    {
        Encoding[] marked = [new UTF8Encoding(true), new UTF32Encoding(false, true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true)];
        if (Array.Find(marked, e => data.AsSpan().StartsWith(e.GetPreamble())) is { } found)
        {
            return new TextEncoding(found, HasBom: true);
        }

        // В UTF-16 у пробелов, цифр и переносов один байт из двух нулевой.
        var zeros = new int[2];
        var length = Math.Min(data.Length, 100_000);
        for (var i = 0; i < length; i++)
        {
            zeros[i % 2] += data[i] == 0 ? 1 : 0;
        }

        if (Math.Max(zeros[0], zeros[1]) > length * 0.1 && Math.Min(zeros[0], zeros[1]) < length * 0.01)
        {
            return new TextEncoding(new UnicodeEncoding(zeros[0] > zeros[1], false));
        }

        if (IsUtf8(data))
        {
            return Utf8;
        }

        var cyrillic = new[] { "windows-1251", "cp866", "koi8-r" }
            .Select(Named)
            .Select(e => (Encoding: e, Score: CyrillicScore(e.Encoding.GetString(data))))
            .MaxBy(e => e.Score);
        var other = new TextEncoding(LanguageAutoDetect.DetectAnsiEncoding(data));

        // Байты иврита — это заглавные буквы КОИ-8, и по одним буквам их не различить.
        var isHebrew = other.Encoding.WebName is "windows-1255" or "iso-8859-8" && cyrillic.Encoding.Encoding.WebName == "koi8-r";
        return cyrillic.Score > -5.9 && !isHebrew ? cyrillic.Encoding : other;
    }

    /// <summary>Текст файла без метки порядка байтов.</summary>
    public string Decode(byte[] data) => Encoding.GetString(data).TrimStart('\uFEFF');

    /// <summary>Каких знаков из текста нет в этой кодировке: они превратились бы в «?».</summary>
    public string Missing(string text)
    {
        if (IsUnicode)
        {
            return "";
        }

        var strict = Encoding.GetEncoding(Encoding.WebName, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        return string.Concat(text.EnumerateRunes()
            .Distinct()
            .Where(r => !r.IsAscii && strict.GetString(strict.GetBytes(r.ToString())) != r.ToString())
            .Take(10));
    }

    private static bool IsUtf8(byte[] data)
    {
        try
        {
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>
    /// Насколько текст похож на русский или украинский. Кодировки кириллицы различаются тем,
    /// какие буквы получаются и не прыгает ли регистр внутри слова.
    /// </summary>
    /// <returns>Средний вес буквы: у обычного текста около −4,5, у бессмыслицы −6 и меньше.</returns>
    private static double CyrillicScore(string text)
    {
        double sum = 0;
        var count = 0;
        for (var i = 0; i < text.Length;)
        {
            if (!char.IsLetter(text[i]))
            {
                if (!char.IsAscii(text[i]) && !Marks.Contains(text[i]))
                {
                    sum -= 12;
                    count++;
                }

                i++;
                continue;
            }

            var start = i;
            while (i < text.Length && char.IsLetter(text[i]))
            {
                i++;
            }

            var word = text.AsSpan(start, i - start);
            var foreign = 0;
            var vowels = 0;
            foreach (var letter in word)
            {
                foreign += char.IsAscii(letter) ? 1 : 0;
                vowels += Vowels.Contains(char.ToLowerInvariant(letter)) ? 1 : 0;
            }

            if (foreign == word.Length)
            {
                continue;
            }

            for (var k = 0; k < word.Length; k++)
            {
                if (char.IsAscii(word[k]))
                {
                    continue;
                }

                count++;
                sum += Weights.GetValueOrDefault(char.ToLowerInvariant(word[k]), -12);
                sum -= k > 0 && char.IsUpper(word[k]) && char.IsLower(word[k - 1]) ? 6 : 0;
            }

            // Кириллица вперемешку с латиницей — это на самом деле «weiß» или «déjà».
            sum -= foreign > 0 ? 8 : 0;
            // Слов без гласных почти не бывает, а иврит, прочитанный как КОИ-8, состоит из них.
            sum -= foreign == 0 && word.Length > 2 && vowels == 0 ? 8 : 0;
            sum -= word.Length == 1 && !ShortWords.Contains(char.ToLowerInvariant(word[0])) ? 6 : 0;
        }

        return count == 0 ? double.NegativeInfinity : sum / count;
    }
}
