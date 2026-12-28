// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Montages;

/// <summary>Что за эффект лежит в стопке куска.</summary>
public enum EffectKind
{
    /// <summary>Основа: поворот, отражение, увеличение, яркость, контраст, насыщенность, резкость, цвет.</summary>
    Picture,

    /// <summary>Таблица цвета.</summary>
    Lut,

    /// <summary>Затемнение краёв кадра.</summary>
    Vignette,

    /// <summary>Плёночное зерно.</summary>
    Grain,

    /// <summary>Убрать шум картинки.</summary>
    Denoise,

    /// <summary>Надпись поверх куска.</summary>
    Caption,

    /// <summary>Движение куска по ходу времени.</summary>
    Motion,

    /// <summary>Громкость.</summary>
    Volume,

    /// <summary>Частоты: пять полос.</summary>
    Equalizer,

    /// <summary>Убрать шум звука.</summary>
    NoiseReduction,

    /// <summary>Сгладить тихое и громкое.</summary>
    Evenness,

    /// <summary>Плавное появление и уход звука.</summary>
    Fades,
}

/// <summary>Один эффект в стопке куска.</summary>
public sealed record EffectItem
{
    public EffectItem()
    {
    }

    public EffectItem(EffectKind kind, ClipEffects settings)
    {
        Kind = kind;
        Settings = settings;
    }

    public EffectKind Kind { get; init; }

    /// <summary>Эффект включён; выключенный лежит в стопке, но ничего не меняет.</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>Настройки этого эффекта; поля чужих эффектов в них не используются.</summary>
    public ClipEffects Settings { get; init; } = ClipEffects.None;

    /// <summary>Эффект относится к звуку, а не к картинке.</summary>
    public bool IsAudio => EffectKinds.IsAudio(Kind);

    /// <summary>Новый эффект с такими настройками.</summary>
    public static EffectItem Of(EffectKind kind, ClipEffects settings) => new(kind, settings);
}

/// <summary>Что можно делать со стопкой эффектов.</summary>
public static class EffectKinds
{
    /// <summary>Все виды по порядку: сначала картинка, потом звук.</summary>
    public static IReadOnlyList<EffectKind> All { get; } =
    [
        EffectKind.Picture, EffectKind.Lut, EffectKind.Vignette, EffectKind.Grain, EffectKind.Denoise,
        EffectKind.Caption, EffectKind.Motion,
        EffectKind.Volume, EffectKind.Equalizer, EffectKind.NoiseReduction, EffectKind.Evenness, EffectKind.Fades,
    ];

    /// <summary>Эффект относится к звуку.</summary>
    public static bool IsAudio(EffectKind kind) => kind is EffectKind.Volume or EffectKind.Equalizer
        or EffectKind.NoiseReduction or EffectKind.Evenness or EffectKind.Fades;

    /// <summary>Взять из набора только те поля, что принадлежат этому эффекту.</summary>
    public static ClipEffects Take(EffectKind kind, ClipEffects source) => kind switch
    {
        EffectKind.Picture => new ClipEffects
        {
            Turn = source.Turn,
            Mirror = source.Mirror,
            Zoom = source.Zoom,
            Brightness = source.Brightness,
            Contrast = source.Contrast,
            Saturation = source.Saturation,
            Sharpness = source.Sharpness,
            Style = source.Style,
            Exposure = source.Exposure,
            Temperature = source.Temperature,
            Tint = source.Tint,
            Hue = source.Hue,
            Shadows = source.Shadows,
            Midtones = source.Midtones,
            Highlights = source.Highlights,
            CurveShadows = source.CurveShadows,
            CurveLights = source.CurveLights,
        },
        EffectKind.Lut => new ClipEffects { Lut = source.Lut },
        EffectKind.Vignette => new ClipEffects { Vignette = source.Vignette },
        EffectKind.Grain => new ClipEffects { Grain = source.Grain },
        EffectKind.Denoise => new ClipEffects { Denoise = source.Denoise },
        EffectKind.Caption => new ClipEffects { Caption = source.Caption },
        EffectKind.Motion => new ClipEffects { Motion = source.Motion },
        EffectKind.Volume => new ClipEffects { Volume = source.Volume },
        EffectKind.Equalizer => new ClipEffects
        {
            EqLow = source.EqLow,
            EqLowMid = source.EqLowMid,
            EqMid = source.EqMid,
            EqHighMid = source.EqHighMid,
            EqHigh = source.EqHigh,
        },
        EffectKind.NoiseReduction => new ClipEffects { AudioNoise = source.AudioNoise },
        EffectKind.Evenness => new ClipEffects { IsAudioEvened = source.IsAudioEvened },
        EffectKind.Fades => new ClipEffects { SoundFadeIn = source.SoundFadeIn, SoundFadeOut = source.SoundFadeOut },
        _ => ClipEffects.None,
    };

