// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using System.Text.Json;

namespace UMC.Core.Translation;

/// <summary>Словарь кусков модели перевода: как текст режется на куски и склеивается обратно.</summary>
/// <remarks>
/// Модели Marian (OPUS-MT) режут текст на куски «предложным» способом Unigram: из всех
/// разбиений выбирается самое вероятное. Пробел внутри слова записан знаком «▁».
/// </remarks>
public sealed class UnigramTokenizer
{
    private const int UnknownId = 1;

    private readonly Dictionary<string, float> _scores = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _pieces = [];
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private readonly int _longest;
    private readonly float _lowest;

    private UnigramTokenizer(JsonElement vocab, int endOfSentence, int pad)
    {
        var index = 0;
        foreach (var one in vocab.EnumerateArray())
        {
            var piece = one[0].GetString() ?? "";
            var score = one[1].GetSingle();
            _pieces[index] = piece;
            _ids.TryAdd(piece, index);
            _scores[piece] = score;
            _longest = Math.Max(_longest, piece.Length);
            index++;
        }

        _lowest = _scores.Count == 0 ? -20 : _scores.Values.Min();
        EndOfSentence = endOfSentence;
        Pad = pad;
    }

    /// <summary>Номер куска «конец предложения»: он же начало ответа модели.</summary>
    public int EndOfSentence { get; }

    /// <summary>Номер пустого куска: им добивают короткие строки в пакете.</summary>
    public int Pad { get; }

    public int Count => _pieces.Count;

    /// <summary>Читает tokenizer.json из папки модели.</summary>
    /// <exception cref="InvalidDataException">Файл не похож на словарь.</exception>
    public static UnigramTokenizer Read(string path)
    {
        using var file = File.OpenRead(path);
        using var json = JsonDocument.Parse(file);
        var root = json.RootElement;
        if (!root.TryGetProperty("model", out var model) || !model.TryGetProperty("vocab", out var vocab))
        {
            throw new InvalidDataException(Path.GetFileName(path));
        }

        var eos = IdOf(root, "</s>", 0);
        var pad = IdOf(root, "<pad>", -1);
        return new UnigramTokenizer(vocab, eos, pad >= 0 ? pad : eos);
    }

    /// <summary>Режет текст на куски и добавляет «конец предложения».</summary>
    public List<long> Encode(string text)
    {
        // Пробелы становятся знаком ▁, а первый кусок начинается с него же.
        var clean = "▁" + string.Join("▁", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var size = clean.Length;
        var best = new float[size + 1];
        var from = new int[size + 1];
        var take = new int[size + 1];
        Array.Fill(best, float.NegativeInfinity);
        best[0] = 0;

        for (var i = 0; i < size; i++)
        {
            if (float.IsNegativeInfinity(best[i]))
            {
                continue;
            }

            var longest = Math.Min(_longest, size - i);
            for (var length = 1; length <= longest; length++)
            {
                if (!_scores.TryGetValue(clean.Substring(i, length), out var score))
                {
                    continue;
                }

                if (best[i] + score > best[i + length])
                {
                    best[i + length] = best[i] + score;
                    from[i + length] = i;
                    take[i + length] = length;
                }
            }

            // Незнакомый знак: идём дальше по одной букве, чтобы не потерять остальное.
            if (best[i] + _lowest - 10 > best[i + 1])
            {
                best[i + 1] = best[i] + _lowest - 10;
                from[i + 1] = i;
                take[i + 1] = 1;
            }
        }

        var ids = new List<long>();
        for (var at = size; at > 0; at = from[at])
        {
            var piece = clean.Substring(from[at], take[at]);
            ids.Add(_ids.TryGetValue(piece, out var id) ? id : UnknownId);
        }

        ids.Reverse();
        ids.Add(EndOfSentence);
        return ids;
    }

    /// <summary>Собирает текст обратно из кусков.</summary>
    public string Decode(IEnumerable<long> ids)
    {
        var builder = new StringBuilder();
        foreach (var id in ids)
        {
            if (id == EndOfSentence || id == Pad)
            {
                continue;
            }

            if (_pieces.TryGetValue((int)id, out var piece))
            {
                builder.Append(piece);
            }
        }

        return builder.ToString().Replace("▁", " ").Trim();
    }

    /// <summary>Номер особого куска по его написанию.</summary>
    private static int IdOf(JsonElement root, string content, int fallback)
    {
        if (!root.TryGetProperty("added_tokens", out var added))
        {
            return fallback;
        }

        foreach (var one in added.EnumerateArray())
        {
            if (one.TryGetProperty("content", out var text) && text.GetString() == content)
            {
                return one.GetProperty("id").GetInt32();
            }
        }

        return fallback;
    }
}
