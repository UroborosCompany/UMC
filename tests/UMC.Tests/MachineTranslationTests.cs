// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;
using UMC.Core.Translation;
using Xunit;

namespace UMC.Tests;

/// <summary>Перевод: разбор модели на диске, токенизатор, перевод строк, вычитка.</summary>
public sealed class MachineTranslationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Model_is_read_from_a_folder()
    {
        using var folder = new Folder();
        folder.File("tokenizer.json", "{}");
        folder.File("encoder_model_quantized.onnx", "");
        folder.File("decoder_model_quantized.onnx", "");
        folder.File("config.json", """{"_name_or_path": "Helsinki-NLP/opus-mt-ru-en"}""");

        var model = TranslationModel.Read(folder.Path);

        Assert.NotNull(model);
        Assert.Equal("opus-mt-ru-en", model.Name);
        Assert.EndsWith("encoder_model_quantized.onnx", model.Encoder);
        // Квантованная меньше и быстрее — она и берётся, хотя лежит и обычная.
        folder.File("encoder_model.onnx", "");
        Assert.EndsWith("encoder_model_quantized.onnx", TranslationModel.Read(folder.Path)!.Encoder);
    }

    [Fact]
    public void Half_a_model_is_no_model()
    {
        using var folder = new Folder();
        folder.File("tokenizer.json", "{}");

        Assert.Null(TranslationModel.Read(folder.Path));
        Assert.Null(TranslationModel.Read(Path.Combine(folder.Path, "нет такой папки")));
    }

    [Fact]
    public async Task Lines_are_translated_once_and_broken_ones_are_listed()
    {
        var lines = new[]
        {
            new SubtitleLine(S(0), S(2), "Привет!"),
            new SubtitleLine(S(2), S(4), "Привет!"),
            new SubtitleLine(S(4), S(5), "Я не хочу туда возвращаться, но придётся."),
            new SubtitleLine(S(5), S(7), ""),
        };
        var source = new SubtitleContent(SubtitleKind.SubRip, lines);

        var translator = new FakeTranslator();
        var outcome = await new SubtitleTranslator(translator)
            .TranslateAsync(source, TranslationLimits.Standard, cancellationToken: Token);

        Assert.Equal(4, outcome.Lines);
        // Повтор переводится один раз: «Привет!» встречается дважды, пустая строка не переводится.
        Assert.Equal(2, translator.Calls);
        Assert.Equal("Hello!", outcome.Content.Lines[1].Text);
        // Время строк не трогаем: оно привязано к видео.
        Assert.Equal(lines.Select(l => (l.Start, l.End)), outcome.Content.Lines.Select(l => (l.Start, l.End)));
    }

    [Fact]
    public async Task A_line_that_does_not_fit_its_time_is_listed()
    {
        var line = new SubtitleLine(S(0), S(0.5), "Да.");
        var source = new SubtitleContent(SubtitleKind.SubRip, [line]);

        var outcome = await new SubtitleTranslator(new FakeTranslator("Yes, certainly, of course."))
            .TranslateAsync(source, TranslationLimits.Standard, cancellationToken: Token);

        // Полсекунды — это десять знаков; длинная строка в них не укладывается.
        var note = Assert.Single(outcome.Notes);
        Assert.Equal(TranslationFlaw.TooLong, note.Flaw);
        Assert.Equal(1, note.Line);
        Assert.Equal("Yes, certainly, of course.", note.Result);
    }

    [Fact]
    public async Task An_empty_answer_is_a_flaw_and_the_line_stays()
    {
        var source = new SubtitleContent(SubtitleKind.SubRip, [new SubtitleLine(S(0), S(2), "Привет!")]);

        var outcome = await new SubtitleTranslator(new FakeTranslator("")).TranslateAsync(
            source, TranslationLimits.Standard, cancellationToken: Token);

        Assert.Equal(TranslationFlaw.Empty, Assert.Single(outcome.Notes).Flaw);
        Assert.Equal("Привет!", Assert.Single(outcome.Content.Lines).Text);
    }

    [Fact]
    public async Task Italics_are_kept()
    {
        var source = new SubtitleContent(SubtitleKind.Ass, [new SubtitleLine(S(0), S(2), "{\\i1}Привет,{\\i0} мир!")]);

        var outcome = await new SubtitleTranslator(new FakeTranslator("Hello, world!"))
            .TranslateAsync(source, TranslationLimits.Standard, cancellationToken: Token);

        Assert.Equal("<i>Hello, world!</i>", Assert.Single(outcome.Content.Lines).Text);
    }

    [Fact]
    public async Task Cancelling_stops_the_work()
    {
        var many = Enumerable.Range(0, 200).Select(i => new SubtitleLine(S(i), S(i + 1), $"Строка {i}")).ToArray();
        using var stop = new CancellationTokenSource();
        var translator = new FakeTranslator { OnCall = n => { if (n == 5) stop.Cancel(); } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SubtitleTranslator(translator)
            .TranslateAsync(new SubtitleContent(SubtitleKind.SubRip, many), TranslationLimits.Standard, cancellationToken: stop.Token));
    }

    [Fact]
    public void Tokenizer_reads_a_dictionary_and_returns_the_text_back()
    {
        var model = Model();
        Assert.SkipWhen(model is null, "Модели перевода нет: задайте UMC_TRANSLATE_DIR или положите её в translate рядом с программой.");

        var tokenizer = UnigramTokenizer.Read(model.Tokenizer);

        Assert.Equal(62_518, tokenizer.Count);
        foreach (var text in new[] { "Привет, мир!", "Как дела?", "Да." })
        {
            // В номера и обратно — без потерь; </s> в конце модель ждёт.
            Assert.Equal(text, tokenizer.Decode(tokenizer.Encode(text)[..^1]));
            Assert.Equal(tokenizer.EndOfSentence, tokenizer.Encode(text)[^1]);
        }
    }

    [Fact]
    public async Task The_model_translates_from_russian()
    {
        var model = Model();
        Assert.SkipWhen(model is null, "Модели перевода нет: задайте UMC_TRANSLATE_DIR или положите её в translate рядом с программой.");

        using var translator = new MarianTranslator(model);
        Assert.True(translator.IsReady);

        var answer = await translator.TranslateAsync("Привет, мир!", Token);

        Assert.Contains("Hello", answer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('▁', answer);
    }

    /// <summary>Модель на диске: из настроек или из переменной окружения.</summary>
    private static TranslationModel? Model() => TranslationModel.Find();

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>Переводчик-заглушка: вместо модели отдаёт заранее известный ответ.</summary>
    private sealed class FakeTranslator(string? answer = null) : ITranslator
    {
        private int _calls;

        public string Name => "Тест";

        public bool IsReady => true;

        public int Calls => _calls;

        public Action<int>? OnCall { get; init; }

        public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default)
        {
            _calls++;
            OnCall?.Invoke(_calls);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(answer ?? (text.StartsWith("Привет", StringComparison.Ordinal) ? "Hello!" : "Hello, world!"));
        }
    }

    /// <summary>Временная папка, которая убирается за собой.</summary>
    private sealed class Folder : IDisposable
    {
        public Folder() => Directory.CreateDirectory(Path);

        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "umc-mt-" + Guid.NewGuid().ToString("N")[..8]);

        public void File(string name, string text) => System.IO.File.WriteAllText(System.IO.Path.Combine(Path, name), text);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // Папка вре́менно занята — не беда для теста.
            }
        }
    }
}
