// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Text;
using Xunit;

namespace UMC.Tests;

/// <summary>Проверка орфографии: словари Hunspell, свои слова, разбор текста, подсказки.</summary>
public sealed class SpellTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("UMC словарь ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Маленький словарь в папке: правила и основы пишутся прямо в тесте.</summary>
    private HunspellDictionary Make(string aff, string dic)
    {
        var affPath = Path.Combine(_folder, "test.aff");
        var dicPath = Path.Combine(_folder, "test.dic");
        File.WriteAllText(affPath, "SET UTF-8\n" + aff);
        File.WriteAllText(dicPath, dic);
        return Assert.IsType<HunspellDictionary>(HunspellDictionary.Read(affPath, dicPath));
    }

    [Fact]
    public void Words_are_found_by_stems_and_endings()
    {
        // «дом» с окончанием «-а» и «-ы», «кот» — как есть.
        var one = Make(
            "TRY абвгдежзийклмнопрстуфхцчшщыьэюя\nSFX A Y 2\nSFX A 0 а .\nSFX A 0 ы .\n",
            "2\nдом/A\nкот\n");

        Assert.True(one.IsCorrect("дом"));
        Assert.True(one.IsCorrect("дома"));
        Assert.True(one.IsCorrect("домы"));
        Assert.True(one.IsCorrect("кот"));
        Assert.False(one.IsCorrect("коты"));
        Assert.False(one.IsCorrect("длм"));
        Assert.Equal(2, one.Count);
    }

    [Fact]
    public void Ending_condition_and_strip_are_respected()
    {
        // Условие «[кг]» разрешает «-и» только после «к» и «г», а «ь» перед «-и» убирается.
        var one = Make(
            "SFX K Y 1\nSFX K 0 и [кг]\nSFX L Y 1\nSFX L ь и ь\n",
            "2\nзвук/K\nсоль/L\n");

        Assert.True(one.IsCorrect("звуки"));
        Assert.False(one.IsCorrect("столи"));
        Assert.True(one.IsCorrect("соли"));
        Assert.False(one.IsCorrect("сольи"));
        Assert.True(one.IsCorrect("соль"));
    }

    [Fact]
    public void Prefix_and_ending_are_joined_by_cross_rules()
    {
        var one = Make(
            "PFX P Y 1\nPFX P 0 пере .\nSFX S Y 1\nSFX S 0 ы .\n",
            "1\nход/PS\n");

        Assert.True(one.IsCorrect("ход"));
        Assert.True(one.IsCorrect("переход"));
        Assert.True(one.IsCorrect("ходы"));
        // Приставка и окончание вместе.
        Assert.True(one.IsCorrect("переходы"));

        // Без перекрёстного правила вместе они не собираются.
        var strict = Make(
            "PFX P N 1\nPFX P 0 пере .\nSFX S N 1\nSFX S 0 ы .\n",
            "1\nход/PS\n");
        Assert.True(strict.IsCorrect("переход"));
        Assert.True(strict.IsCorrect("ходы"));
        Assert.False(strict.IsCorrect("переходы"));
    }

    [Fact]
    public void Two_endings_in_a_row_are_understood()
    {
        var one = Make(
            "SFX A Y 1\nSFX A 0 ость .\nSFX B Y 1\nSFX B ь и ь\n",
            "1\nрад/AB\n");

        Assert.True(one.IsCorrect("радость"));
        Assert.True(one.IsCorrect("радости"));
        Assert.False(one.IsCorrect("радостьи"));
        Assert.False(one.IsCorrect("радостям"));
    }

    [Fact]
    public void Case_and_yo_are_forgiven()
    {
        var one = Make("SFX A Y 1\nSFX A 0 ы .\n", "2\nдом/A\nёлка\n");

        Assert.True(one.IsCorrect("Дом"));
        Assert.True(one.IsCorrect("ДОМ"));
        Assert.True(one.IsCorrect("Домы"));
        Assert.True(one.IsCorrect("домы"));
        Assert.True(one.IsCorrect("елка"));
        Assert.False(one.IsCorrect("домыы"));
    }

    [Fact]
    public void Forbidden_and_only_in_compound_words_are_left_out()
    {
        var one = Make(
            "FORBIDDENWORD !\nONLYINCOMPOUND c\n",
            "3\nдом\nдом/!\nход/c\n");

        Assert.False(one.IsCorrect("дом"));
        Assert.False(one.IsCorrect("ход"));
    }

    [Fact]
    public void Own_words_are_always_right()
    {
        var one = Make("", "1\nдом\n");
        var checker = new SpellChecker([one], ["Уроборос", "Смоленск"]);

        Assert.True(checker.IsCorrect("Уроборос"));
        Assert.True(checker.IsCorrect("уроборос"));
        Assert.Empty(checker.Check("Уроборос и дом"));
        Assert.Equal(["Смоленск", "Уроборос"], checker.Own.Order());
        Assert.Equal(["test"], checker.Names);
    }

    [Fact]
    public void Tags_numbers_and_short_words_are_not_checked()
    {
        var one = Make("", "4\nдом\nштук\nи\nпушкин\n");
        var checker = new SpellChecker([one], []);

        // Теги ASS, перенос, число, инициалы и односложные предлоги не считаются ошибками.
        Assert.Empty(checker.Check("{\\i1}дом{\\i0}\\N10 штук и"));
        Assert.Empty(checker.Check("А. Б. Пушкин"));
        Assert.Empty(checker.Check("5 < 7"));
        Assert.Single(checker.Check("длм"));
    }

    [Fact]
    public void Mistake_knows_where_it_stands()
    {
        var one = Make("", "7\nдом\nтут\nа\nтам\nкто\nто\nи\n");
        var checker = new SpellChecker([one], []);

        // «кто-то» проверяется по частям: дефис разделяет слова.
        var mistakes = checker.Check("Тут длм, а там кто-то и длм.");
        Assert.Equal(["длм", "длм"], mistakes.Select(m => m.Word));
        Assert.Equal([4, 24], mistakes.Select(m => m.Index));
        Assert.Equal([3, 3], mistakes.Select(m => m.Length));
        Assert.Equal("длм", "Тут длм, а там кто-то и длм.".Substring(24, 3));
    }

    [Fact]
    public void Suggestions_are_one_right_step_away()
    {
        var one = Make("TRY домктан", "2\nдом\nкот\n");

        var found = one.Suggest("длм");
        Assert.Contains("дом", found);
        Assert.DoesNotContain("длм", found);
        Assert.True(found.Count <= 8);

        // Перестановка букв — тоже одна правка.
        Assert.Contains("кот", one.Suggest("кто"));
    }

    [Fact]
    public void Empty_checker_says_so_instead_of_swearing_at_everything()
    {
        var checker = new SpellChecker([], []);

        Assert.True(checker.IsEmpty);
        Assert.Empty(checker.Check("длм длм длм"));
    }

    [Fact]
    public void Real_russian_and_english_dictionaries_are_in_place()
    {
        Assert.NotNull(SpellLibrary.Folder());
        var checker = SpellLibrary.Open(SpellLibrary.Folder(), []);
        Assert.Contains("ru_RU", checker.Names);
        Assert.Contains("en_US", checker.Names);

        Assert.True(checker.IsCorrect("Привет"));
        Assert.True(checker.IsCorrect("подъезд"));
        Assert.True(checker.IsCorrect("hello"));
        Assert.True(checker.IsCorrect("Подъезды"));

        var mistakes = checker.Check("Привет, превет и helo.");
        Assert.Equal(["превет", "helo"], mistakes.Select(m => m.Word));
        Assert.Contains("привет", mistakes[0].Suggestions, StringComparer.CurrentCultureIgnoreCase);
        Assert.Contains("hello", mistakes[1].Suggestions);
    }
}
