// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Conversion;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Раздел «Монтаж» в настоящем окне: мышь, клавиши, настройки, очередь.</summary>
public sealed class MontageWindowTests(NumberedClips clips, SampleMedia samples) : WindowTests, IClassFixture<NumberedClips>
{
    [AvaloniaFact]
    public async Task One_video_is_trimmed_without_loss()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        Assert.Equal(8, montage.Timeline.Length, 1);
        Assert.True(montage.IsCopied);
        Assert.False(montage.IsChanged);

        // Клавиши: указатель на 3,2 с, начало отсюда; указатель у конца, конец досюда.
        montage.Seek(3.2);
        window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.None);
        Assert.Equal(3.2, montage.Clip!.Start.TotalSeconds, 2);
        await WaitAsync(() => montage.CanSnap);
        Assert.Contains("1,2", montage.Say);
        Assert.Equal(0, montage.Player.Position, 2);

        montage.SnapCommand.Execute(null);
        Assert.Equal(2, montage.Clip.Start.TotalSeconds, 2);
        Assert.False(montage.CanSnap);
        montage.SetEdge(isStart: false, "00:00:06.000");
        Assert.Equal(4, montage.Timeline.Length, 2);
        Assert.True(montage.IsChanged);

        await montage.StartCommand.ExecuteAsync(null);
        Assert.Equal(Section.Queue, main.Section);
        Assert.False(montage.IsChanged);
        var job = await FinishAsync(main);
        Assert.Equal("Первый 'день' – монтаж.mp4", job.Name);
        Assert.Equal(Enumerable.Range(50, 100), clips.Frames(job.Item.OutputPath));
        Shoot(window, "Montage-queue");
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Pieces_are_cut_moved_and_returned()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        montage.Seek(2);
        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
        Assert.Equal(2, montage.Shown.Clips.Count);
        Assert.Equal(1, montage.Selected);
        Assert.Equal(TimeSpan.FromSeconds(2), montage.Clip!.Start);
        Assert.Equal(2, montage.Player.Position, 2);

        montage.Seek(5);
        montage.CutCommand.Execute(null);
        montage.CutCommand.Execute(null);
        Assert.Equal(3, montage.Shown.Clips.Count);
        Assert.Contains(main.App.Toasts, t => t.Text == Strings.MontageCannotCut);

        // Средний кусок удалён, остальные поменялись местами.
        montage.Select(1);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal([0.0, 5], Starts(montage));
        montage.MoveLeftCommand.Execute(null);
        Assert.Equal([5.0, 0], Starts(montage));
        Assert.Equal(0, montage.Selected);

        for (var i = 0; i < 4; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        }

        Assert.Single(montage.Shown.Clips);
        for (var i = 0; i < 4; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        }

        Assert.Equal([5.0, 0], Starts(montage));
        Assert.False(montage.RedoCommand.CanExecute(null));

        // Каждый кусок отдельно.
        Pick(montage.Result, true);
        Assert.Equal("Первый 'день' – 1.mp4 … Первый 'день' – 2.mp4", montage.ResultHint);
        await montage.AddToQueueCommand.ExecuteAsync(null);
        Assert.Equal(2, main.Queue.Jobs.Count);
        Assert.False(montage.AddToQueueCommand.CanExecute(null));
        await CloseAsync(window);

        static IEnumerable<double> Starts(MontageViewModel montage) => montage.Shown.Clips.Select(c => Math.Round(c.Start.TotalSeconds, 2));
    }

    [AvaloniaFact]
    public async Task Different_videos_switch_to_exact_mode_by_themselves()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        await montage.AddAsync([clips.Hevc, clips.Logo]);
        Assert.Equal(2, montage.Shown.Clips.Count);
        Assert.Contains(main.App.Toasts, t => t.Text.Contains("знак.png"));
        Assert.False(montage.IsCopied);
        Assert.Equal(true, montage.How.Value);
        Assert.False(montage.How.Find(false).IsEnabled);
        Assert.Contains(Strings.MontageWhyCodec, montage.Say);

        // Лишний кусок убрали: снова без потерь, хотя пользователь ничего не выбирал.
        montage.DeleteCommand.Execute(null);
        Assert.True(montage.IsCopied);
        Assert.Equal(false, montage.How.Value);
        montage.UndoCommand.Execute(null);

        montage.Select(0);
        Pick(montage.Transition, TransitionKind.Fade);
        Assert.Equal(13.67, montage.Timeline.Length, 0.05);
        Assert.InRange(montage.Player.Position, 6, 7);
        montage.CaptionText = "Второй день\nпохода";
        montage.CaptionText = "Второй день\nпохода, утро";
        montage.UndoCommand.Execute(null);
        Assert.Equal("", montage.CaptionText);
        montage.RedoCommand.Execute(null);
        montage.UseWatermark(clips.Logo);
        montage.FadeOut.Value = 0.5;
        Pick(montage.Lines, 480);

        await montage.StartCommand.ExecuteAsync(null);
        var job = await FinishAsync(main);
        Assert.Equal(342, clips.Frames(job.Item.OutputPath).Length, 2.0);
        await CloseAsync(window);
    }

    /// <summary>Видно, что делает каждый переход и стиль, ещё до того как их выбрали.</summary>
    [AvaloniaFact]
    public async Task Effects_are_seen_before_they_are_chosen()
    {
        var (window, _, montage) = await OpenAsync(clips.First);
        Pick(montage.Tab, MontageTab.Effects);
        Assert.Equal(Strings.MontageTransitionNone, montage.TransitionHint);
        await montage.AddAsync([clips.Second]);

        // Выбран последний кусок: переход всё равно ставится на стык перед ним.
        Assert.Equal(1, montage.Selected);
        Assert.True(montage.CanChangeTransition);
        await WaitAsync(() => montage.Transition.Choices.OfType<TileChoice>().All(c => c.Sheet is not null));
        Settle();
        var tiles = Tiles("TransitionBox");
        Assert.Equal(48, tiles.Count);

        // Под мышью переход движется, без неё стоит.
        window.MouseMove(Center(tiles[1]));
        Settle();
        Assert.True(tiles[1].IsMoving);
        HashSet<int> seen = [];
        await WaitAsync(() =>
        {
            seen.Add(tiles[1].Frame);
            return seen.Count > 5;
        });
        Assert.False(tiles[2].IsMoving);

        // Щелчок ставит переход, плеер показывает его и останавливается на нём.
        // На слабом компьютере показ может закончиться раньше, чем вернётся управление, поэтому начало запоминаем.
        double? start = null;
        montage.Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerViewModel.IsPlaying) && montage.Player.IsPlaying)
            {
                start ??= montage.Player.Position;
            }
        };
        window.MouseDown(Center(tiles[1]), MouseButton.Left);
        window.MouseUp(Center(tiles[1]), MouseButton.Left);
        Assert.Equal(TransitionKind.Fade, montage.Shown.Clips[0].Transition);
        await WaitAsync(() => start is not null && !montage.Player.IsPlaying);
        Assert.InRange(start!.Value, 6, 6.5);
        Assert.InRange(montage.Player.Position, 7, 8);

        // Стили, а потом сравнение.
        Assert.False(montage.CanCompare);
        Pick(montage.Part, EffectsPart.Picture);

        // Указатель уходит с перехода туда, где виден только выбранный кусок.
        Assert.Equal(1, montage.Shown.At(TimeSpan.FromSeconds(montage.Player.Position)).Index);
        Assert.InRange(montage.Player.Position, montage.Shown.StartOf(1).TotalSeconds + 1, montage.Timeline.Length);
        await WaitAsync(() => montage.Style.Choices.OfType<TileChoice>().All(c => c.Sheet is not null));
        Settle();
        tiles = Tiles("StyleBox");
        Assert.Equal(32, tiles.Count);
        window.MouseDown(Center(tiles[2]), MouseButton.Left);
        window.MouseUp(Center(tiles[2]), MouseButton.Left);
        Assert.Equal(PictureStyle.Sepia, montage.Clip!.Effects.Style);
        Assert.True(montage.CanCompare);
        montage.Seek(12);
        montage.IsCompared = true;
        Assert.True(montage.IsCompareSeen);
        montage.Seek(3);
        Assert.False(montage.IsCompareSeen);
        montage.Seek(12);
        Assert.True(montage.Part.Find(EffectsPart.Picture).IsMarked);

        // Сброс и повтор касаются только открытой части.
        montage.CaptionText = "Надпись";
        montage.EffectsEverywhereCommand.Execute(null);
        Assert.All(montage.Shown.Clips, c => Assert.Equal(PictureStyle.Sepia, c.Effects.Style));
        Assert.Null(montage.Shown.Clips[0].Effects.Caption);
        montage.ResetEffectsCommand.Execute(null);
        Assert.Equal(PictureStyle.None, montage.Clip!.Effects.Style);
        Assert.Equal("Надпись", montage.CaptionText);
        Assert.False(montage.IsPartChanged);
        montage.UndoCommand.Execute(null);

        // На других вкладках сравнение не мешает.
        Pick(montage.Tab, MontageTab.Cut);
        Assert.False(montage.IsCompareSeen);
        await CloseWithoutSavingAsync();

        List<PreviewTile> Tiles(string name) => [.. window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == name).GetVisualDescendants().OfType<PreviewTile>()];
        Point Center(Visual tile) => tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
        async Task CloseWithoutSavingAsync()
        {
            window.Close();
            await WaitAsync(() => window.DataContext is MainViewModel { App.Dialog: not null } || !window.IsVisible);
            ((MainViewModel)window.DataContext!).App.Dialog?.Finish("no");
            await WaitAsync(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task Track_obeys_the_mouse()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        await WaitAsync(() => montage.Shown.Clips.All(c => montage.Files.KeyframesBetween(c.Source, 0, 8).Count == 4));
        Settle();
        var track = window.GetVisualDescendants().OfType<TimelineView>().Single();
        var line = montage.Timeline;

        Press(4, 10);
        Release(4, 10);
        Assert.Equal(4, montage.Player.Position, 1);
        Press(12, 90);
        Release(12, 90);
        Assert.Equal(1, montage.Selected);
        Assert.Equal(12, montage.Player.Position, 1);

        // Левый край второго куска прилипает к ключевому кадру на 2 с.
        var from = line.X(8) + 4;
        var by = 2.05 * line.PixelsPerSecond;
        window.MouseDown(At(from, 90), MouseButton.Left);
        window.MouseMove(At(from + (by / 2), 90));
        window.MouseMove(At(from + by, 90));
        Assert.Equal(2, montage.Clip!.Start.TotalSeconds, 2);
        Shoot(window, "Montage-drag");
        window.MouseUp(At(from + by, 90), MouseButton.Left);
        Assert.Equal(14, line.Length, 1);
        montage.UndoCommand.Execute(null);
        Assert.Equal(16, line.Length, 1);

        // Второй кусок перетащили в начало.
        Press(12, 90);
        window.MouseMove(At(line.X(6), 90));
        window.MouseMove(At(line.X(1), 90));
        Release(1, 90);
        Assert.Equal(clips.Second, montage.Shown.Clips[0].Source.Path);

        // Ctrl и колесо приближают, место под мышью не уезжает.
        var before = line.At(400);
        window.MouseWheel(At(400, 90), new Vector(0, 3), RawInputModifiers.Control);
        Assert.True(line.Zoom > 0);
        Assert.Equal(before, line.At(400), 1);

        // Пробел включает видео, даже если только что нажали кнопку.
        window.GetVisualDescendants().OfType<Button>().First(b => b.Command == montage.CutCommand).Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.True(montage.Player.IsPlaying);
        Assert.Equal(2, montage.Shown.Clips.Count);
        main.Section = Section.Queue;
        Assert.False(montage.Player.IsPlaying);

        // Выход спрашивает о монтаже.
        window.Close();
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.Equal(Section.Montage, main.Section);
        main.App.Dialog!.Finish("no");
        await WaitAsync(() => !window.IsVisible);

        void Press(double time, double y) => window.MouseDown(At(line.X(time), y), MouseButton.Left);
        void Release(double time, double y) => window.MouseUp(At(line.X(time), y), MouseButton.Left);
        Point At(double x, double y) => track.TranslatePoint(new Point(x, y), window)!.Value;
    }

    [AvaloniaFact]
    public async Task Montage_looks_right()
    {
        var pictures = Environment.GetEnvironmentVariable("UMC_CLIPS") is { Length: > 0 } folder
            ? Directory.GetFiles(folder).Order().ToArray()
            : [samples.Series, samples.Phone];
        var (window, _, montage) = await OpenAsync(pictures[0]);
        Shoot(window, "Montage-one");
        await montage.AddAsync(pictures[1..]);
        montage.Seek(montage.Timeline.Length * 0.2);
        montage.CutCommand.Execute(null);
        for (var i = 0; i < 40; i++)
        {
            Settle();
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        foreach (var (name, width, height) in new[] { ("", 1440.0, 860.0), ("-small", window.MinWidth, window.MinHeight) })
        {
            (window.Width, window.Height) = (width, height);
            Pick(montage.Tab, MontageTab.Cut);
            Settle();
            Shoot(window, "Montage" + name);
            montage.Select(1);
            Pick(montage.Tab, MontageTab.Effects);
            Pick(montage.Part, EffectsPart.Transition);
            Pick(montage.Transition, name.Length == 0 ? TransitionKind.WipeLeft : TransitionKind.CircleOpen);
            montage.CaptionText = "Надпись";
            await WaitAsync(() => montage.Player.IsPlaying);
            await WaitAsync(() => !montage.Player.IsPlaying);
            await ShootPartAsync("transition");
            Pick(montage.Part, EffectsPart.Picture);
            Pick(montage.Style, PictureStyle.Sepia);
            montage.IsCompared = true;
            await ShootPartAsync("picture");
            // Части цвета нужно больше места по высоте, поэтому окно для снимка делаем выше.
            var shortHeight = window.Height;
            window.Height = 1010;
            Pick(montage.Part, EffectsPart.Color);
            montage.ColorKnobs[0].Value = 25;
            montage.ShadowsWheel.X = 30;
            montage.ShadowsWheel.Y = -15;
            montage.Curve.Shadows = -40;
            Pick(montage.Lut, "warm");
            await ShootPartAsync("color");
            // Второй снимок – ниже по панели: кривая яркости и сброс цвета.
            if (window.GetVisualDescendants().OfType<ToneCurveBox>().FirstOrDefault()?.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is { } panel)
            {
                panel.Offset = new Vector(0, 340);
                await ShootPartAsync("color-curve");
                panel.Offset = new Vector(0, 0);
            }

            window.Height = shortHeight;
            Pick(montage.Part, EffectsPart.Caption);
            await ShootPartAsync("caption");
            Pick(montage.Part, EffectsPart.Speed);
            Pick(montage.Speed, 2.0);
            await ShootPartAsync("speed");

            async Task ShootPartAsync(string part)
            {
                for (var i = 0; i < 35; i++)
                {
                    Settle();
                    await Task.Delay(100, TestContext.Current.CancellationToken);
                }

                Shoot(window, $"Montage-{part}{name}");
            }

            Pick(montage.Tab, MontageTab.Whole);
            montage.UseWatermark(clips.Logo);
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            Settle();
            Shoot(window, "Montage-whole" + name);

            // Графики слева и цвет справа: так это выглядит на макете.
            montage.IsExtended = true;
            await WaitAsync(() => montage.Player.Frame is not null);
            Pick(montage.LeftTab, LeftPane.Scopes);
            Pick(montage.Tab, MontageTab.Effects);
            Pick(montage.Part, EffectsPart.Color);
            Pick(montage.ColorTab, ColorPage.Wheels);
            await WaitAsync(() => montage.Scope is { } scope && scope.Luma.Sum() > 100);
            await ShootPartAsync("scopes");
            montage.IsExtended = false;
        }

        Assert.Equal(pictures.Length + 1, montage.Shown.Clips.Count);
        window.Close();
    }

    private async Task<(MainWindow Window, MainViewModel Main, MontageViewModel Montage)> OpenAsync(params string[] files)
    {
        var (window, main) = await OpenAsync(clips.Tools);
        main.Section = Section.Montage;
        await main.DropAsync(files);
        Assert.Equal(Section.Montage, main.Section);
        Settle();
        return (window, main, main.Montage);
    }

    private static async Task<JobViewModel> FinishAsync(MainViewModel main)
    {
        var job = main.Queue.Jobs.Single();
        await WaitAsync(() => job.IsDone || job.IsFailed);
        Assert.True(job.IsDone, string.Join("\n", job.Log.Select(l => l.Text)));
        return job;
    }

    private static void Pick(Picker picker, object value) => picker.Selected = picker.Find(value);
}
