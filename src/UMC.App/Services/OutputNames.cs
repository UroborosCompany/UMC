// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.App.Services;

/// <summary>Подбирает имя готового файла так, чтобы не затереть чужой.</summary>
/// <param name="reserved">Исходники и результаты других задач: их не заменяем никогда.</param>
public sealed class OutputNames(IEnumerable<string> reserved)
{
    private readonly HashSet<string> _reserved = new(reserved.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);

    // Windows разрешает 255 знаков, но нужен запас: к имени добавятся номер, язык субтитров и расширение.
    private const int LongestStem = 220;

    public static string Wanted(string source, string? folder, string extension)
    {
        var stem = Path.GetFileNameWithoutExtension(source);
        return Path.Combine(
            folder ?? Path.GetDirectoryName(Path.GetFullPath(source))!,
            (stem.Length > LongestStem ? stem[..LongestStem].TrimEnd(' ', '.') : stem) + "." + extension.TrimStart('.'));
    }

    /// <summary>Файл с таким именем уже есть, и его можно заменить.</summary>
    public bool WouldReplace(string path) => File.Exists(path) && !_reserved.Contains(Path.GetFullPath(path));

    /// <param name="replace">Заменить существующий файл, если он ничей.</param>
    /// <param name="sideFiles">Какие ещё файлы появятся рядом, например субтитры.</param>
    public string Take(string wanted, bool replace, Func<string, IEnumerable<string>> sideFiles)
    {
        var stem = Path.Combine(Path.GetDirectoryName(wanted)!, Path.GetFileNameWithoutExtension(wanted));
        var path = wanted;
        for (var number = 2; !IsFree(path) || !sideFiles(path).All(IsFree); number++)
        {
            path = $"{stem} ({number}){Path.GetExtension(wanted)}";
        }

        _reserved.UnionWith(sideFiles(path).Append(path).Select(Path.GetFullPath));
        return path;

        bool IsFree(string file) => !_reserved.Contains(Path.GetFullPath(file)) && (replace || !File.Exists(file));
    }
}
