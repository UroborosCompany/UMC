// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using UMC.Core.Playback;
using Xunit;

namespace UMC.Tests;

/// <summary>Несколько дорожек: слои, сведение звука, проект, лёгкие копии.</summary>
public sealed class LayerTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private static readonly MontagePlanner Planner = new(EncoderSupport.CpuOnly);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Text_and_sound_follow_the_main_track()
    {
        var before = new Montage([Clip(Fake("а"), 0, 10), Clip(Fake("б"), 0, 10), Clip(Fake("в"), 0, 10)])
        {
            Layers = [Texts(1, (0, 2), (4, 2), (12, 2), (25, 3)), Texts(20, (12, 2)) with { State = new TrackState(IsLocked: true) }],
            Marks = [new(S(5), "1"), new(S(14), "2"), new(S(22), "3")],
        };

        // Второй кусок удалили: текст над ним пропал, следующий сдвинулся, запертая дорожка на месте.
        var after = before.Take(1, isClosed: true).Follow(before);
        Assert.Equal([0.0, 4, 15], Places(after, 0));
        Assert.Equal([12.0], Places(after, 1));
        Assert.Equal([5.0, 12], after.Marks.Select(m => m.At.TotalSeconds));

        // Первый кусок ускорили вдвое: текст остался у того же кадра.
        after = before.With(0, before.Clips[0] with { Speed = 2 }).Follow(before);
        Assert.Equal([0.0, 2, 7, 20], Places(after, 0));

        // У первого куска отрезали начало: текст, который был над ним, исчез.
        after = before.With(0, before.Clips[0] with { Start = S(3) }).Follow(before);
        Assert.Equal([1.0, 9, 22], Places(after, 0));

        // Отрезали конец.
        after = before.With(0, before.Clips[0] with { End = S(5) }).Follow(before);
        Assert.Equal([0.0, 4, 7, 20], Places(after, 0));

        // Перестановка и разрез ничего не двигают.
        Assert.Same(before.Layers[0], (before with { Clips = [before.Clips[2], before.Clips[1], before.Clips[0]] }).Follow(before).Layers[0]);
        var cut = before with { Clips = [before.Clips[0] with { End = S(4) }, before.Clips[0] with { Start = S(4) }, .. before.Clips.Skip(1)] };
        Assert.Same(before.Layers[0], cut.Follow(before).Layers[0]);
    }

    [Fact]
    public void Pieces_take_free_places()
    {
        var montage = new Montage([Clip(Fake("а"), 0, 10), Clip(Fake("б"), 0, 10), Clip(Fake("в"), 0, 10)]);

        var open = montage.Take(1, isClosed: false);
        Assert.Equal([0.0, 20], Starts(open));
        Assert.True(open.IsLayered);
        Assert.Equal(1, open.At(S(15)).Index);
        Assert.Equal([0.0, 10], Starts(montage.Take(1, isClosed: true)));
        // Первый кусок убрали: остальные стоят, где стояли.
        Assert.Equal([10.0, 20], Starts(montage.Take(0, isClosed: false)));

        // В пустое место короткий кусок встаёт, где отпустили, длинный раздвигает соседей.
        var (filled, index) = open.Insert(Clip(Fake("г"), 0, 4), S(12), isPushing: false);
        Assert.Equal(1, index);
        Assert.Equal([0.0, 12, 20], Starts(filled));
        Assert.Equal([0.0, 16, 20], Starts(open.Insert(Clip(Fake("г"), 0, 4), S(19), isPushing: false).Montage));
        Assert.Equal([0.0, 10, 25], Starts(open.Insert(Clip(Fake("г"), 0, 15), S(12), isPushing: false).Montage));
        Assert.Equal([0.0, 10, 24], Starts(open.Insert(Clip(Fake("г"), 0, 4), S(12), isPushing: true).Montage));
        Assert.Equal([0.0, 20, 33], Starts(open.Insert(Clip(Fake("г"), 0, 4), S(33), isPushing: false).Montage));

        // На дополнительной дорожке занятое место уступает следующему свободному.
        montage = montage.WithLayer(LayerKind.Text, "Текст").WithLayer(LayerKind.Audio, "Звук").WithLayer(LayerKind.Video, "Видео 2").WithLayer(LayerKind.Video, "Видео 3");
        Assert.Equal(["Текст", "Видео 3", "Видео 2", "Звук"], montage.Layers.Select(l => l.Name));
        var text = montage.Layers[0].Id;
        montage = montage.With(text, Text(10, 5, 4)).With(text, Text(11, 9, 4)).With(text, Text(12, 6, 2));
        Assert.Equal([5.0, 9, 13], Places(montage, 0));
        Assert.Equal([1.0, 5, 9], Places(montage.With(text, Text(12, 1, 2)), 0));
        Assert.Equal(13, montage.WithLayer(LayerKind.Text, "").NextId - 1);
    }

    [Fact]
    public async Task Layers_are_drawn_where_they_stand()
    {
        var montage = await LayeredAsync();
        Assert.Equal(ExactReason.Layers, Planner.WhyExact(montage, new MontageSettings()));
        Assert.Equal(8, montage.Length.TotalSeconds, 3);

        var output = await RunAsync(montage, new MontageSettings { Quality = 12 });

        int[] expected =
        [
            // Первый кусок, поверх него с первой секунды видео второй дорожки.
            .. Enumerable.Range(0, 25), .. Enumerable.Range(20 + 50, 25), .. Enumerable.Range(50, 25),
            // Пусто, затем второй кусок, после него ещё секунда только верхней дорожки.
            .. Enumerable.Repeat(0, 25), .. Enumerable.Range(20 + 25, 75), .. Enumerable.Range(100, 25),
        ];
        AssertFrames(expected, clips.Frames(output));

        // Просмотр показывает то же самое, начиная с любого места.
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(160, 120);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), TimeSpan.Zero);
        foreach (var frame in new[] { 3, 30, 49, 50, 80, 100, 130, 199 })
        {
            player.Seek(S((frame + 0.2) / 25));
            Assert.Equal(expected[frame], await FrameAsync(player), 1.5);
        }

        // Скрытая дорожка не мешает, а без главной остаётся чёрный фон.
        var hidden = montage.With(montage.Layers[0] with { State = new TrackState(IsHidden: true) });
        Assert.Equal(7, hidden.Length.TotalSeconds, 3);
        player.Open(hidden, MontageFormat.Of(hidden, new MontageSettings()), S(1.21));
        Assert.Equal(30, await FrameAsync(player), 1.5);
        var alone = montage with { Main = new TrackState(IsHidden: true) };
        player.Open(alone, MontageFormat.Of(alone, new MontageSettings()), S(0.5));
        Assert.Equal(0, await FrameAsync(player), 1.5);
    }

    [Fact]
    public async Task Size_place_and_opacity_of_a_layer()
    {
        var first = await ReadAsync(clips.First);
        var montage = new Montage([Clip(first, 0, 1)])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, S(0)) { Clip = Clip(first, 6, 7), Frame = new ItemFrame(40, 25, -25, 100) }]),
                new MontageLayer(3, LayerKind.Video, "", [new LayerItem(4, S(0)) { Clip = Clip(first, 6, 7), Frame = new ItemFrame(40, -25, 25, 50) }]),
            ],
        };
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(320, 240);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), S(0.4));
        await FrameAsync(player);

        // Кадр 10 внизу, кадр 160 в правом верхнем углу, полупрозрачный в левом нижнем.
        Assert.Equal(10, Level(0.5, 0.5), 2.0);
        Assert.Equal(160, Level(0.75, 0.25), 2.0);
        Assert.Equal(85, Level(0.25, 0.75), 3.0);
        Assert.Equal(10, Level(0.75, 0.55), 2.0);

        double Level(double x, double y) => player.Frame!.Pixels[(((int)(240 * y) * 320) + (int)(320 * x)) * 4] * 219 / 255.0;
    }

    [Fact]
    public async Task Shape_and_blend_of_a_layer()
    {
        var first = await ReadAsync(clips.First);
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(320, 240);

        // Сначала фон без дорожки, потом слой во весь кадр: так видно, что даёт сам слой.
        var (corner, centre) = await Show(Make(ItemFrame.Full, isSeen: false));
        var (layerCorner, layerCentre) = await Show(Make(ItemFrame.Full, isSeen: true));
        Assert.True(layerCentre - centre > 40, $"Слой не виден: фон {centre:0}, слой {layerCentre:0}");
        Assert.Equal(layerCorner, layerCentre, 6);

        // Круг оставляет углы прозрачными, а середину – как есть.
        var (roundCorner, roundCentre) = await Show(Make(new ItemFrame(Shape: ItemShape.Circle), isSeen: true));
        Assert.Equal(corner, roundCorner, 4);
        Assert.Equal(layerCentre, roundCentre, 4);

        // Скругление прячет самые углы, а остальное оставляет.
        var (cutCorner, cutCentre) = await Show(Make(new ItemFrame(Shape: ItemShape.Rounded), isSeen: true));
        Assert.Equal(corner, cutCorner, 4);
        Assert.Equal(layerCentre, cutCentre, 4);

        // Умножение делает кадр темнее: слой ложится на то, что под ним.
        var (mulCorner, mulCentre) = await Show(Make(new ItemFrame(Blend: BlendMode.Multiply), isSeen: true));
        Assert.True(mulCentre < layerCentre - 20, $"Умножение не затемнило: было {layerCentre:0}, стало {mulCentre:0}");
        Assert.True(mulCorner < layerCorner - 20, $"Умножение не затемнило углы: было {layerCorner:0}, стало {mulCorner:0}");

        // Своя форма и наложение сохраняются в проекте.
        Assert.Equal(
            new ItemFrame(Shape: ItemShape.Circle, Blend: BlendMode.Screen),
            new ItemFrame(Shape: ItemShape.Circle, Blend: BlendMode.Screen));

        Montage Make(ItemFrame frame, bool isSeen) => new([Clip(first, 0, 1)])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, S(0)) { Clip = Clip(first, 6, 7), Frame = frame }])
                {
                    State = new TrackState(IsHidden: !isSeen),
                },
            ],
        };

        // Угол – самый угол кадра, середина – центр.
        async Task<(double Corner, double Centre)> Show(Montage montage)
        {
            player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), S(0.4));
            await FrameAsync(player);
            return (Level(2, 2), Level(160, 120));
        }

        double Level(int x, int y) => player.Frame!.Pixels[(((y * 320) + x) * 4)] * 219 / 255.0;
    }

    [Fact]
    public async Task Several_texts_are_drawn()
    {
        var montage = new Montage([Clip(await ReadAsync(clips.First), 0, 4)])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Text, "", [Text(2, 1, 2) with { Text = new MontageCaption("Первый: 'день', {100%}", CaptionPlace.Center, 8) }]),
                new MontageLayer(3, LayerKind.Text, "", [Text(4, 1.5, 2) with { Text = new MontageCaption("Второй", CaptionPlace.Top, 20) { HasBox = true, IsSmooth = true } }]),
            ],
        };
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(320, 240);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), TimeSpan.Zero);

        Assert.Equal((false, false), await SeenAsync(0.5));
        Assert.Equal((true, false), await SeenAsync(1.2));
        Assert.Equal((true, true), await SeenAsync(2.5));
        Assert.Equal((false, true), await SeenAsync(3.05));
        Assert.Equal((false, false), await SeenAsync(3.8));

        // Белые буквы в середине кадра и вверху.
        async Task<(bool, bool)> SeenAsync(double time)
        {
            player.Seek(S(time));
            await FrameAsync(player);
            return (HasWhite(0.35, 0.65), HasWhite(0, 0.3));
        }

        bool HasWhite(double from, double to)
        {
            for (var y = (int)(240 * from); y < 240 * to; y++)
            {
                for (var x = 0; x < 320; x++)
                {
                    if (player.Frame!.Pixels[((y * 320) + x) * 4] > 210)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    [Fact]
    public async Task Sounds_are_mixed_on_their_places()
    {
        // Немое видео 4 секунды, под ним тон со второй секунды до конца третьей и ещё один тише.
        var tone = await ReadAsync(clips.First);
        var montage = new Montage([Clip(await ReadAsync(clips.Silent), 0, 4)])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Audio, "", [new LayerItem(2, S(1)) { Clip = Clip(tone, 3, 5) }]),
                new MontageLayer(3, LayerKind.Audio, "", [new LayerItem(4, S(1.5)) { Clip = Clip(tone, 0, 8), FadeIn = S(1) }]) with { State = new TrackState(IsMuted: true) },
            ],
        };

        var output = await RunAsync(montage, new MontageSettings());

        var levels = Levels(output);
        Assert.Equal(4, levels.Count / 10.0, 0.15);
        Assert.All(levels[..9], l => Assert.True(l < -60, $"{l}"));
        Assert.All(levels[11..29], l => Assert.InRange(l, -24, -18));
        Assert.All(levels[31..39], l => Assert.True(l < -60, $"{l}"));

        // Музыка длиннее видео кончается вместе с ним и нарастает.
        montage = montage.With(montage.Layers[1] with { State = default }).With(montage.Layers[0] with { State = new TrackState(IsMuted: true) });
        levels = Levels(await RunAsync(montage, new MontageSettings()));
        Assert.Equal(4, levels.Count / 10.0, 0.15);
        Assert.InRange(levels[17], -40, -25);
        Assert.InRange(levels[35], -24, -18);
    }

    [Fact]
    public async Task Many_pieces_are_mixed_in_turns()
    {
        var tone = await ReadAsync(clips.First);
        var main = new Montage([Clip(tone, 0, 8), Clip(tone, 0, 8)]) { Main = new TrackState(IsMuted: true) };
        main = main with
        {
            Layers = [new MontageLayer(1, LayerKind.Audio, "", [.. Enumerable.Range(0, 60).Select(i => new LayerItem(i + 2, S(i * 0.25)) { Clip = Clip(tone, 1, 1.15) })])],
        };

        var levels = Levels(await RunAsync(main, new MontageSettings()));

        Assert.Equal(16, levels.Count / 10.0, 0.15);
        Assert.All(Enumerable.Range(0, 28).Select(i => levels[(i * 5) + 0]), l => Assert.InRange(l, -30, -17));
        Assert.All(levels[152..158], l => Assert.True(l < -60, $"{l}"));
    }

    /// <summary>Звук куска не должен щёлкать там, где над ним появляется другое видео.</summary>
    [Fact]
    public async Task Sound_is_smooth_under_layers()
    {
        var tone = await ReadAsync(clips.First);
        var montage = new Montage([Clip(tone, 0, 8) with { Transition = TransitionKind.Fade }, Clip(tone, 0, 4)])
        {
            FadeIn = S(0.5),
            Layers = [new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, S(2)) { Clip = Clip(await ReadAsync(clips.Silent), 0, 2), FadeIn = S(0.5), FadeOut = S(0.5) }])],
        };

        var output = await RunAsync(montage, new MontageSettings { Quality = 10 });

        Assert.Equal(11, clips.Length(output, "a:0"), 0.06);
        var levels = Levels(output);
        Assert.All(levels[6..66], l => Assert.InRange(l, -21.6, -20.6));
        Assert.True(levels[0] < -28);

        // И у первого видео, и в середине наложенного кадры идут по порядку.
        var frames = clips.Frames(output);
        Assert.Equal(275, frames.Length);
        AssertFrames(Enumerable.Range(15, 34), frames[15..49]);
        AssertFrames(Enumerable.Range(13, 24), frames[63..87]);
        AssertFrames(Enumerable.Range(101, 70), frames[101..171]);
    }

    [Fact]
    public async Task Project_keeps_everything()
    {
        var folder = clips.NewFolder();
        var videos = Directory.CreateDirectory(Path.Combine(folder, "Видео")).FullName;
        var (one, two) = (Path.Combine(videos, "один.mkv"), Path.Combine(videos, "два.mkv"));
        File.Copy(clips.First, one);
        File.Copy(clips.Second, two);
        File.Copy(clips.Logo, Path.Combine(videos, "знак.png"));
        var (first, second) = (await ReadAsync(one), await ReadAsync(two));
        var montage = new Montage(
        [
            Clip(first, 1, 3) with { Speed = 2, Transition = TransitionKind.Wind, Note = "Начало: «горы»", NoteColor = "4FC3F7" },
            Clip(second, 0, 8) with { Effects = new ClipEffects { Style = PictureStyle.Noir, Caption = new MontageCaption("Да") }, Gap = S(1.5) },
        ])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Text, "Текст", [Text(2, 1, 2)]),
                new MontageLayer(3, LayerKind.Video, "Видео 2", [new LayerItem(4, S(2)) { Clip = Clip(second, 2, 4), Frame = new ItemFrame(30, 20, 10, 90) }]) { State = new TrackState(IsLocked: true) },
                new MontageLayer(5, LayerKind.Audio, "Музыка", [new LayerItem(6, S(0)) { Clip = Clip(first, 0, 8), FadeOut = S(1) }]),
            ],
            Marks = [new MontageMark(S(4), "Склеить с «два»", "81C784")],
            Watermark = new Watermark(Path.Combine(videos, "знак.png")),
            FadeOut = S(1),
        };
        var project = new MontageProject(montage, new MontageSettings { Container = Container.Mkv, Quality = 18 }) { Files = [first, second], IsExtended = true, Lines = 720, Position = 3.5 };
        var path = Path.Combine(folder, "Поход.umcp");
        await ProjectFile.SaveAsync(project, path, Token);

        var (same, lost) = await ProjectFile.LoadAsync(path, files => Task.FromResult<IReadOnlyList<MediaInfo?>>([.. files.Select(f => f == one ? first : f == two ? second : null)]), cancellationToken: Token);
        Assert.Empty(lost);
        Assert.True(montage.LooksLike(same.Montage));
        Assert.Equal(montage.Clips.Select(c => (c.Note, c.NoteColor)), same.Montage.Clips.Select(c => (c.Note, c.NoteColor)));
        Assert.Equal(montage.Marks, same.Montage.Marks);
        Assert.Equal(["Текст", "Видео 2", "Музыка"], same.Montage.Layers.Select(l => l.Name));
        Assert.True(same.Montage.Layers[1].State.IsLocked);
        Assert.Equal((project.Settings, true, 720, 3.5), (same.Settings, same.IsExtended, same.Lines, same.Position));

        // Папку перенесли целиком, а одно видео потеряли.
        var moved = folder + " перенесена";
        Directory.Move(folder, moved);
        File.Delete(Path.Combine(moved, "Видео", "два.mkv"));
        IReadOnlyList<string> asked = [];
        (same, lost) = await ProjectFile.LoadAsync(Path.Combine(moved, "Поход.umcp"), ReadAllAsync, missing =>
        {
            asked = missing;
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        }, Token);
        Assert.Equal([two], asked);
        Assert.Equal([two], lost);
        Assert.Equal(Path.Combine(moved, "Видео", "один.mkv"), Assert.Single(same.Montage.Clips).Source.Path);
        Assert.Empty(same.Montage.Layers[1].Items);
        Assert.Equal(Path.Combine(moved, "Видео", "знак.png"), same.Montage.Watermark!.Path);

        // Пропавшее видео нашли в другом месте.
        (same, lost) = await ProjectFile.LoadAsync(Path.Combine(moved, "Поход.umcp"), ReadAllAsync, _ =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { [two] = clips.Second }), Token);
        Assert.Empty(lost);
        Assert.Equal(clips.Second, same.Montage.Clips[1].Source.Path);

        Assert.Equal(ProjectError.Damaged, await WhyAsync("{ \"a\": 1 }"));
        Assert.Equal(ProjectError.Damaged, await WhyAsync("Привет"));
        Assert.Equal(ProjectError.Damaged, await WhyAsync("""{ "Program": "UMC", "Version": 1, "Files": [], "Project": { "Montage": 5 } }"""));
        Assert.Equal(ProjectError.Newer, await WhyAsync("""{ "Program": "UMC", "Version": 9, "Files": [] }"""));

        async Task<ProjectError> WhyAsync(string text)
        {
            var file = Path.Combine(moved, "плохой.umcp");
            await File.WriteAllTextAsync(file, text, Token);
            return (await Assert.ThrowsAsync<ProjectException>(() => ProjectFile.LoadAsync(file, ReadAllAsync, cancellationToken: Token))).Reason;
        }
    }

    [Fact]
    public async Task Wrong_numbers_in_a_project_are_repaired()
    {
        var path = Path.Combine(clips.NewFolder(), "a.umcp");
        var montage = new Montage([Clip(await ReadAsync(clips.First), 1, 3) with { Speed = 0, NoteColor = "красный" }])
        {
            Layers = [new MontageLayer(1, LayerKind.Text, "", [Text(1, -5, 2) with { Text = new MontageCaption("a", Color: "zz") { Font = "Arial,1\nX" } }])],
        };
        await ProjectFile.SaveAsync(new MontageProject(montage, new MontageSettings()), path, Token);

        var fixedUp = (await ProjectFile.LoadAsync(path, ReadAllAsync, cancellationToken: Token)).Project.Montage;

        Assert.Equal((0.25, MontageMark.DefaultColor), (fixedUp.Clips[0].Speed, fixedUp.Clips[0].NoteColor));
        var text = fixedUp.Layers[0].Items[0];
        Assert.Equal(("FFFFFF", "Arial", TimeSpan.Zero), (text.Text!.Color, text.Text.Font, text.At));
        Assert.NotEqual(fixedUp.Layers[0].Id, text.Id);
    }

    [Fact]
    public async Task Heavy_video_gets_a_light_copy()
    {
        var folder = clips.NewFolder();
        var path = Path.Combine(folder, "4K.mp4");
        clips.Run("-f", "lavfi", "-i", "color=black:s=2560x1440:r=25:d=2,format=yuv420p,geq=lum='16+N*2':cb=128:cr=128", "-f", "lavfi", "-i", "sine=d=2",
            "-c:v", "libx264", "-preset", "ultrafast", "-qp", "10", "-c:a", "aac", path);
        var heavy = await ReadAsync(path);
        var light = await ReadAsync(clips.First);
        Assert.True(LightCopies.IsHeavy(heavy));
        Assert.False(LightCopies.IsHeavy(light));

        var store = Path.Combine(folder, "копии");
        var copies = new LightCopies(clips.Tools, store);
        var montage = new Montage([Clip(heavy, 0, 2), Clip(light, 0, 2)]);
        Assert.Null(copies.Find(heavy));
        Assert.Same(heavy, copies.Apply(montage).Clips[0].Source);
        List<double> shares = [];
        Assert.True(await copies.MakeAsync(heavy, new Shares(shares.Add), Token));
        Assert.NotEmpty(shares);
        Assert.Single(Directory.GetFiles(store));

        var shown = copies.Apply(montage);
        Assert.Equal((1280, 720), (shown.Clips[0].Video.Width, shown.Clips[0].Video.Height));
        Assert.Same(light, shown.Clips[1].Source);
        Assert.Equal(50, clips.Frames(shown.Clips[0].Source.Path).Length);

        // Плеер показывает копию, а размер ролика остаётся прежним.
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(1280, 720);
        player.MaxLines = 360;
        File.Move(path, path + ".x");
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), S(1.01), pictures: shown);
        Assert.Equal(50, await FrameAsync(player), 2.0);
        Assert.Equal((640, 360), (player.Frame!.Width, player.Frame.Height));
        File.Move(path + ".x", path);

        // Копия находится и после перезапуска, но не для заменённого файла.
        Assert.NotNull(new LightCopies(clips.Tools, store).Find(heavy));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(1));
        Assert.Null(new LightCopies(clips.Tools, store).Find(heavy));
        // Открытую копию Windows не даст удалить, а после закрытия плеера ручку отпускает не мгновенно.
        player.Dispose();
        for (var i = 0; i < 20 && Directory.GetFiles(store).Length > 0; i++)
        {
            await Task.Delay(100, Token);
            copies.Clean(most: 0);
        }

        Assert.Empty(Directory.GetFiles(store));
    }

    [Fact]
    public void Long_montage_with_many_texts_is_split()
    {
        var montage = new Montage([Clip(Fake("а"), 0, 1000)])
        {
            Layers = [new MontageLayer(1, LayerKind.Text, "", [.. Enumerable.Range(0, 100).Select(i => Text(i + 2, i * 10, 5))])],
        };

        var parts = MontageGraph.Split(montage, 25);

        Assert.Equal(4, parts.Count);
        Assert.Equal(25000, parts.Sum(p => p.Frames));
        Assert.All(parts, p => Assert.True(
            MontageGraph.Build(montage, p, 0, 25, new MontagePicture(new FrameSize(320, 240), "yuv420p"), []).Graph.Length < 20000));
    }

    /// <summary>Первый кусок 0–3 с, пусто 3–4 с, второй 4–7 с; видео второй дорожки 1–2 с и 7–8 с.</summary>
    private async Task<Montage> LayeredAsync()
    {
        var (first, second) = (await ReadAsync(clips.First), await ReadAsync(clips.Second));
        return new Montage([Clip(first, 0, 3), Clip(second, 1, 4) with { Gap = S(1) }])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, S(1)) { Clip = Clip(second, 2, 3) }, new LayerItem(3, S(7)) { Clip = Clip(first, 4, 5) }]),
            ],
        };
    }

    private async Task<string> RunAsync(Montage montage, MontageSettings settings)
    {
        var folder = clips.NewFolder();
        var output = Path.Combine(folder, "Ролик.mp4");
        try
        {
            await new MediaConverter(clips.Tools).RunAsync(Planner.Plan(montage, settings).ToJob(output), null, null, Token);
        }
        catch (ConversionException e)
        {
            throw new InvalidOperationException(e.Log, e);
        }

        Assert.Equal([output], Directory.GetFiles(folder));
        return output;
    }

    /// <summary>Громкость каждой десятой доли секунды, в децибелах.</summary>
    private List<double> Levels(string file)
    {
        using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg,
            ["-v", "error", "-i", file, "-map", "0:a:0", "-af", "aresample=48000,asetnsamples=4800,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level:file=-", "-f", "null", "-"])
        {
            RedirectStandardOutput = true,
        })!;
        return [.. process.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains("RMS_level=")).Select(l => l.Split('=')[1].Trim())
            .Select(v => v == "-inf" ? -200 : double.Parse(v, CultureInfo.InvariantCulture))];
    }

    private static async Task<double> FrameAsync(MediaPlayer player)
    {
        while (player.IsBusy)
        {
            player.Tick();
            await Task.Delay(5, Token);
        }

        var frame = player.Frame!;
        return frame.Pixels[((frame.Height / 2 * frame.Width) + (frame.Width / 2)) * 4] * 219 / 255.0;
    }

    private static void AssertFrames(IEnumerable<int> expected, int[] actual, int tolerance = 1)
    {
        var wanted = expected.ToArray();
        Assert.True(
            wanted.Length == actual.Length && wanted.Zip(actual).All(p => Math.Abs(p.First - p.Second) <= tolerance),
            $"Ждали: {string.Join(' ', wanted)}\nЕсть:  {string.Join(' ', actual)}");
    }

    private async Task<IReadOnlyList<MediaInfo?>> ReadAllAsync(IReadOnlyList<string> files)
    {
        List<MediaInfo?> found = [];
        foreach (var file in files)
        {
            found.Add(File.Exists(file) ? await ReadAsync(file) : null);
        }

        return found;
    }

    private Task<MediaInfo> ReadAsync(string file) => new MediaReader(clips.Tools).ReadAsync(file, Token);
    private static MontageClip Clip(MediaInfo media, double start, double end) => new(media, S(start), S(end));
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private static LayerItem Text(int id, double at, double length) => new(id, S(at)) { Text = new MontageCaption("Т"), TextLength = S(length) };

    private static MontageLayer Texts(int id, params (double At, double Length)[] items) =>
        new(id, LayerKind.Text, "", [.. items.Select((t, i) => Text(id + 1 + i, t.At, t.Length))]);

    private static IEnumerable<double> Places(Montage montage, int layer) => montage.Layers[layer].Items.Select(i => i.At.TotalSeconds);
    private static IEnumerable<double> Starts(Montage montage) => Enumerable.Range(0, montage.Clips.Count).Select(i => montage.StartOf(i).TotalSeconds);

    private static MediaInfo Fake(string name) => new()
    {
        Path = name, Format = "mp4", Size = 1000, Duration = S(1000),
        Tracks = [new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "h264", Width = 320, Height = 240, FrameRate = 25 }],
    };

    private sealed class Shares(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