    /// <summary>Положить поля этого эффекта в общий набор, остальное не трогать.</summary>
    public static ClipEffects Put(ClipEffects target, EffectKind kind, ClipEffects source) => kind switch
    {
        EffectKind.Picture => target with
        {
            Turn = source.Turn,
            Mirror = source.Mirror,
            Zoom = source.Zoom,
            Brightness = source.Brightness,
            Contrast = source.Contrast,
            Saturation = source.Saturation,
            Sharpness = source.Sharpness,
            Style = source.Style,
            Exposure = source.Exposure,
            Temperature = source.Temperature,
            Tint = source.Tint,
            Hue = source.Hue,
            Shadows = source.Shadows,
            Midtones = source.Midtones,
            Highlights = source.Highlights,
            CurveShadows = source.CurveShadows,
            CurveLights = source.CurveLights,
        },
        EffectKind.Lut => target with { Lut = source.Lut },
        EffectKind.Vignette => target with { Vignette = source.Vignette },
        EffectKind.Grain => target with { Grain = source.Grain },
        EffectKind.Denoise => target with { Denoise = source.Denoise },
        EffectKind.Caption => target with { Caption = source.Caption },
        EffectKind.Motion => target with { Motion = source.Motion },
        EffectKind.Volume => target with { Volume = source.Volume },
        EffectKind.Equalizer => target with
        {
            EqLow = source.EqLow,
            EqLowMid = source.EqLowMid,
            EqMid = source.EqMid,
            EqHighMid = source.EqHighMid,
            EqHigh = source.EqHigh,
        },
        EffectKind.NoiseReduction => target with { AudioNoise = source.AudioNoise },
        EffectKind.Evenness => target with { IsAudioEvened = source.IsAudioEvened },
        EffectKind.Fades => target with { SoundFadeIn = source.SoundFadeIn, SoundFadeOut = source.SoundFadeOut },
        _ => target,
    };

    /// <summary>
    /// С чем эффект встаёт в стопку: значения подобраны так, чтобы сразу было видно,
    /// что он делает. Пустые настройки выглядели как «эффект не применился».
    /// </summary>
    public static ClipEffects Starter(EffectKind kind) => kind switch
    {
        EffectKind.Picture => new ClipEffects { Brightness = 10 },
        EffectKind.Vignette => new ClipEffects { Vignette = 40 },
        EffectKind.Grain => new ClipEffects { Grain = 20 },
        EffectKind.Denoise => new ClipEffects { Denoise = 30 },
        EffectKind.Caption => new ClipEffects { Caption = new MontageCaption(CaptionStart) },
        EffectKind.NoiseReduction => new ClipEffects { AudioNoise = 40 },
        EffectKind.Evenness => new ClipEffects { IsAudioEvened = true },
        EffectKind.Fades => new ClipEffects { SoundFadeIn = TimeSpan.FromSeconds(1), SoundFadeOut = TimeSpan.FromSeconds(1) },
        _ => Take(kind, ClipEffects.None),
    };

    // Подпись нового эффекта «Надпись»: сразу видно, что он делает.
    private const string CaptionStart = "Надпись";

    /// <summary>Настройки этого эффекта хоть что-то меняют.</summary>
    public static bool IsSet(EffectKind kind, ClipEffects settings) => kind switch
    {
        EffectKind.Picture => settings.Turn != 0 || settings.Mirror || settings.Zoom != 100
            || settings.Brightness != 0 || settings.Contrast != 0 || settings.Saturation != 0
            || settings.Sharpness != 0 || settings.Style != PictureStyle.None
            || settings.IsColorChanged,
        EffectKind.Lut => settings.Lut.Length > 0,
        EffectKind.Vignette => settings.Vignette != 0,
        EffectKind.Grain => settings.Grain != 0,
        EffectKind.Denoise => settings.Denoise != 0,
        EffectKind.Caption => settings.Caption is not null,
        EffectKind.Motion => settings.Motion.IsChanged,
        EffectKind.Volume => settings.Volume != 100,
        EffectKind.Equalizer => settings.IsEqChanged,
        EffectKind.NoiseReduction => settings.AudioNoise != 0,
        EffectKind.Evenness => settings.IsAudioEvened,
        EffectKind.Fades => settings.SoundFadeIn > TimeSpan.Zero || settings.SoundFadeOut > TimeSpan.Zero,
        _ => false,
    };
}

