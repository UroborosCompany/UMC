// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Часть «Цвет» в настоящем окне: ползунки, кружки, таблицы, пресеты и удобства.</summary>
public sealed class ColorWindowTests(NumberedClips clips) : WindowTests, IClassFixture<NumberedClips>
{
    [AvaloniaFact]
    public async Task Colour_part_changes_the_clip()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        Pick(montage.Part, EffectsPart.Color);
        Assert.True(montage.IsColorPart);
        Assert.True(montage.IsLookPart);
        // Восемь готовых таблиц, «без таблицы» и свой файл.
        Assert.Equal(10, montage.Lut.Choices.Count);
        Assert.Equal(Strings.MontageLutNone, montage.LutName);

        // У каждого из 48 переходов своё название: ни один не остался «Размытием» по умолчанию.
        Assert.Equal(48, montage.Transition.Choices.Count);
        Assert.Equal(48, montage.Transition.Choices.Select(c => c.Text).Distinct().Count());
        Assert.Equal(Strings.TransitionFadeSlow, montage.Transition.Find(TransitionKind.FadeSlow).Text);
        Assert.Equal(Strings.TransitionWipeBottomRight, montage.Transition.Find(TransitionKind.WipeBottomRight).Text);

        // Ползунки цвета меняют только цвет: свет, баланс белого, насыщенность, виньетка и зерно.
        Assert.Equal(8, montage.ColorKnobs.Count);
        Assert.True(montage.IsColorBase);
        Pick(montage.ColorTab, ColorPage.Wheels);
        Assert.True(montage.IsColorWheels);
        Assert.False(montage.IsColorBase);
        Pick(montage.ColorTab, ColorPage.Curves);
        Assert.True(montage.IsColorCurves);
        Pick(montage.ColorTab, ColorPage.Ready);
        Assert.True(montage.IsColorReady);
        Pick(montage.ColorTab, ColorPage.Base);
        montage.ColorKnobs[0].Value = 40;
        Assert.Equal(40, montage.Clip!.Effects.Exposure);
        montage.ColorKnobs[1].Value = -30;
        Assert.Equal(-30, montage.Clip.Effects.Temperature);
        montage.ColorKnobs[4].Value = 35;
        Assert.Equal(35, montage.Clip.Effects.Saturation);
        // Насыщенность есть и в части «Картинка»: для проверки точек ниже возвращаем её как было.
        montage.ColorKnobs[4].Value = 0;
        Assert.Equal(100, montage.Clip.Effects.Zoom);
        Assert.Equal(PictureStyle.None, montage.Clip.Effects.Style);

        // Кружки и кривая.
        montage.ShadowsWheel.X = 40;
        montage.ShadowsWheel.Y = -20;
        Assert.Equal(new ColorWheel(40, -20), montage.Clip.Effects.Shadows);
        Assert.NotEqual("—", montage.ShadowsWheel.Text);
        montage.MidtonesWheel.Reset();
        montage.Curve.Shadows = -60;
        montage.Curve.Lights = 30;
        Assert.Equal((-60, 30), (montage.Clip.Effects.CurveShadows, montage.Clip.Effects.CurveLights));

        // Таблица цвета.
        Pick(montage.Lut, "warm");
        Assert.Equal("warm", montage.Clip.Effects.Lut);
        Assert.Equal(Strings.MontageLutWarm, montage.LutName);
        Assert.True(montage.Part.Find(EffectsPart.Color).IsMarked);
        // В части «Картинка» цвет не отмечается: у каждой части своя точка.
        Assert.False(montage.Part.Find(EffectsPart.Picture).IsMarked);
        Assert.True(montage.CanCompare);
        Assert.True(montage.IsColorResetSeen);

        // Правка отменяется, а «Сбросить цвет» убирает только цвет.
        montage.UndoCommand.Execute(null);
        Assert.Equal("", montage.Clip!.Effects.Lut);
        montage.RedoCommand.Execute(null);
        Assert.Equal("warm", montage.Clip!.Effects.Lut);
        montage.ResetColorCommand.Execute(null);
        Assert.Equal(ClipEffects.None, montage.Clip!.Effects);
        Assert.False(montage.IsColorResetSeen);

