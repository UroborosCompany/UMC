// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Что открыто в части «Цвет».</summary>
public enum ColorPage
{
    Base,
    Wheels,
    Curves,
    Ready,
}

/// <summary>Часть «Цвет», выключение эффектов на время, свои пресеты и копирование эффектов.</summary>
public sealed partial class MontageViewModel
{
    private static readonly string[] TableFilter = [".cube"];

    // Эффекты, скопированные клавишами: их можно вставить в другой кусок.
    private (ClipEffects Effects, double Speed, EffectStack Stack)? _copiedEffects;

    // Пресет, который выбрали или только что сохранили: его и убирает кнопка «Удалить».
    private EffectPreset? _recentPreset;

    /// <summary>Экспозиция, баланс белого, виньетка и зерно.</summary>
    public IReadOnlyList<Knob> ColorKnobs { get; private set; } = [];

    public WheelKnob ShadowsWheel { get; private set; } = null!;
    public WheelKnob MidtonesWheel { get; private set; } = null!;
    public WheelKnob HighlightsWheel { get; private set; } = null!;
    public ToneCurve Curve { get; private set; } = null!;
    /// <summary>Основа, круги, кривые или готовые таблицы.</summary>
    public Picker ColorTab { get; private set; } = null!;

    public bool IsColorBase => ColorTab.Value is ColorPage.Base;
    public bool IsColorWheels => ColorTab.Value is ColorPage.Wheels;
    public bool IsColorCurves => ColorTab.Value is ColorPage.Curves;
    public bool IsColorReady => ColorTab.Value is ColorPage.Ready;

    public Picker Lut { get; private set; } = null!;
    public Picker Presets { get; private set; } = null!;
    public Knob SoundFadeIn { get; private set; } = null!;
    public Knob SoundFadeOut { get; private set; } = null!;

    /// <summary>Название выбранной таблицы цвета: у готовой – по-русски, у своей – имя файла.</summary>
    public string LutName => Lut.Value is string { Length: > 0 } value
        ? LutTables.IsBuiltIn(value) ? TableName(value) : Path.GetFileName(value)
        : Strings.MontageLutNone;

    /// <summary>Эффекты выключены, но настройки остались.</summary>
    public bool IsEffectsOff
    {
        get => Clip?.IsEffectsOff == true;
        set
        {
            if (Clip is { } clip && clip.IsEffectsOff != value)
            {
                EditClip(c => c with { IsEffectsOff = value }, nameof(IsEffectsOff));
            }
        }
    }

    /// <summary>Скопировать эффекты и скорость куска, чтобы повторить их на другом.</summary>
    [RelayCommand]
    private void CopyEffects()
    {
        if (Clip is { } clip)
        {
            _copiedEffects = (clip.Effects, clip.Speed, clip.EffectStack);
            _app.Show(Strings.MontageEffectsCopied);
        }
    }

    [RelayCommand]
    private void PasteEffects()
    {
        if (_copiedEffects is not { } copied)
        {
            _app.Show(Strings.MontageNoEffectsCopied);
            return;
        }

        // Стопка едет вместе с настройками: порядок и выключенные эффекты тоже повторяются.
        EditClip(
            c => (copied.Stack.IsEmpty ? c.WithEffects(copied.Effects) : c.WithStack(copied.Stack)) with { Speed = copied.Speed },
            nameof(PasteEffects));
        _app.Show(Strings.MontageEffectsPasted);
    }

    /// <summary>Свой файл таблицы цвета.</summary>
    [RelayCommand]
    private async Task PickLut()
    {
        if (await _app.PickFilesAsync(Strings.MontageLutPick, Strings.MontageLutFilter, TableFilter, several: false) is { Count: > 0 } paths)
        {
            UseLut(paths[0]);
        }
    }

    public void UseLut(string path) => Change(e => e with { Lut = path }, nameof(UseLut));

    /// <summary>Сохранить эффекты и скорость выбранного куска под своим названием.</summary>
    [RelayCommand]
    private async Task SavePreset()
    {
        if (Clip is not { } clip)
        {
            return;
        }

        var dialog = new DialogViewModel(Strings.MontagePresets)
        {
            InputLabel = Strings.MontagePresetName,
            Hint = Strings.MontagePresetHint,
        }.With("save", Strings.Save, isPrimary: true).With("cancel", Strings.Cancel);
        if (await _app.AskAsync(dialog) != "save" || dialog.Input.Trim() is not { Length: > 0 } name)
        {
            return;
        }

        var presets = _app.Settings.MontagePresets;
        presets.RemoveAll(p => p.Name == name);
        _recentPreset = new EffectPreset { Name = name, Effects = clip.Effects, Speed = clip.Speed };
        presets.Add(_recentPreset);
        ShowPresets(name);
        _app.Show(Texts.Fill(Strings.MontagePresetSaved, name));
    }

