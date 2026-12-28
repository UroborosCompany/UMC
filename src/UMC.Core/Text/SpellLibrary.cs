// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Text;

/// <summary>Где лежат словари Hunspell и как собрать из них проверку.</summary>
public static class SpellLibrary
{
    /// <summary>Переменная окружения: папка со словарями, для разработки и тестов.</summary>
    public const string DirectoryVariable = "UMC_DICT_DIR";

    /// <summary>Ищет папку со словарями: выбранная в настройках, переменная окружения, «dict» рядом с программой.</summary>
    /// <returns>null, если папки нигде нет.</returns>
    public static string? Folder(string? chosen = null)
    {
        string?[] folders =
        [
            chosen,
            Environment.GetEnvironmentVariable(DirectoryVariable),
            Path.Combine(AppContext.BaseDirectory, "dict"),
        ];
        return folders.FirstOrDefault(f => !string.IsNullOrEmpty(f) && Directory.Exists(f) && Directory.EnumerateFiles(f, "*.dic").Any());
    }

    /// <summary>Проверка со всеми словарями из папки и своими словами.</summary>
    /// <remarks>Свои слова читаются даже без словарей: имена и термины из настроек работают всегда.</remarks>
    public static SpellChecker Open(string? folder, IEnumerable<string> ownWords)
    {
        var one = folder ?? Folder();
        return new SpellChecker(one is null ? [] : HunspellDictionary.ReadFolder(one), ownWords);
    }
}
