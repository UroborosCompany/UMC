// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace UMC.Core.Translation;

/// <summary>Перевод строки с одного языка на другой.</summary>
public interface ITranslator
{
    /// <summary>Название модели — «opus-mt-ru-en».</summary>
    string Name { get; }

    /// <summary>Модель на месте и загружается.</summary>
    bool IsReady { get; }

    /// <summary>Переводит одну строку. Пустая строка — пустой ответ.</summary>
    Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>Файлы модели перевода в одной папке: encoder, decoder, словарь и настройки.</summary>
/// <param name="Name">Как модель называется для человека.</param>
public sealed record TranslationModel(string Folder, string Encoder, string Decoder, string Tokenizer, string Name)
{
    /// <summary>Переменная окружения: папка с моделью, для разработки и тестов.</summary>
    public const string DirectoryVariable = "UMC_TRANSLATE_DIR";

    /// <summary>Ищет модель: выбранная папка, переменная окружения, папка translate рядом с программой.</summary>
    /// <returns>null, если модели нигде нет.</returns>
    public static TranslationModel? Find(string? chosen = null)
    {
        string?[] folders =
        [
            chosen,
            Environment.GetEnvironmentVariable(DirectoryVariable),
            Path.Combine(AppContext.BaseDirectory, "translate"),
        ];

        foreach (var folder in folders.OfType<string>().Where(f => f.Length > 0))
        {
            if (Read(folder) is { } model)
            {
                return model;
            }
        }

        return null;
    }

    /// <summary>Модели, которые лежат рядом с программой: папка translate целиком и её подпапки.</summary>
    /// <remarks>
    /// Поставка простая: папка «translate» рядом с программой, в ней — папка на каждый язык
    /// («opus-mt-ru-en») с четырьмя файлами модели. Одна модель может лежать и прямо в translate.
    /// </remarks>
    public static IReadOnlyList<TranslationModel> Installed(string? chosen = null)
    {
        var models = new List<TranslationModel>();
        foreach (var root in new[] { chosen, Environment.GetEnvironmentVariable(DirectoryVariable), Path.Combine(AppContext.BaseDirectory, "translate") })
        {
            if (root is not { Length: > 0 } || !Directory.Exists(root))
            {
                continue;
            }

            if (Read(root) is { } alone && !models.Any(m => m.Folder == alone.Folder))
            {
                models.Add(alone);
            }

            foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (Read(folder) is { } model && !models.Any(m => m.Folder == model.Folder))
                {
                    models.Add(model);
                }
            }
        }

        return models;
    }

    /// <summary>Собирает модель из папки, если в ней лежит всё нужное.</summary>
    public static TranslationModel? Read(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var tokenizer = Path.Combine(folder, "tokenizer.json");
        var encoder = Choose(folder, "encoder_model");
        var decoder = Choose(folder, "decoder_model");
        if (!File.Exists(tokenizer) || encoder is null || decoder is null)
        {
            return null;
        }

        return new TranslationModel(folder, encoder, decoder, tokenizer, NameOf(folder));
    }

    /// <summary>Квантованная модель меньше и быстрее; полная точнее — берём что есть.</summary>
    private static string? Choose(string folder, string stem) =>
        new[] { stem + "_quantized.onnx", stem + ".onnx", stem + "_int8.onnx" }
            .Select(name => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);

    private static string NameOf(string folder)
    {
        var config = Path.Combine(folder, "config.json");
        try
        {
            if (File.Exists(config))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(config));
                if (json.RootElement.TryGetProperty("_name_or_path", out var path) && path.GetString() is { Length: > 0 } name)
                {
                    return Path.GetFileName(name);
                }
            }
        }
        catch (JsonException)
        {
            // Настройки не читаются — не беда, назовём модель по папке.
        }

        return Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
    }
}

/// <summary>Перевод моделью Marian (OPUS-MT) через ONNX Runtime: всё на компьютере, без интернета.</summary>
/// <remarks>
/// Модель читает текст по кускам и пишет ответ по куску за шаг, выбирая самый вероятный.
/// Так же поступают все переводчики на нейросетях; разница только в способе выбора слов.
/// </remarks>
public sealed class MarianTranslator : ITranslator, IDisposable
{
    private readonly TranslationModel _model;
    private readonly Lock _lock = new();
    private InferenceSession? _encoder;
    private InferenceSession? _decoder;
    private UnigramTokenizer? _tokens;

    public MarianTranslator(TranslationModel model) => _model = model;

    public string Name => _model.Name;

    public bool IsReady => File.Exists(_model.Encoder) && File.Exists(_model.Decoder) && File.Exists(_model.Tokenizer);

    /// <summary>Сколько кусков ответа писать самое большее: дальше модель обычно повторяется.</summary>
    public int LongestAnswer { get; init; } = 400;

    public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default)
    {
        if (text.Trim().Length == 0 || !IsReady)
        {
            return Task.FromResult("");
        }

        // Работа с моделью занимает процессор целиком: уводим её с потока интерфейса.
        return Task.Run(() => Translate(text.Trim(), cancellationToken), cancellationToken);
    }

    public void Dispose()
    {
        _encoder?.Dispose();
        _decoder?.Dispose();
        _encoder = null;
        _decoder = null;
    }

    private string Translate(string text, CancellationToken cancellationToken)
    {
        var (encoder, decoder, tokens) = Open();
        var ids = tokens.Encode(text);
        var mask = new long[ids.Count];
        Array.Fill(mask, 1L);

        using var encoded = encoder.Run([
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids.ToArray(), [1, ids.Count])),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, [1, mask.Length])),
        ]);
        var state = encoded.First(o => o.Name == "last_hidden_state").AsTensor<float>();
        var stateData = state.ToArray();
        var stateShape = state.Dimensions.ToArray();

        // Ответ начинается с пустого места (<pad>, decoder_start_token_id): с него модель начинает перевод.
        var answer = new List<long> { tokens.Pad };
        for (var step = 0; step < LongestAnswer; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var step_ = decoder.Run([
                NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(answer.ToArray(), [1, answer.Count])),
                NamedOnnxValue.CreateFromTensor("encoder_attention_mask", new DenseTensor<long>(mask, [1, mask.Length])),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", new DenseTensor<float>(stateData, stateShape)),
            ]);
            var logits = step_.First(o => o.Name == "logits").AsTensor<float>();
            var last = logits.Dimensions[1] - 1;
            var vocabulary = logits.Dimensions[2];
            var best = 0;
            var bestValue = float.NegativeInfinity;
            for (var i = 0; i < vocabulary; i++)
            {
                var value = logits[0, last, i];
                if (value > bestValue)
                {
                    bestValue = value;
                    best = i;
                }
            }

            // «Конец» заканчивает ответ; пустое место модель выдавать не должна.
            if (best == tokens.EndOfSentence || best == tokens.Pad)
            {
                break;
            }

            answer.Add(best);
        }

        answer.RemoveAt(0);
        return tokens.Decode(answer);
    }

    /// <summary>Загружает модель один раз: чтение со диска занимает полсекунды.</summary>
    private (InferenceSession Encoder, InferenceSession Decoder, UnigramTokenizer Tokens) Open()
    {
        lock (_lock)
        {
            if (_encoder is null || _decoder is null || _tokens is null)
            {
                _tokens = UnigramTokenizer.Read(_model.Tokenizer);
                _encoder = new InferenceSession(_model.Encoder);
                _decoder = new InferenceSession(_model.Decoder);
            }

            return (_encoder, _decoder, _tokens);
        }
    }
}
