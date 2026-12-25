// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Headless.XUnit;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Часть «Движение» в настоящем окне: точки во времени, поворот и вырезание фона.</summary>
public sealed class MotionWindowTests(NumberedClips clips) : WindowTests, IClassFixture<NumberedClips>
{
    [AvaloniaFact]
    public async Task Motion_part_keeps_points()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Pick(montage.Tab, MontageTab.Effects);
        Pick(montage.Part, EffectsPart.Motion);
        Assert.True(montage.IsMotionPart);
        Assert.True(montage.IsMotionSeen);
        Assert.True(montage.IsMotionPlace);
        Assert.False(montage.HasMotionKeys);
        Assert.Equal(5, montage.MotionRows.Count);
        Assert.Equal(Strings.MontageMotion, montage.Part.Find(EffectsPart.Motion).Text);

        // Пока точек нет, ползунок меняет само место куска.
        var across = montage.MotionRows[0];
        across.Value = 25;
        Assert.Equal(25, montage.Clip!.Effects.Motion.X.Start);
        Assert.Equal(25, across.Value);
        Assert.False(montage.HasMotionKeys);
        Assert.True(montage.Part.Find(EffectsPart.Motion).IsMarked);

        // Ромбик ставит точку там, где стоит указатель.
        montage.Seek(0.4);
        across.ToggleKeyCommand.Execute(null);
        Assert.True(montage.HasMotionKeys);
        Assert.True(across.IsKeyed);
        Assert.True(across.IsAtKey);
        Assert.False(across.HasPrevious);
        Assert.Single(montage.Clip!.Effects.Motion.X.Points);

        // Дальше по ролику ползунок запоминает новое значение в своей точке.
        montage.Seek(2);
        Assert.False(across.IsAtKey);
        Assert.True(across.HasPrevious);
        across.Value = -25;
        var points = montage.Clip!.Effects.Motion.X.Points;
        Assert.Equal(2, points.Count);
        Assert.Equal(-25, points[^1].Value);
        Assert.Equal(2, points[^1].At, 2);

        // Между точками значение считается, а не берётся из настроек.
        montage.Seek(1.2);
        Assert.Equal(0, across.Value, 6);

        // Кнопки переводят к соседним точкам.
        across.PreviousCommand.Execute(null);
        Assert.Equal(0.4, montage.Player.Position, 2);
        across.NextCommand.Execute(null);
        Assert.Equal(2, montage.Player.Position, 2);

        // Как идут значения между точками.
        Pick(montage.MotionEase, MotionEase.Even);
        Assert.Equal(MotionEase.Even, montage.Clip!.Effects.Motion.Ease);
        Assert.True(across.IsEnabled);

        // Поворот и плотность – такие же движения.
        var rotate = montage.MotionRows[3];
        rotate.Value = 90;
        Assert.Equal(90, montage.Clip!.Effects.Motion.Rotate.Start);
        var size = montage.MotionRows[2];
        montage.PutInCornerCommand.Execute(null);
        Assert.Equal(40, size.Value);

        // Снимок для проверки глазами: точки движения видны ромбиками.
        await MontagePreviewAsync(window, montage);
        Shoot(window, "Montage-motion");

        // Точки убираются разом, значения в начале остаются.
        montage.ResetMotionCommand.Execute(null);
        Assert.False(montage.HasMotionKeys);
        Assert.Equal(40, montage.Clip!.Effects.Motion.Size.Start);
        Assert.Equal(90, montage.Clip.Effects.Motion.Rotate.Start);
        // Точка остаётся у части: кусок всё ещё повёрнут и уменьшен.
        Assert.True(montage.Part.Find(EffectsPart.Motion).IsMarked);

        // Правка отменяется.
        montage.UndoCommand.Execute(null);
        Assert.True(montage.HasMotionKeys);