    /// <summary>Взять эффекты и скорость из своего пресета.</summary>
    public void UsePreset(EffectPreset preset)
    {
        _recentPreset = preset;
        EditClip(c => c with { Effects = preset.Effects, Speed = preset.Speed }, nameof(UsePreset));
        _app.Show(Texts.Fill(Strings.MontagePresetApplied, preset.Name));
    }

    [RelayCommand]
    private void RemovePreset()
    {
        // Убирается тот пресет, что выбран сейчас, иначе – только что применённый.
        if ((Presets.Value as EffectPreset ?? _recentPreset) is { } preset)
        {
            _app.Settings.MontagePresets.RemoveAll(p => p.Name == preset.Name);
            _recentPreset = null;
            ShowPresets(null);
            _app.Show(Texts.Fill(Strings.MontagePresetRemoved, preset.Name));
        }
    }

    /// <summary>Список пресетов собирается заново: их можно добавлять и убирать на ходу.</summary>
    private void ShowPresets(string? name)
    {
        var presets = _app.Settings.MontagePresets;
        Presets.Choices.Clear();
        Presets.Choices.Add(new Choice(null, Strings.MontagePresetNone));
        foreach (var preset in presets)
        {
            Presets.Choices.Add(new Choice(preset, preset.Name));
        }

        Presets.Choices.Add(new Choice(nameof(SavePreset), Strings.MontagePresetSave));
        Presets.Show(presets.FirstOrDefault(p => p.Name == name));
        OnPropertyChanged(nameof(HasPresets));
    }

    public bool HasPresets => _app.Settings.MontagePresets.Count > 0;

    /// <summary>Цвет настроен не так, как в исходном видео: есть что сбрасывать.</summary>
    public bool IsColorResetSeen => Clip?.Effects.IsColorChanged == true;

    private void CreateColor()
    {
        ColorKnobs =
        [
            new(Strings.MontageExposure, -100, 100, 5, Signed, v => Change(e => e with { Exposure = (int)v }, "Exposure")),
            new(Strings.MontageTemperature, -100, 100, 5, Signed, v => Change(e => e with { Temperature = (int)v }, "Temperature")),
            new(Strings.MontageTint, -100, 100, 5, Signed, v => Change(e => e with { Tint = (int)v }, "Tint")),
            new(Strings.MontageHue, -180, 180, 5, Signed, v => Change(e => e with { Hue = (int)v }, "Hue")),
            // Насыщенность и контраст – тоже цвет: на макете они стоят рядом с кружками.
            new(Strings.MontageSaturation, -100, 100, 1, Signed, v => Change(e => e with { Saturation = (int)v }, "Saturation")),
            new(Strings.MontageContrast, -100, 100, 1, Signed, v => Change(e => e with { Contrast = (int)v }, "Contrast")),
            new(Strings.MontageVignette, 0, 100, 5, Whole, v => Change(e => e with { Vignette = (int)v }, "Vignette")),
            new(Strings.MontageGrain, 0, 100, 5, Whole, v => Change(e => e with { Grain = (int)v }, "Grain")),
        ];
        ColorTab = new Picker(
            [
                new(ColorPage.Base, Strings.MontageColourBase), new(ColorPage.Wheels, Strings.MontageColourWheels),
                new(ColorPage.Curves, Strings.MontageColourCurves), new(ColorPage.Ready, Strings.MontageColourReady),
            ],
            ColorPage.Base,
            _ => ShowColorPage());
        ShadowsWheel = new WheelKnob(Strings.MontageShadows, (x, y) => Change(e => e with { Shadows = new ColorWheel(x, y) }, "Shadows"));
        MidtonesWheel = new WheelKnob(Strings.MontageMidtones, (x, y) => Change(e => e with { Midtones = new ColorWheel(x, y) }, "Midtones"));
        HighlightsWheel = new WheelKnob(Strings.MontageHighlights, (x, y) => Change(e => e with { Highlights = new ColorWheel(x, y) }, "Highlights"));
        Curve = new ToneCurve(Strings.MontageCurve, (shadows, lights) => Change(e => e with { CurveShadows = shadows, CurveLights = lights }, "Curve"));

        List<Choice> tables = [new("", Strings.MontageLutNone)];
        tables.AddRange(LutTables.Keys.Order().Select(key => (Choice)new TileChoice(key, TableName(key), tables.Count)));
        tables.Add(new Choice(nameof(PickLut), Strings.MontageLutOwn));
        Lut = new Picker(tables, "", _ => ChooseTable());
        Presets = new Picker([new Choice(null, Strings.MontagePresetNone)], null, _ => TakePreset());
        SoundFadeIn = new Knob(Strings.MontageSoundFadeIn, 0, 60, 0.5, Fade, v => Change(e => e with { SoundFadeIn = TimeSpan.FromSeconds(v) }, "SoundFadeIn"));
        SoundFadeOut = new Knob(Strings.MontageSoundFadeOut, 0, 60, 0.5, Fade, v => Change(e => e with { SoundFadeOut = TimeSpan.FromSeconds(v) }, "SoundFadeOut"));

        static string Whole(double value) => value.ToString("0", CultureInfo.CurrentCulture);
        static string Signed(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture);
        static string Fade(double value) => value == 0 ? Strings.MontageFadeNone : Texts.Fill(Strings.Seconds, value.ToString("0.0", CultureInfo.CurrentCulture));
    }

