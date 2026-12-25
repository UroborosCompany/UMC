// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Часть «Звук» в настоящем окне: громкость, частоты, очистка и микшер дорожек.</summary>
public sealed class SoundWindowTests(NumberedClips clips) : WindowTests, IClassFixture<NumberedClips>
{
    [AvaloniaFact]
    public async Task Sound_part_changes_the_clip()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Pick(montage.Tab, MontageTab.Effects);
        Pick(montage.Part, EffectsPart.Sound);
        Assert.True(montage.IsSoundPart);
        Assert.True(montage.IsSoundSeen);
        Assert.True(montage.IsSoundClip);
        Assert.Equal(Strings.MontageSound, montage.Part.Find(EffectsPart.Sound).Text);
        Assert.Equal(5, montage.EqBands.Count);

        // Громкость, плавность и частоты – одного куска.
        montage.Volume.Value = 60;
        Assert.Equal(60, montage.Clip!.Effects.Volume);
        montage.EqBands[0].Value = -6;
        Assert.Equal(-6, montage.Clip.Effects.EqLow);
        Assert.Equal("own", montage.EqPreset.Value);
        Assert.True(montage.Part.Find(EffectsPart.Sound).IsMarked);

        // Готовый набор ставит все полосы сразу.
        Pick(montage.EqPreset, "hum");
        var effects = montage.Clip!.Effects;
        Assert.Equal([-12, -5, 0, 0, 0], effects.Eq);
        Assert.Equal(-12, montage.EqBands[0].Value);
        Assert.Equal(0, montage.EqBands[4].Value);

        // Шум и сглаживание.
        montage.AudioNoise.Value = 40;
        Assert.Equal(40, montage.Clip!.Effects.AudioNoise);
        montage.IsAudioEvened = true;
        Assert.True(montage.Clip!.Effects.IsAudioEvened);
        Assert.True(montage.Clip.Effects.IsSoundChanged);

        // Правка отменяется.
        montage.UndoCommand.Execute(null);
        Assert.False(montage.Clip!.Effects.IsAudioEvened);

        montage.Player.Seek(4);
        await MontagePreviewAsync(window, montage);
        Shoot(window, "Montage-sound");

        // Низ панели: остальные полосы частот и очистка.
        Scroll(window, toEnd: true);
        Shoot(window, "Montage-sound-cleanup");

        window.Close();
        await FinishAsync(window);
    }

    [AvaloniaFact]
    public async Task Mixer_makes_music_quieter_under_speech()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.IsExtended = true;
        Pick(montage.Tab, MontageTab.Effects);
        await montage.PutFilesAsync([clips.Second], MontageViewModel.NewRow, 1);
        montage.Select(0);
        Pick(montage.Part, EffectsPart.Sound);
        Pick(montage.SoundTab, SoundPage.Mix);
        Assert.True(montage.IsSoundMix);
        Assert.False(montage.IsSoundClip);

        // Дорожки микшера: главная и та, куда положили второй файл.
        Assert.Equal(2, montage.MixRows.Count);
        var (voice, music) = (montage.MixRows[0], montage.MixRows[1]);
        Assert.True(voice.IsVoice);
        Assert.False(music.IsVoice);

        // Главная дорожка говорит, музыка под неё стихает.
        Pick(music.Role, TrackRole.Ducked);
        Assert.True(music.IsDucked);
        Assert.True(montage.MixHint.Contains(music.Name, StringComparison.Ordinal));
        Assert.True(montage.Shown.Layers.First(l => l.Kind == LayerKind.Video).State.IsDucked);

        // Громкость и тишина – у каждой дорожки свои.
        music.Volume.Value = -18;
        Assert.Equal(-18, montage.Shown.Layers.First(l => l.Kind == LayerKind.Video).State.Gain);
        music.IsMuted = true;
        Assert.True(montage.Shown.Layers.First(l => l.Kind == LayerKind.Video).State.IsMuted);
        music.IsMuted = false;

        // Насколько тише становится музыка.
        montage.Duck.Value = 18;
        Assert.Equal(18, montage.Shown.Duck);

        // Микшер до записи: роли, громкость и «Тише на».
        montage.Player.Seek(4);
        await MontagePreviewAsync(window, montage);
        Scroll(window, toEnd: true);
        Shoot(window, "Montage-sound-duck");

        // Запись голоса ложится на свою дорожку звука с того места, где стоит указатель.
        montage.Player.Seek(1);
        var wav = Path.Combine(clips.NewFolder(), "Запись.wav");
        clips.Run("-f", "lavfi", "-i", "sine=300:r=48000:d=1", "-c:a", "pcm_s16le", wav);
        await montage.AddRecordingAsync(wav);
        var recorded = Assert.Single(montage.Shown.Layers, l => l.Kind == LayerKind.Audio);
        Assert.Equal(1, Assert.Single(recorded.Items).At.TotalSeconds, 2);
        Assert.Equal(Strings.MontageRecord, montage.RecordText);

        // Запись видна на дорожке и в настройках звука.
        Scroll(window, toEnd: true);
        Shoot(window, "Montage-sound-record");

        // Отметка части видна и на микшере.
        Assert.True(montage.Part.Find(EffectsPart.Sound).IsMarked || montage.Clip!.Effects.Volume == 100);

        Scroll(window, toHome: true);
        await MontagePreviewAsync(window, montage);
        Shoot(window, "Montage-sound-mix");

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

    /// <summary>Даёт плееру собрать кадр: первая сборка идёт не мгновенно.</summary>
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

    /// <summary>Прокручивает панель эффектов: на снимок попадает только то, что видно.</summary>
    private static void Scroll(MainWindow window, bool toEnd = false, bool toHome = false)
    {
        var panel = window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "EffectsScroll");
        if (toEnd)
        {
            panel?.ScrollToEnd();
        }
        else if (toHome)
        {
            panel?.ScrollToHome();
        }

        Settle();
    }
}