        window.Close();
        await FinishAsync(window);
    }

    [AvaloniaFact]
    public async Task Layer_moves_and_its_background_is_cut()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Pick(montage.Tab, MontageTab.Effects);
        await montage.PutFilesAsync([clips.Silent], MontageViewModel.NewRow, 1);
        var item = montage.Shown.Layers.SelectMany(l => l.Items).Last();
        montage.SelectItem(item.Id);
        Pick(montage.Part, EffectsPart.Motion);

        // У куска дорожки ползунок меняет его место в кадре, а не эффекты главной дорожки.
        var across = montage.MotionRows[0];
        across.Value = 30;
        Assert.Equal(30, montage.Shown.Find(item.Id)!.Frame.X);
        Assert.Equal(0, montage.Shown.Clips[0].Effects.Motion.X.Start);

        // Фон вырезается только у видео на дорожке.
        Assert.True(montage.IsKeySeen);
        Pick(montage.MotionTab, MotionPage.Key);
        Assert.True(montage.IsMotionKey);
        Assert.False(montage.IsMotionPlace);
        Assert.False(montage.IsCutBackground);
        montage.IsCutBackground = true;
        Assert.True(montage.Shown.Find(item.Id)!.Key.IsOn);
        Pick(montage.KeyColour, "0047BB");
        Assert.Equal("0047BB", montage.Shown.Find(item.Id)!.Key.Color);
        montage.KeyTolerance.Value = 60;
        montage.KeySoftness.Value = 40;
        montage.KeySpill.Value = 0;
        var key = montage.Shown.Find(item.Id)!.Key;
        Assert.Equal((60, 40, 0), (key.Tolerance, key.Softness, key.Spill));
        Assert.True(montage.HasMotionKeys == false);

        await MontagePreviewAsync(window, montage);
        Shoot(window, "Montage-motion-key");

        // У куска главной дорожки вырезать нечего: под ним ничего нет.
        montage.Select(0);
        Assert.False(montage.IsKeySeen);

        window.Close();
        await FinishAsync(window);
    }

    [AvaloniaFact]
    public async Task Layer_gets_a_shape_and_blending()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Pick(montage.Tab, MontageTab.Effects);
        await montage.PutFilesAsync([clips.Second], MontageViewModel.NewRow, 1);
        var item = montage.Shown.Layers.SelectMany(l => l.Items).Last();
        montage.SelectItem(item.Id);
        Pick(montage.Part, EffectsPart.Motion);
        Pick(montage.MotionTab, MotionPage.Key);
        Assert.True(montage.IsKeySeen);

        // Кусок виден целиком, пока не выбрана форма.
        Assert.Equal(ItemShape.Whole, montage.ShapeNow);
        Assert.Equal(BlendMode.Normal, montage.BlendNow);

        Pick(montage.Mask, ItemShape.Circle);
        Assert.Equal(ItemShape.Circle, montage.Shown.Find(item.Id)!.Frame.Shape);
        Assert.Equal(ItemShape.Circle, montage.ShapeNow);

        Pick(montage.Mask, ItemShape.Rounded);
        Assert.Equal(ItemShape.Rounded, montage.Shown.Find(item.Id)!.Frame.Shape);

        Pick(montage.Blend, BlendMode.Multiply);
        Assert.Equal(BlendMode.Multiply, montage.Shown.Find(item.Id)!.Frame.Blend);
        Assert.True(montage.Part.Find(EffectsPart.Motion).IsMarked);

        // Форму видно, когда кусок меньше кадра.
        montage.MotionRows[2].Value = 60;
        Assert.Equal(60, montage.Shown.Find(item.Id)!.Frame.Size);

        await MontagePreviewAsync(window, montage);
        Shoot(window, "Montage-motion-shape");

        // Форма и наложение остаются у куска, когда его двигают.
        Pick(montage.MotionTab, MotionPage.Place);
        montage.MotionRows[0].Value = 20;
        Assert.Equal(BlendMode.Multiply, montage.Shown.Find(item.Id)!.Frame.Blend);
        Assert.Equal(20, montage.Shown.Find(item.Id)!.Frame.X);

        window.Close();
        await FinishAsync(window);
    }

    private async Task<(MainWindow Window, MainViewModel Main, MontageViewModel Montage)> OpenAsync(params string[] files)
    {
        var (window, main) = await OpenAsync(clips.Tools);
        main.Section = Section.Montage;
        await main.DropAsync(files);
        Settle();
        return (window, main, main.Montage);
    }

    /// <summary>Даёт плееру собрать кадр с движениями: первая сборка идёт не мгновенно.</summary>
    private static async Task MontagePreviewAsync(MainWindow window, MontageViewModel montage)
    {
        await WaitAsync(() => montage.Player.Frame is not null);
        for (var i = 0; i < 25; i++)
        {
            Settle();
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        _ = window;
    }

    /// <summary>Закрывает окно и отвечает «нет» на вопрос о сохранении проекта.</summary>
    private static async Task FinishAsync(MainWindow window)
    {
        await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
        ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    private static void Pick(Picker picker, object value) => picker.Selected = picker.Find(value);
}
