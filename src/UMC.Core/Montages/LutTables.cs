// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;

namespace UMC.Core.Montages;

/// <summary>
/// Готовые таблицы цвета. Каждая описана формулой, а в файл .cube записывается, только когда понадобилась:
/// так они ничего не занимают ни в программе, ни в проекте, а выглядят одинаково в просмотре и в готовом ролике.
/// </summary>
public static class LutTables
{
    // Меняется вместе с формулами: старые файлы после обновления программы не подойдут.
    private const int Version = 1;

    // Столько точек по каждой стороне. Больше – точнее, но файл растёт в кубе.
    private const int Size = 17;

    private static readonly Lock Gate = new();

    private static readonly Dictionary<string, Func<double, double, double, (double R, double G, double B)>> Looks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cinema"] = (r, g, b) => Grade(r, g, b, curve: 0.28, contrast: 1.06, saturation: 1.05, warm: 0.07, teal: 0.07),
        ["warm"] = (r, g, b) => Grade(r, g, b, curve: 0.1, contrast: 1.03, saturation: 1.08, warm: 0.1, teal: 0),
        ["cold"] = (r, g, b) => Grade(r, g, b, curve: 0.1, contrast: 1.04, saturation: 1.02, warm: -0.1, teal: 0.04),
        ["retro"] = (r, g, b) => Grade((r * 0.92) + 0.06, (g * 0.9) + 0.05, (b * 0.82) + 0.05, curve: -0.06, contrast: 0.96, saturation: 0.8, warm: 0.06, teal: 0),
        ["night"] = (r, g, b) => Grade(r * 0.86, g * 0.9, b * 1.02, curve: 0.12, contrast: 1.12, saturation: 0.72, warm: -0.05, teal: 0.1),
        ["soft"] = (r, g, b) => Grade(r * 0.9 + 0.06, g * 0.9 + 0.06, b * 0.92 + 0.06, curve: -0.12, contrast: 0.94, saturation: 0.95, warm: 0.03, teal: 0),
        ["punch"] = (r, g, b) => Grade(r, g, b, curve: 0.34, contrast: 1.16, saturation: 1.22, warm: 0.02, teal: 0),
        ["bleach"] = (r, g, b) => Grade(r, g, b, curve: 0.2, contrast: 1.28, saturation: 0.34, warm: 0.02, teal: 0.02),
    };

    /// <summary>Имена готовых таблиц по порядку: их показывает список в программе.</summary>
    public static IReadOnlyList<string> Keys { get; } = ["cinema", "warm", "cold", "retro", "night", "soft", "punch", "bleach"];

    /// <summary>Это имя готовой таблицы, а не путь к своему файлу.</summary>
    public static bool IsBuiltIn(string lut) => lut.Length > 0 && !lut.Contains('/') && !lut.Contains('\\') && Looks.ContainsKey(lut);

    /// <summary>Таблицу можно применить: готовая известна или свой файл на месте.</summary>
    public static bool Exists(string lut) => IsBuiltIn(lut) || (lut.Length > 0 && File.Exists(lut));

    /// <summary>Путь к файлу .cube для ffmpeg. Готовая таблица записывается во временную папку при первом обращении.</summary>
    /// <returns>Пусто, если таблицы нет или файл записать не удалось.</returns>
    public static string PathFor(string lut)
    {
        if (!IsBuiltIn(lut))
        {
            return lut.Length > 0 && File.Exists(lut) ? lut : "";
        }

        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "UMC", "luts");
            var path = Path.Combine(folder, $"{lut.ToLowerInvariant()}-{Version}.cube");
            lock (Gate)
            {
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(path, Text(lut));
                }
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Содержимое файла .cube.</summary>
    /// <exception cref="ArgumentException">Такой готовой таблицы нет.</exception>
    public static string Text(string key)
    {
        if (!Looks.TryGetValue(key, out var look))
        {
            throw new ArgumentException($"Unknown table: {key}", nameof(key));
        }

        var text = new StringBuilder();
        text.Append("# UMC ").Append(key.ToLowerInvariant()).Append(' ').Append(Version).Append('\n');
        text.Append("TITLE \"UMC ").Append(key.ToLowerInvariant()).Append("\"\n");
        text.Append("LUT_3D_SIZE ").Append(Size).Append('\n');
        text.Append("DOMAIN_MIN 0 0 0\nDOMAIN_MAX 1 1 1\n");
        // В файлах .cube красный меняется быстрее всех.
        for (var b = 0; b < Size; b++)
        {
            for (var g = 0; g < Size; g++)
            {
                for (var r = 0; r < Size; r++)
                {
                    var (x, y, z) = look(r / (double)(Size - 1), g / (double)(Size - 1), b / (double)(Size - 1));
                    text.Append(Number(x)).Append(' ').Append(Number(y)).Append(' ').Append(Number(z)).Append('\n');
                }
            }
        }

        return text.ToString();

        static string Number(double value) => Math.Clamp(value, 0, 1).ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>Цвет, приведенный к нужному виду: кривая, контраст, насыщенность и уход в тёплое или холодное.</summary>
    private static (double R, double G, double B) Grade(double r, double g, double b, double curve, double contrast, double saturation, double warm, double teal)
    {
        (r, g, b) = (Curve(r, curve), Curve(g, curve), Curve(b, curve));
        (r, g, b) = (Contrast(r, contrast), Contrast(g, contrast), Contrast(b, contrast));
        var gray = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
        (r, g, b) = (gray + ((r - gray) * saturation), gray + ((g - gray) * saturation), gray + ((b - gray) * saturation));
        // Тёплый цвет прибавляем светлым местам, холодный – тёмным: так получается знакомый киношный контраст.
        var light = Curve(gray, 0.2);
        (r, g, b) = (r + (warm * light) - (teal * 0.6 * (1 - light)), g + (teal * 0.25 * (1 - light)), b - (warm * light) + (teal * (1 - light)));
        return (Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1));

        static double Curve(double value, double strength)
        {
            var smooth = value * value * (3 - (2 * value));
            return Math.Clamp(value + ((smooth - value) * strength * 2), 0, 1);
        }

        static double Contrast(double value, double strength) => Math.Clamp(((value - 0.5) * strength) + 0.5, 0, 1);
    }
}
