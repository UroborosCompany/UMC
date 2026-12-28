// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.Json;
using UMC.Core.Media;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Стопка эффектов: сколько угодно эффектов на кусок, по порядку, каждый можно выключить.</summary>
public sealed class EffectStackTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MontageClip Sample(string path = "ролик.mp4", EffectStack? stack = null, ClipEffects? effects = null) => new(
        new MediaInfo { Path = path, Format = "MP4", Size = 1024, Tracks = [new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "H.264" }] },
        TimeSpan.Zero, TimeSpan.FromSeconds(10))
    {
        Effects = effects ?? ClipEffects.None,
        EffectStack = stack ?? EffectStack.Empty,
    };

    [Fact]
    public void Stack_adds_removes_and_moves_effects()
    {
        var stack = EffectStack.Empty
            .Add(EffectItem.Of(EffectKind.Vignette, new ClipEffects { Vignette = 30 }))
            .Add(EffectItem.Of(EffectKind.Grain, new ClipEffects { Grain = 12 }))
            .Add(EffectItem.Of(EffectKind.Volume, new ClipEffects { Volume = 80 }));

        Assert.Equal(3, stack.Count);
        Assert.Equal(2, stack.VideoCount);
        Assert.Equal(1, stack.AudioCount);
        Assert.Equal([EffectKind.Vignette, EffectKind.Grain], stack.Side(audio: false).Select(i => i.Kind));

        // Перестановка меняет порядок применения, а не только вид списка.
        var moved = stack.Move(2, 0);
        Assert.Equal([EffectKind.Volume, EffectKind.Vignette, EffectKind.Grain], moved.Items.Select(i => i.Kind));

        // Вставка посреди стопки и удаление.
        var inserted = moved.Insert(1, EffectItem.Of(EffectKind.Lut, new ClipEffects { Lut = "Кино" }));
        Assert.Equal([EffectKind.Volume, EffectKind.Lut, EffectKind.Vignette, EffectKind.Grain], inserted.Items.Select(i => i.Kind));
        Assert.Equal([EffectKind.Volume, EffectKind.Vignette, EffectKind.Grain], inserted.RemoveAt(1).Items.Select(i => i.Kind));

        // Место за пределами стопки ничего не ломает.
        Assert.Equal(inserted.Count, inserted.RemoveAt(99).Count);
        Assert.Equal(inserted.Count, inserted.Move(99, 0).Count);
        Assert.Equal(inserted.Count, inserted.WithEnabled(99, false).Count);
    }

    [Fact]
    public void Disabled_effect_keeps_its_settings_but_changes_nothing()
    {
        var stack = EffectStack.Empty
            .Add(EffectItem.Of(EffectKind.Picture, new ClipEffects { Saturation = 90, Exposure = 20 }))
            .Add(EffectItem.Of(EffectKind.Vignette, new ClipEffects { Vignette = 40 }));

        Assert.Equal(90, stack.Merge().Saturation);
        Assert.Equal(40, stack.Merge().Vignette);

        var off = stack.WithEnabled(1, false);
        Assert.Equal(2, off.Count);
        Assert.Equal(40, off.Items[1].Settings.Vignette);
        Assert.Equal(0, off.Merge().Vignette);
        Assert.Equal(90, off.Merge().Saturation);

        // Ни одного включённого эффекта — набор настроек пустой.
        Assert.Equal(ClipEffects.None, off.WithEnabled(0, false).Merge());
    }

    [Fact]
    public void Merge_keeps_every_group_of_settings()
    {
        var stack = EffectStack.Empty
            .Add(EffectItem.Of(EffectKind.Picture, new ClipEffects { Saturation = 90, CurveLights = 15 }))
            .Add(EffectItem.Of(EffectKind.Lut, new ClipEffects { Lut = "Тёплый" }))
            .Add(EffectItem.Of(EffectKind.Vignette, new ClipEffects { Vignette = 25 }))
            .Add(EffectItem.Of(EffectKind.Grain, new ClipEffects { Grain = 8 }))
            .Add(EffectItem.Of(EffectKind.Volume, new ClipEffects { Volume = 90 }))
            .Add(EffectItem.Of(EffectKind.Equalizer, new ClipEffects { EqLow = -6, EqHigh = 3 }))
            .Add(EffectItem.Of(EffectKind.Fades, new ClipEffects { SoundFadeIn = TimeSpan.FromSeconds(1), SoundFadeOut = TimeSpan.FromSeconds(2) }));

        var merged = stack.Merge();
        Assert.Equal(90, merged.Saturation);
        Assert.Equal(15, merged.CurveLights);
        Assert.Equal("Тёплый", merged.Lut);
        Assert.Equal(25, merged.Vignette);
        Assert.Equal(8, merged.Grain);
        Assert.Equal(90, merged.Volume);
        Assert.Equal([-6, 0, 0, 0, 3], merged.Eq);
        Assert.Equal(TimeSpan.FromSeconds(1), merged.SoundFadeIn);
        Assert.Equal(TimeSpan.FromSeconds(2), merged.SoundFadeOut);
    }

    [Fact]
    public void Effect_takes_only_its_own_settings()
    {
        var all = new ClipEffects
        {
            Turn = 90, Brightness = 10, Saturation = 90, Lut = "Кино", Vignette = 30, Grain = 5,
            Volume = 70, EqLow = -4, AudioNoise = 20, IsAudioEvened = true,
            SoundFadeIn = TimeSpan.FromSeconds(1),
        };

        Assert.Equal(new ClipEffects { Vignette = 30 }, EffectKinds.Take(EffectKind.Vignette, all));
        Assert.Equal(new ClipEffects { Volume = 70 }, EffectKinds.Take(EffectKind.Volume, all));
        Assert.Equal(["Кино"], new[] { EffectKinds.Take(EffectKind.Lut, all).Lut });

        // Чужие поля не протекают: из «Основы» не достаётся ни таблица цвета, ни громкость.
        var picture = EffectKinds.Take(EffectKind.Picture, all);
        Assert.Equal(90, picture.Turn);
        Assert.Equal("", picture.Lut);
        Assert.Equal(100, picture.Volume);
    }

    [Fact]
    public void Old_flat_settings_become_a_stack()
    {
        var flat = new ClipEffects { Saturation = 90, Vignette = 20, Volume = 80, EqLow = -3 };
        var stack = EffectStack.From(flat);

        Assert.Equal([EffectKind.Picture, EffectKind.Vignette, EffectKind.Volume, EffectKind.Equalizer], stack.Items.Select(i => i.Kind));
        Assert.All(stack.Items, item => Assert.True(item.IsEnabled));

        // Обратно в набор — то же самое, что было.
        Assert.Equal(90, stack.Merge().Saturation);
        Assert.Equal(flat.Vignette, stack.Merge().Vignette);
        Assert.Equal(flat.Volume, stack.Merge().Volume);
        Assert.Equal(flat.EqLow, stack.Merge().EqLow);

        // Пустой набор — пустая стопка.
        Assert.True(EffectStack.From(ClipEffects.None).IsEmpty);
    }

    [Fact]
    public void Clip_keeps_flat_settings_in_agreement_with_the_stack()
    {
        var clip = Sample() with { Effects = new ClipEffects { Vignette = 10 } };
        Assert.True(clip.EffectStack.IsEmpty);

        var edited = clip.WithStack(EffectStack.Empty
            .Add(EffectItem.Of(EffectKind.Vignette, new ClipEffects { Vignette = 45 }))
            .Add(EffectItem.Of(EffectKind.Grain, new ClipEffects { Grain = 9 })));

        Assert.Equal(45, edited.Effects.Vignette);
        Assert.Equal(9, edited.Effects.Grain);
        Assert.Equal(2, edited.EffectStack.Count);

        // Выключили эффект в стопке — общий набор сразу это отражает.
        var off = edited.WithStack(edited.EffectStack.WithEnabled(0, false));
        Assert.Equal(0, off.Effects.Vignette);
        Assert.Equal(9, off.Effects.Grain);
    }

    [Fact]
    public async Task Stack_survives_saving_and_opening()
    {
        var folder = Directory.CreateTempSubdirectory("UMC стопка ").FullName;
        var path = Path.Combine(folder, "проект.umc");
        var media = Path.Combine(folder, "ролик.mp4");
        try
        {
            await File.WriteAllTextAsync(media, "", Token);
            var clip = Sample(media).WithStack(EffectStack.Empty
                .Add(EffectItem.Of(EffectKind.Picture, new ClipEffects { Saturation = 90 }))
                .Add(EffectItem.Of(EffectKind.Grain, new ClipEffects { Grain = 7 }))
                .WithEnabled(1, false));
            var montage = new Montage([clip]);
            await ProjectFile.SaveAsync(new MontageProject(montage, new MontageSettings()), path, Token);

            var (project, _) = await ProjectFile.LoadAsync(path, Read, null, Token);
            var opened = project.Montage.Clips[0];

            Assert.Equal(2, opened.EffectStack.Count);
            Assert.Equal(EffectKind.Picture, opened.EffectStack.Items[0].Kind);
            Assert.Equal(90, opened.EffectStack.Items[0].Settings.Saturation);
            Assert.False(opened.EffectStack.Items[1].IsEnabled);
            Assert.Equal(7, opened.EffectStack.Items[1].Settings.Grain);

            // Плоский набор собран из включённых: выключенное зерно в рендер не идёт.
            Assert.Equal(90, opened.Effects.Saturation);
            Assert.Equal(0, opened.Effects.Grain);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Damaged_stack_does_not_break_the_project()
    {
        var folder = Directory.CreateTempSubdirectory("UMC стопка битая ").FullName;
        var path = Path.Combine(folder, "проект.umc");
        var media = Path.Combine(folder, "ролик.mp4");
        try
        {
            await File.WriteAllTextAsync(media, "", Token);
            var clip = Sample(media).WithStack(EffectStack.Empty
                .Add(EffectItem.Of(EffectKind.Vignette, new ClipEffects { Vignette = 500 }))
                .Add(EffectItem.Of((EffectKind)999, new ClipEffects { Grain = 3 })));
            await ProjectFile.SaveAsync(new MontageProject(new Montage([clip]), new MontageSettings()), path, Token);

            var (project, _) = await ProjectFile.LoadAsync(path, Read, null, Token);
            var opened = project.Montage.Clips[0];

            // Незнакомый эффект отброшен, значение приведено в пределы.
            Assert.Single(opened.EffectStack.Items);
            Assert.Equal(100, opened.EffectStack.Items[0].Settings.Vignette);
            Assert.Equal(100, opened.Effects.Vignette);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Settings_and_the_stack_stay_in_agreement()
    {
        var clip = Sample();
        Assert.True(clip.EffectStack.IsEmpty);

        // Настройку подняли — эффект появился в стопке внизу.
        var grain = clip.WithEffects(new ClipEffects { Grain = 20 });
        Assert.Equal([EffectKind.Grain], grain.EffectStack.Items.Select(i => i.Kind));
        Assert.Equal(20, grain.Effects.Grain);

        // Вторая настройка встаёт за первой: порядок — порядок появления.
        var both = grain.WithEffects(new ClipEffects { Grain = 20, Vignette = 40 });
        Assert.Equal([EffectKind.Grain, EffectKind.Vignette], both.EffectStack.Items.Select(i => i.Kind));

        // Настройку вернули — эффект ушёл из стопки, сосед остался.
        var back = both.WithEffects(new ClipEffects { Grain = 20 });
        Assert.Equal([EffectKind.Grain], back.EffectStack.Items.Select(i => i.Kind));

        // Выключенный эффект лежит в стопке со своими настройками, но в набор для рендера не идёт.
        var off = both.WithStack(both.EffectStack.WithEnabled(1, false));
        Assert.Equal(0, off.Effects.Vignette);
        Assert.Equal(40, off.EffectStack.Items[1].Settings.Vignette);
        Assert.Equal(20, off.Effects.Grain);

        // Порядок поменяли — в наборе он тоже виден: последний включённый перекрывает предыдущий.
        var moved = both.WithStack(both.EffectStack.Move(1, 0));
        Assert.Equal([EffectKind.Vignette, EffectKind.Grain], moved.EffectStack.Items.Select(i => i.Kind));
        Assert.Equal(20, moved.Effects.Grain);
    }

    private static Task<IReadOnlyList<MediaInfo?>> Read(IReadOnlyList<string> paths) =>
        Task.FromResult<IReadOnlyList<MediaInfo?>>([.. paths.Select(p => (MediaInfo?)new MediaInfo
        {
            Path = p,
            Format = "MP4",
            Size = 1024,
            Duration = TimeSpan.FromSeconds(10),
            Tracks = [new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "H.264" }, new MediaTrack { Index = 1, Kind = TrackKind.Audio, Codec = "AAC" }],
        })]);
}
