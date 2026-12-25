// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;

namespace UMC.Core.Montages;

/// <summary>Цвет куска: экспозиция, баланс белого, кружки, кривая яркости, виньетка, зерно и таблица цвета.</summary>
internal static partial class MontageGraph
{
    // Насколько сильно кружок сдвигает цвет: 100 делений – это заметный, но ещё не испорченный кадр.
    private const double WheelScale = 220;

    /// <summary>Фильтры цвета по порядку: сначала свет, потом баланс белого и кружки, затем кривая и украшения.</summary>
    public static IReadOnlyList<string> Colour(ClipEffects effects)
    {
        List<string> filters = [];
        if (effects.Exposure != 0)
        {
            filters.Add($"exposure=exposure={Number(effects.Exposure / 50.0)}");
        }

        if (effects.Temperature != 0)
        {
            // Теплее – меньше кельвинов: 6500 считается дневным светом.
            var kelvin = Math.Clamp(6500 - (effects.Temperature * 30), 2000, 12000);
            filters.Add($"colortemperature=temperature={Number(kelvin)}:pl=1");
        }

        if (Balance(effects) is { } balance)
        {
            filters.Add(balance);
        }

        if (effects.Hue != 0)
        {
            filters.Add($"hue=h={Number(effects.Hue)}");
        }

        if (Curve(effects) is { } curve)
        {
            filters.Add(curve);
        }

        if (effects.Vignette > 0)
        {
            filters.Add($"vignette=angle={Number(0.3 + (effects.Vignette * 0.0085))}");
        }

        if (effects.Grain > 0)
        {
            filters.Add($"noise=alls={Number(Math.Max(1, effects.Grain / 3.0))}:allf=t+u");
        }

        return filters;
    }

    /// <summary>Таблица цвета: готоя записывается во временный файл, своя берётся как есть.</summary>
    /// <returns>null, если таблицы нет или её не удалось прочитать.</returns>
    public static string? Table(string lut) => LutTables.PathFor(lut) is { Length: > 0 } path
        ? $"lut3d=file={FfmpegCommand.EscapeForFilter(path)}"
        : null;

    /// <summary>Кружки и оттенок баланса белого одним фильтром: так цвет считается за один проход.</summary>
    private static string? Balance(ClipEffects effects)
    {
        if (effects.Shadows.IsNone && effects.Midtones.IsNone && effects.Highlights.IsNone && effects.Tint == 0)
        {
            return null;
        }

        var (tint, shadows, midtones, highlights) = (effects.Tint / WheelScale, effects.Shadows, effects.Midtones, effects.Highlights);
        return "colorbalance="
            + $"rs={Number((shadows.X / WheelScale) + (Math.Max(0, -shadows.Y) / WheelScale))}"
            + $":gs={Number((shadows.Y / WheelScale) + (tint * 0.6))}"
            + $":bs={Number((-shadows.X / WheelScale) + (Math.Max(0, -shadows.Y) / WheelScale))}"
            + $":rm={Number((midtones.X / WheelScale) + (Math.Max(0, -midtones.Y) / WheelScale))}"
            + $":gm={Number((midtones.Y / WheelScale) + tint)}"
            + $":bm={Number((-midtones.X / WheelScale) + (Math.Max(0, -midtones.Y) / WheelScale))}"
            + $":rh={Number((highlights.X / WheelScale) + (Math.Max(0, -highlights.Y) / WheelScale))}"
            + $":gh={Number((highlights.Y / WheelScale) + (tint * 0.6))}"
            + $":bh={Number((-highlights.X / WheelScale) + (Math.Max(0, -highlights.Y) / WheelScale))}"
            + ":pl=1";
    }

    /// <summary>Кривая яркости: две точки, тёмные и светлые места кадра. Середина и концы остаются на месте.</summary>
    private static string? Curve(ClipEffects effects)
    {
        if (effects.CurveShadows == 0 && effects.CurveLights == 0)
        {
            return null;
        }

        var dark = Math.Clamp(0.25 + (effects.CurveShadows / 500.0), 0.05, 0.45);
        var light = Math.Clamp(0.75 + (effects.CurveLights / 500.0), 0.55, 0.95);
        return $"curves=all='0/0 0.25/{Number(dark)} 0.5/0.5 0.75/{Number(light)} 1/1'";
    }
}