    private void ShowColorPage()
    {
        OnPropertyChanged(nameof(IsColorBase));
        OnPropertyChanged(nameof(IsColorWheels));
        OnPropertyChanged(nameof(IsColorCurves));
        OnPropertyChanged(nameof(IsColorReady));
    }

    /// <summary>Название готовой таблицы цвета.</summary>
    private static string TableName(string key) => key switch
    {
        "cinema" => Strings.MontageLutCinema,
        "warm" => Strings.MontageLutWarm,
        "cold" => Strings.MontageLutCold,
        "retro" => Strings.MontageLutRetro,
        "night" => Strings.MontageLutNight,
        "soft" => Strings.MontageLutSoft,
        "punch" => Strings.MontageLutPunch,
        _ => Strings.MontageLutBleach,
    };

    private void ChooseTable()
    {
        if (Lut.Value is nameof(PickLut))
        {
            _ = PickLutCommand.ExecuteAsync(null);
        }
        else
        {
            Change(e => e with { Lut = Lut.Value as string ?? "" }, "Lut");
        }
    }

    private void TakePreset()
    {
        if (Presets.Value is EffectPreset preset)
        {
            UsePreset(preset);
        }
        else if (Presets.Value is nameof(SavePreset))
        {
            _ = SavePresetCommand.ExecuteAsync(null);
        }
    }

    /// <summary>К следующей метке; после последней – к первой.</summary>
    [RelayCommand]
    private void NextMark() => JumpMark(1);

    /// <summary>К предыдущей метке; перед первой – к последней.</summary>
    [RelayCommand]
    private void PrevMark() => JumpMark(-1);

    private void JumpMark(int step)
    {
        var marks = _montage.Marks.Select(m => m.At.TotalSeconds).Order().ToList();
        if (marks.Count > 0)
        {
            var now = Player.Position;
            var place = step > 0
                ? marks.FirstOrDefault(t => t > now + 0.05, marks[0])
                : marks.LastOrDefault(t => t < now - 0.05, marks[^1]);
            Player.Seek(place);
            Timeline.Show(Player.Position);
        }
    }

    /// <summary>Сбросить только цвет, не трогая остальные эффекты куска.</summary>
    [RelayCommand]
    private void ResetColor() => Change(e => e.WithoutColor(), nameof(ResetColor));

    /// <summary>Показать в настройках всё, что относится к цвету куска.</summary>
    private void ShowColor(MontageClip clip)
    {
        var effects = clip.Effects;
        int[] values =
        [
            effects.Exposure, effects.Temperature, effects.Tint, effects.Hue,
            effects.Saturation, effects.Contrast, effects.Vignette, effects.Grain,
        ];
        foreach (var (knob, value) in ColorKnobs.Zip(values))
        {
            knob.Show(value);
        }

        ShadowsWheel.Show(effects.Shadows);
        MidtonesWheel.Show(effects.Midtones);
        HighlightsWheel.Show(effects.Highlights);
        Curve.Show(effects.CurveShadows, effects.CurveLights);
        ShowLut(effects.Lut);
        SoundFadeIn.Show(effects.SoundFadeIn.TotalSeconds);
        SoundFadeOut.Show(effects.SoundFadeOut.TotalSeconds);
        OnPropertyChanged(nameof(IsEffectsOff));

        // Выключенные эффекты не мешают видеть, что настроено, но менять их нельзя.
        foreach (var knob in ColorKnobs)
        {
            knob.IsEnabled = !clip.IsEffectsOff;
        }

        foreach (var wheel in (WheelKnob[])[ShadowsWheel, MidtonesWheel, HighlightsWheel])
        {
            wheel.IsEnabled = !clip.IsEffectsOff;
        }

        Lut.IsEnabled = !clip.IsEffectsOff;
        // Выбранный пресет – это действие, а не состояние куска: следующий выбор не должен упираться в тот же пункт.
        Presets.Show(null);
        OnPropertyChanged(nameof(LutName));
        OnPropertyChanged(nameof(IsColorResetSeen));
    }

    /// <summary>Таблица цвета в списке: своя добавляется в него, если её там ещё нет.</summary>
    private void ShowLut(string lut)
    {
        if (lut.Length > 0 && !LutTables.IsBuiltIn(lut) && !Lut.Choices.Any(c => Equals(c.Value, lut)))
        {
            Lut.Choices.Insert(Lut.Choices.Count - 1, new TileChoice(lut, Path.GetFileName(lut), Lut.Choices.Count - 2));
        }

        Lut.Show(lut);
    }
}