        window.Close();
        await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
        ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
        _ = main;
    }

    [AvaloniaFact]
    public async Task Effects_are_copied_turned_off_and_kept_as_presets()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        Pick(montage.Part, EffectsPart.Color);

        // Копируем эффекты первого куска и вставляем во второй.
        montage.ColorKnobs[0].Value = 55;
        Pick(montage.Lut, "cinema");
        montage.Select(0);
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Alt);
        montage.Select(1);
        Assert.Equal(0, montage.Clip!.Effects.Exposure);
        window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Alt);
        Assert.Equal(55, montage.Clip!.Effects.Exposure);
        Assert.Equal("cinema", montage.Clip.Effects.Lut);

        // Выключить на время: настройки на месте, картинка исходная.
        montage.IsEffectsOff = true;
        Assert.True(montage.Clip!.IsEffectsOff);
        Assert.Equal(ClipEffects.None, montage.Clip.Applied);
        Assert.Equal(55, montage.Clip.Effects.Exposure);
        Assert.False(montage.ColorKnobs[0].IsEnabled);
        montage.IsEffectsOff = false;
        Assert.True(montage.ColorKnobs[0].IsEnabled);

        // Свой пресет: имя спрашивают в диалоге.
        var saving = montage.SavePresetCommand.ExecuteAsync(null);
        await WaitAsync(() => main.App.Dialog is not null);
        var dialog = main.App.Dialog!;
        dialog.Input = "Мой цвет";
        dialog.Buttons.Single(b => b.Key == "save").Press.Execute(null);
        await saving;
        var preset = Assert.Single(main.App.Settings.MontagePresets);
        Assert.Equal("Мой цвет", preset.Name);
        Assert.Contains(montage.Presets.Choices, c => ReferenceEquals(c.Value, preset));
        Assert.True(montage.HasPresets);

        // Пресет ставится на другой кусок и убирается.
        montage.Select(0);
        montage.ResetColorCommand.Execute(null);
        Assert.Equal(0, montage.Clip!.Effects.Exposure);
        Pick(montage.Presets, preset);
        Assert.Equal(55, montage.Clip!.Effects.Exposure);
        Assert.Equal("cinema", montage.Clip.Effects.Lut);
        montage.RemovePresetCommand.Execute(null);
        Assert.Empty(main.App.Settings.MontagePresets);
        Assert.False(montage.HasPresets);

        // Плавный звук куска.
        Pick(montage.Part, EffectsPart.Speed);
        montage.SoundFadeIn.Value = 1.5;
        Assert.Equal(1.5, montage.Clip!.Effects.SoundFadeIn.TotalSeconds, 2);

        window.Close();
        await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
        ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Marks_are_walked_with_the_arrows()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        main.App.Settings.MontageExtended = true;
        // После первой метки программа ждёт пометку для неё, поэтому её ставим командой.
        montage.Seek(2);
        window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
        montage.Seek(5);
        montage.ToggleMarkCommand.Execute(null);
        Assert.Equal(2, montage.Shown.Marks.Count);

        // Стрелки в панели дорожек переводят по меткам; в поле ввода они по-прежнему двигают слова.
        var places = montage.Shown.Marks.Select(m => m.At.TotalSeconds).Order().ToList();
        montage.Seek(0);
        montage.NextMarkCommand.Execute(null);
        Assert.Equal(places[0], montage.Player.Position, 2);
        montage.NextMarkCommand.Execute(null);
        Assert.Equal(places[1], montage.Player.Position, 2);
        montage.NextMarkCommand.Execute(null);
        Assert.Equal(places[0], montage.Player.Position, 2);
        montage.PrevMarkCommand.Execute(null);
        Assert.Equal(places[1], montage.Player.Position, 2);
        montage.PrevMarkCommand.Execute(null);
        Assert.Equal(places[0], montage.Player.Position, 2);

        window.Close();
        await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
        ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Graphs_follow_the_frame()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Assert.True(montage.IsFilesSeen);

        // Графики живут в «Информации»: слева их больше нет, дубля с правой панелью не осталось.
        // Слева, как в Kdenlive, два дока: «Проект» и «Эффекты».
        Assert.False(montage.IsScopesSeen);
        Assert.Equal(2, montage.LeftTab.Choices.Count);
        Assert.DoesNotContain(montage.LeftTab.Choices, c => c.Text == Strings.MontageScopes);

        // Кадр разбирается, как только открыли «Информацию»; на медленном компьютере он появляется не сразу.
        await WaitAsync(() => montage.Player.Frame is not null);
        Pick(montage.Tab, MontageTab.Cut);
        // Ждём не «хоть одну точку», а весь разбор: под нагрузкой кадр считается дольше.
        await WaitAsync(() => montage.Scope is { } scope && scope.Luma.Sum() > 100);
        Assert.NotNull(montage.Scope);
        // Кадр разобран: в гистограмме есть точки, в форме волны и в оттенках тоже.
        Assert.True(montage.Scope!.Luma.Sum() > 100);
        Assert.Contains(montage.Scope.Chroma, v => v > 0);
        Assert.Contains(montage.Scope.WaveLuma, v => v > 0);

        // «По цветам» – красный, зелёный и синий по отдельности.
        Assert.False(montage.IsScopeByColour);
        Pick(montage.ScopeMode, true);
        Assert.True(montage.IsScopeByColour);
        Assert.Contains(montage.ScopeMode.Choices, c => c.Text == Strings.MontageScopeByColour);

        // Гистограмма меняется вместе с цветом куска: без насыщенности кадр сереет.
        montage.ColorKnobs[4].Value = -100;
        montage.Seek(montage.Player.Position + 0.5);
        await WaitAsync(() => montage.Scope is { } scope && scope.Chroma.Count(v => v > 0) < 40);
        window.Close();
        await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
        ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
        _ = main;
    }

    private async Task<(MainWindow Window, MainViewModel Main, MontageViewModel Montage)> OpenAsync(params string[] files)
    {
        var (window, main) = await OpenAsync(clips.Tools);
        main.Section = Section.Montage;
        await main.DropAsync(files);
        Settle();
        return (window, main, main.Montage);
    }

    private static void Pick(Picker picker, object value) => picker.Selected = picker.Find(value);
}