/// <summary>Стопка эффектов куска: сверху вниз — порядок применения.</summary>
public sealed record EffectStack
{
    /// <summary>Стопка без эффектов.</summary>
    public static EffectStack Empty { get; } = new();

    public EffectStack()
    {
    }

    public EffectStack(IReadOnlyList<EffectItem> items) => Items = items ?? [];

    /// <summary>Эффекты по порядку применения.</summary>
    public IReadOnlyList<EffectItem> Items { get; init; } = [];

    public int Count => Items.Count;

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Сколько эффектов картинки.</summary>
    public int VideoCount => Items.Count(i => !i.IsAudio);

    /// <summary>Сколько эффектов звука.</summary>
    public int AudioCount => Items.Count(i => i.IsAudio);

    /// <summary>Эффекты картинки или звука по порядку.</summary>
    public IReadOnlyList<EffectItem> Side(bool audio) => [.. Items.Where(i => i.IsAudio == audio)];

    /// <summary>Где лежит эффект этого вида; −1, если его нет.</summary>
    public int IndexOf(EffectKind kind) => Items.ToList().FindIndex(i => i.Kind == kind);

    /// <summary>
    /// Догнать стопку за правкой настроек: у изменившихся групп эффект появляется в стопке
    /// (или обновляет свои настройки), остальные эффекты не трогаются. Порядок сохраняется.
    /// </summary>
    public EffectStack Sync(ClipEffects before, ClipEffects after)
    {
        before ??= ClipEffects.None;
        after ??= ClipEffects.None;
        var stack = this;
        foreach (var kind in EffectKinds.All)
        {
            var was = EffectKinds.Take(kind, before);
            var now = EffectKinds.Take(kind, after);
            if (was == now)
            {
                continue;
            }

            var index = stack.IndexOf(kind);
            stack = index < 0
                ? EffectKinds.IsSet(kind, now) ? stack.Add(EffectItem.Of(kind, now)) : stack
                : EffectKinds.IsSet(kind, now) ? stack.WithSettings(index, now) : stack.RemoveAt(index);
        }

        return stack;
    }

    /// <summary>Добавить эффект в конец.</summary>
    public EffectStack Add(EffectItem item) => this with { Items = [.. Items, item] };

    /// <summary>Вставить эффект на место; место за пределами стопки — в конец.</summary>
    public EffectStack Insert(int index, EffectItem item)
    {
        var at = Math.Clamp(index, 0, Items.Count);
        return this with { Items = [.. Items.Take(at), item, .. Items.Skip(at)] };
    }

    /// <summary>Убрать эффект с места.</summary>
    public EffectStack RemoveAt(int index) => index >= 0 && index < Items.Count
        ? this with { Items = [.. Items.Where((_, i) => i != index)] }
        : this;

    /// <summary>Переставить эффект; порядок — порядок применения.</summary>
    public EffectStack Move(int from, int to)
    {
        if (from < 0 || from >= Items.Count)
        {
            return this;
        }

        var list = Items.ToList();
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), item);
        return this with { Items = list };
    }

    /// <summary>Включить или выключить эффект, не теряя его настроек.</summary>
    public EffectStack WithEnabled(int index, bool enabled) => index >= 0 && index < Items.Count
        ? this with { Items = [.. Items.Select((item, i) => i == index ? item with { IsEnabled = enabled } : item)] }
        : this;

    /// <summary>Заменить настройки эффекта.</summary>
    public EffectStack WithSettings(int index, ClipEffects settings) => index >= 0 && index < Items.Count
        ? this with { Items = [.. Items.Select((item, i) => i == index ? item with { Settings = settings } : item)] }
        : this;

    /// <summary>Свести стопку в один набор настроек: выключенные эффекты пропускаются, нижние перекрывают верхние.</summary>
    public ClipEffects Merge()
    {
        var result = ClipEffects.None;
        foreach (var item in Items)
        {
            if (item.IsEnabled)
            {
                result = EffectKinds.Put(result, item.Kind, item.Settings);
            }
        }

        return result;
    }

    /// <summary>Разложить прежний плоский набор в стопку: по одному эффекту на каждую группу настроек.</summary>
    public static EffectStack From(ClipEffects settings)
    {
        settings ??= ClipEffects.None;
        var items = All.Select(kind => EffectItem.Of(kind, EffectKinds.Take(kind, settings)))
            .Where(item => EffectKinds.IsSet(item.Kind, item.Settings))
            .ToList();
        return items.Count == 0 ? Empty : new EffectStack(items);
    }

    private static IReadOnlyList<EffectKind> All => EffectKinds.All;
}
