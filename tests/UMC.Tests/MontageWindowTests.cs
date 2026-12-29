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

    /// <summary>Вкладки свойств: «Информация», «Эффекты», «Переходы» — как в макете.</summary>
    [AvaloniaFact]
    public async Task Tabs_are_named_like_the_layout()
    {
        var (window, _, montage) = await OpenAsync(clips.First, clips.Second);
        Pick(montage.Tab, MontageTab.Cut);
        Assert.Equal(Strings.MontageTabCut, montage.Tab.Selected!.Text);

        // Вкладок ровно три в обоих режимах: своей вкладки у переходов нет — они раздел эффектов.
        Assert.Equal(3, montage.Tab.Choices.Count);
        montage.IsExtended = true;
        Settle();
        Assert.Equal(3, montage.Tab.Choices.Count);

        // Переход открывается разделом на вкладке «Эффекты».
        montage.OpenTransition(0);
        Settle();
        Assert.Equal(MontageTab.Effects, montage.Tab.Value);
        Assert.Equal(EffectsPart.Transition, montage.Part.Value);

        var tiles = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "TransitionBox")
            .GetVisualDescendants().OfType<PreviewTile>().ToList();
        Assert.Equal(48, tiles.Count);
        Assert.True(tiles[0].IsEffectivelyVisible);

        // Полоска разделов остаётся на месте и у перехода: иначе из него не выйти.
        var parts = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Classes.Contains("parts"));
        Assert.True(parts.IsEffectivelyVisible);

        // Ждём картинки переходов: без них снимок покажет пустые плитки.
        await WaitAsync(() => montage.Transition.Choices.OfType<TileChoice>().All(c => c.Sheet is not null));
        Settle();
        Shoot(window, "Montage-transitions-tab");

        // Обратно в простой режим — по-прежнему три вкладки.
        montage.IsExtended = false;
        Settle();
        Assert.Equal(3, montage.Tab.Choices.Count);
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
        // Вкладка эффектов открывается стопкой, переход — раздел, который открывают сам.
        Pick(montage.Part, EffectsPart.Transition);
        Settle();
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

        // Стопки эффектов стоят выше настроек: до плиток стилей панель прокручивается.
        tiles[2].BringIntoView();
        Settle();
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

            // Графики и цвет: графики живут в «Информации», цвет — на вкладке «Эффекты».
            montage.IsExtended = true;
            await WaitAsync(() => montage.Player.Frame is not null);
            Pick(montage.Tab, MontageTab.Cut);
            await WaitAsync(() => montage.Scope is { } scope && scope.Luma.Sum() > 100);
            Settle();
            Shoot(window, "Montage-info-scopes");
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

    [AvaloniaFact]
    public async Task Effect_stack_grows_and_keeps_the_order()
    {
        var (window, _, montage) = await OpenAsync(clips.First);
        await WaitAsync(() => montage.Clip is not null);

        // Стопки — в расширенном режиме, на вкладке «Эффекты».
        montage.IsExtended = true;
        Settle();
        Pick(montage.Tab, MontageTab.Effects);
        Pick(montage.Part, EffectsPart.Picture);
        Settle();
        Assert.True(montage.IsEffectsBodySeen);

        // Стопки пусты: у видео и у звука по нулю.
        Assert.Empty(montage.VideoEffects);
        Assert.Empty(montage.AudioEffects);
        Assert.True(montage.IsVideoStackEmpty);
        Assert.Equal("0", montage.VideoFxCount);

        var vignette = montage.EffectNameOf(EffectKind.Vignette);
        var grain = montage.EffectNameOf(EffectKind.Grain);

        // Полка над дорожками знает все виды: виньетка и зерно на ней есть.
        Assert.Contains(montage.ShelfVideoKinds, c => Equals(c.Value, EffectKind.Vignette));
        Assert.Contains(montage.ShelfKinds, c => Equals(c.Value, EffectKind.Volume));

        // Щелчок по кирпичику кладёт эффект на выбранный кусок; второй встаёт за первым.
        montage.AddEffectCommand.Execute(EffectKind.Vignette);
        Assert.Single(montage.VideoEffects);
        Assert.Equal(vignette, montage.VideoEffects[0].Name);
        Assert.True(montage.HasEffectOnClip(EffectKind.Vignette));
        montage.AddEffectCommand.Execute(EffectKind.Grain);
        Settle();
        Assert.Equal([EffectKind.Vignette, EffectKind.Grain], montage.Clip!.EffectStack.Items.Select(i => i.Kind));
        Assert.Equal("2", montage.VideoFxCount);
        Assert.False(montage.IsVideoStackEmpty);

        // Настройки идут в стопку: виньетка и зерно видны в наборе для рендера.
        montage.ColorKnobs.Single(k => k.Label == Strings.MontageVignette).Value = 40;
        montage.ColorKnobs.Single(k => k.Label == Strings.MontageGrain).Value = 20;
        Assert.Equal(40, montage.Clip!.Effects.Vignette);
        Assert.Equal(20, montage.Clip.Effects.Grain);
        Assert.Contains("40", montage.VideoEffects[0].Summary);

        // Первый выключили: он лежит в стопке, но картинку не меняет.
        montage.VideoEffects[0].IsEnabled = false;
        Settle();
        Assert.False(montage.Clip!.EffectStack.Items[0].IsEnabled);
        Assert.Equal(0, montage.Clip.Effects.Vignette);
        Assert.Equal(20, montage.Clip.Effects.Grain);
        Assert.Equal(40, montage.Clip.EffectStack.Items[0].Settings.Vignette);
        Assert.True(montage.VideoEffects[0].IsOff);

        // Стрелка вниз переставляет, порядок в стопке меняется.
        montage.VideoEffects[0].MoveDownCommand.Execute(null);
        Settle();
        Assert.Equal([EffectKind.Grain, EffectKind.Vignette], montage.Clip!.EffectStack.Items.Select(i => i.Kind));
        Assert.Equal(0, montage.VideoEffects[0].Index);
        Assert.Equal(1, montage.VideoEffects[1].Index);
        Assert.False(montage.VideoEffects[0].CanMoveUp);
        Assert.True(montage.VideoEffects[0].CanMoveDown);

        // Перетаскивание за ручку возвращает виньетку наверх.
        var grips = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("fxgrip")).ToList();
        Assert.Equal(2, grips.Count);
        Point Center(Visual what) => what.TranslatePoint(new Point(what.Bounds.Width / 2, what.Bounds.Height / 2), window)!.Value;
        var fxScroll = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "EffectsScroll");
        fxScroll.Offset = new Vector(0, 0);
        Settle();
        // Стопка живёт в своей прокрутке: строку сначала показываем целиком.
        grips[1].BringIntoView();
        Settle();
        var from = Center(grips[1]);
        var to = Center(grips[0]);
        var view = window.GetVisualDescendants().OfType<MontageView>().First();
        window.MouseDown(from, MouseButton.Left);
        Settle();
        var under = string.Join(" / ", window.GetVisualsAt(from).Take(4).Select(v => v.GetType().Name));
        Assert.True(
            view.DraggedRow is not null,
            $"нажатие на ручку не взяло строку: точка {from}, под ней {under}; ручки: " +
            string.Join(", ", grips.Select(g => $"{g.DataContext?.GetType().Name} в {Center(g)}")));
        // Ведём в два шага: так перетаскивание доходит и на медленной машине.
        window.MouseMove(new Point(from.X, (from.Y + to.Y) / 2));
        Settle();
        window.MouseMove(to);
        Settle();
        window.MouseUp(to, MouseButton.Left);
        Settle();
        Assert.Equal([EffectKind.Vignette, EffectKind.Grain], montage.Clip!.EffectStack.Items.Select(i => i.Kind));

        // В расширенном режиме эффекты берут из дока «Эффекты» слева, как в Kdenlive.
        Pick(montage.LeftTab, LeftPane.Effects);
        Settle();
        Assert.True(montage.IsFxBrowserSeen);
        var rows = window.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("fxrow") && b.IsEffectivelyVisible)
            .ToList();
        Assert.Contains(rows, row => row.DataContext is Choice { Value: EffectKind.Vignette });
        Shoot(window, "Montage-effects-browser");

        // Снятый эффект удаляется из стопки.
        montage.VideoEffects[1].RemoveCommand.Execute(null);
        Settle();
        Assert.Equal([EffectKind.Vignette], montage.Clip!.EffectStack.Items.Select(i => i.Kind));

        // Взяли для звука: своя половина и свой счётчик.
        Assert.DoesNotContain(montage.ShelfVideoKinds, c => Equals(c.Value, EffectKind.Volume));
        montage.AddEffectCommand.Execute(EffectKind.Volume);
        Settle();
        Assert.Single(montage.AudioEffects);
        Assert.Equal("1", montage.AudioFxCount);
        Assert.Single(montage.VideoEffects);
        montage.AudioEffects[0].IsEnabled = false;
        Settle();
        Assert.Equal(100, montage.Clip!.Effects.Volume);
        montage.AudioEffects[0].IsEnabled = true;
        Settle();

        // Копирование уносит всю стопку, пустая стопка получает её обратно.
        montage.CopyEffectsCommand.Execute(null);
        while (montage.VideoEffects.Count > 0)
        {
            montage.VideoEffects[0].RemoveCommand.Execute(null);
        }

        while (montage.AudioEffects.Count > 0)
        {
            montage.AudioEffects[0].RemoveCommand.Execute(null);
        }

        Settle();
        Assert.Empty(montage.Clip!.EffectStack.Items);
        montage.PasteEffectsCommand.Execute(null);
        Settle();
        Assert.Equal([EffectKind.Vignette, EffectKind.Volume], montage.Clip!.EffectStack.Items.Select(i => i.Kind));

        Assert.Single(montage.VideoEffects);
        Assert.Single(montage.AudioEffects);

        var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "EffectsScroll");
        scroll.Offset = new Vector(0, 0);
        Settle();
        Shoot(window, "Montage-effects-stack");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Info_shows_the_file_and_graph_views_switch()
    {
        var (window, main, montage) = await OpenAsync(samples.Series);
        await WaitAsync(() => montage.Clip is not null);
        (window.Width, window.Height) = (1440, 1140);
        Pick(montage.Tab, MontageTab.Cut);
        Settle();
        Assert.True(montage.IsInfoSeen);
        Assert.Equal(Path.GetFileName(samples.Series), montage.InfoName);
        Assert.Equal(samples.Series, montage.InfoPath);

        // Сведения о видео: формат, кадр, длительность, битрейт, размер, дата съёмки.
        Assert.Equal(
            [Strings.InfoFormat, Strings.InfoFrame, Strings.InfoLength, Strings.InfoBitrate, Strings.InfoSize, Strings.InfoShot],
            montage.VideoRows.Select(r => r.Label));
        Assert.Contains("×", montage.VideoRows[1].Value);
        Assert.Contains("к/с", montage.VideoRows[1].Value);
        Assert.Matches(@"^00:00:0\d:\d\d$", montage.VideoRows[2].Value);
        Assert.Contains("МБ", montage.VideoRows[4].Value);

        // Сведения о звуке: кодек, каналы, громкость и пик.
        Assert.Equal(
            [Strings.InfoCodec, Strings.InfoChannels, Strings.InfoLoudness, Strings.InfoPeak],
            montage.SoundRows.Select(r => r.Label));
        var channels = montage.SoundRows[1].Value;
        Assert.True(
            channels.Contains(Strings.InfoMono) || channels.Contains(Strings.InfoStereo) || channels.Contains(Strings.InfoMulti),
            channels);
        Assert.Contains("кГц", channels);

        // Громкость считается один раз по всему звуку: сначала прочерк, потом цифры.
        await WaitAsync(() =>
            montage.SoundRows[2].Value != "—" && montage.SoundRows[3].Value != "—");
        Assert.Contains("LUFS", montage.SoundRows[2].Value);
        Assert.Contains(Strings.MontageDecibels, montage.SoundRows[3].Value);

        // Графики: вид переключается и запоминается в настройках.
        Assert.True(montage.IsLumaWaveSeen);
        Assert.Equal(ScopeView.Wave, main.App.Settings.MontageScopeView);

        Pick(montage.ScopeViewMode, ScopeView.Rose);
        Settle();
        Assert.True(montage.IsLumaRoseSeen);
        Assert.False(montage.IsLumaWaveSeen);
        Assert.Equal(ScopeView.Rose, main.App.Settings.MontageScopeView);
        var roses = window.GetVisualDescendants().OfType<RoseBox>().ToList();
        Assert.Equal(2, roses.Count);
        Assert.True(roses.Single(r => !r.IsRing).IsEffectivelyVisible);
        Assert.False(roses.Single(r => r.IsRing).IsEffectivelyVisible);

        Pick(montage.ScopeViewMode, ScopeView.Ring);
        Settle();
        Assert.True(roses.Single(r => r.IsRing).IsEffectivelyVisible);
        Assert.True(montage.IsLumaRingSeen);

        Pick(montage.ScopeViewMode, ScopeView.Bars);
        Settle();
        Assert.True(montage.IsLumaBarsSeen);
        Assert.True(window.GetVisualDescendants().OfType<HistogramBox>().Single(v => v.Name == "InfoHistogram").IsEffectivelyVisible);

        // Таймкод кадра и уровень звука.
        Assert.Matches(@"^00:00:0\d:\d\d$", montage.InfoFrameTime);
        var level = window.GetVisualDescendants().OfType<SoundLevelBox>().Single(v => v.Name == "InfoLevelBox");
        await WaitAsync(() => level.IsVisible && montage.SoundWave is { Count: > 0 });
        Settle();
        Assert.True(montage.IsSoundLevelSeen);
        Assert.Equal(montage.SoundWave!.IsStereo ? Strings.InfoLevelStereo : Strings.InfoLevelMono, montage.SoundLevelHint);
        Assert.True(montage.SoundTo > montage.SoundFrom);
        Assert.Same(montage.SoundWave, level.Sound);
        Assert.Equal(montage.SoundTo, level.To);

        // Снимки для владельца: сведения о файле и графики под ними.
        Pick(montage.ScopeViewMode, ScopeView.Wave);
        montage.Seek(3);
        await WaitAsync(() => montage.Scope is { } scope && scope.Chroma.Max() > 20);
        await WaitAsync(() => montage.InfoFrameTime.StartsWith("00:00:03", StringComparison.Ordinal));
        Settle();
        var panel = window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "EffectsScroll");
        panel.Offset = new Vector(0, 0);
        Settle();
        Shoot(window, "Montage-info");
        panel.Offset = new Vector(0, 270);
        Settle();
        Shoot(window, "Montage-info-graphs");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Right_click_on_a_clip_gives_the_kdenlive_menu()
    {
        var (window, _, montage) = await OpenAsync(clips.First);
        await WaitAsync(() => montage.Clip is not null);
        (window.Width, window.Height) = (1440, 900);
        Settle();

        // Правая кнопка на куске: он сначала выбирается, потом открывается меню.
        var track = window.GetVisualDescendants().OfType<TimelineView>().Single();
        var line = montage.Timeline;
        var at = track.TranslatePoint(new Point(line.X(4), 90), window)!.Value;
        window.MouseDown(at, MouseButton.Right);
        Settle();
        Assert.Equal(0, montage.Selected);

        // Меню открылось на самом деле: в окне есть его пункты.
        var shown = window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().ToList();
        var presenter = Assert.Single(shown);
        var visible = presenter.GetVisualDescendants().OfType<MenuItem>().Select(i => i.Header).OfType<string>().ToList();
        Assert.Contains(Strings.MontageMarkToggle, visible);
        Assert.Contains(Strings.MontageDelete, visible);

        // Пункты идут группами, как в макете: маркеры, участок, звук, кадр и скорость, эффекты.
        var rows = montage.ClipMenu(isClip: true, isMark: false);
        var headers = rows.Where(r => r.Kind != MenuRowKind.Separator).Select(r => r.Header).ToList();
        Assert.Equal(
            [
                Strings.MontageMarkToggle, Strings.MontageMarkEdit, Strings.MontageMarkLock, Strings.MontageMarkExport,
                Strings.MontageMarkGo, Strings.MontageSetIn, Strings.MontageSetOut,
                Strings.MontageSplitSound, Strings.MontageFreeze, Strings.MontageSpeedMenu,
                Strings.MontageAddEffect, Strings.MontageCopyEffects, Strings.MontageDelete,
            ],
            headers);
        Assert.Equal(4, rows.Count(r => r.Kind == MenuRowKind.Separator));

        // «Добавить эффект» — подменю со всеми видами; наложенные уже помечены.
        var add = rows.Single(r => r.Header == Strings.MontageAddEffect);
        Assert.Equal(MenuRowKind.Submenu, add.Kind);
        Assert.Equal(montage.ShelfKinds.Count, add.Items!.Count);
        Assert.Contains(add.Items!, r => r.Header == montage.EffectNameOf(EffectKind.Vignette));
        Assert.Contains(rows, r => r.Header == Strings.MontageSetIn && r.Icon == IconKind.SetStart && r.Keys == "I");
        Assert.Contains(rows, r => r.Header == Strings.MontageDelete && r.Icon == IconKind.Trash && r.Keys == "Delete");
        Assert.Contains(rows, r => r.Header == Strings.MontageSplitSound && r.Hint == Strings.MontageSplitSoundHint);
        Assert.Contains(rows, r => r.Header == Strings.MontageMarkLock && r.Kind == MenuRowKind.Toggle && !r.IsChecked);

        var panel = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "EffectsScroll");
        panel.Offset = new Vector(0, 0);
        Settle();
        Shoot(window, "Montage — меню куска");
        window.MouseUp(at, MouseButton.Right);
        Settle();

        // «Отделить звук» уводит звук на дорожку, видео остаётся на месте.
        montage.SplitSoundCommand.Execute(null);
        Settle();
        Assert.True(montage.Shown.Clips[0].IsSoundDetached);
        var sound = Assert.Single(montage.Shown.Layers);
        Assert.Equal(LayerKind.Audio, sound.Kind);
        Assert.Single(sound.Items);
        Assert.False(montage.IsSplitSoundSeen);
        Assert.DoesNotContain(
            montage.ClipMenu(isClip: true, isMark: false),
            r => r.Header == Strings.MontageSplitSound);

        // У немого куска этого пункта тоже нет.
        await montage.AddAsync([clips.Silent]);
        montage.Seek(montage.Timeline.Length - 1);
        await WaitAsync(() => montage.Selected == montage.Shown.Clips.Count - 1);
        Assert.False(montage.IsSplitSoundSeen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Markers_can_be_locked_and_exported()
    {
        var (window, _, montage) = await OpenAsync(clips.First);
        await WaitAsync(() => montage.Clip is not null);
        (window.Width, window.Height) = (1440, 900);

        // Две метки: у 1-й и у 3-й секунды.
        montage.Seek(1);
        montage.ToggleMarkCommand.Execute(null);
        montage.Seek(3);
        montage.ToggleMarkCommand.Execute(null);
        Settle();
        Assert.Equal(2, montage.Marks.Count);

        // Запертые метки не убираются, пока их не разблокируют.
        montage.ToggleMarksLockCommand.Execute(null);
        Assert.True(montage.IsMarksLocked);
        montage.Seek(1);
        montage.ToggleMarkCommand.Execute(null);
        Assert.Equal(2, montage.Marks.Count);
        montage.RemoveMarkCommand.Execute(null);
        Assert.Equal(2, montage.Marks.Count);
        montage.ToggleMarksLockCommand.Execute(null);
        Assert.False(montage.IsMarksLocked);

        // Экспорт: время и заметка построчно.
        var path = Path.Combine(Path.GetTempPath(), "главы.txt");
        await montage.ExportMarksToAsync(path);
        var lines = await File.ReadAllLinesAsync(path);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("00:00:01", lines[0]);
        File.Delete(path);

        // «Перейти к маркеру» ставит плеер на место метки.
        montage.Seek(0);
        montage.GoToMarkCommand.Execute(montage.Marks[1]);
        Settle();
        Assert.Equal(3, montage.Player.Position, 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Effect_is_dragged_from_the_list_onto_another_clip()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        montage.IsExtended = true;
        Settle();
        Pick(montage.Tab, MontageTab.Effects);
        Pick(montage.Part, EffectsPart.Picture);
        // Эффекты берут из дока «Эффекты» слева — как в Kdenlive.
        Pick(montage.LeftTab, LeftPane.Effects);
        Settle();

        var tracks = window.GetVisualDescendants().OfType<TracksView>().First(t => t.IsEffectivelyVisible);
        var line = montage.Timeline;
        var vignette = montage.EffectNameOf(EffectKind.Vignette);

        // Второй кусок пока чист: на нём ничего нет.
        Assert.Equal(0, montage.ClipEffectsAt(1));

        // Берём виньетку из списка эффектов слева.
        var kind = window.GetVisualDescendants().OfType<Border>()
            .First(b => b.Classes.Contains("fxrow") && b.IsEffectivelyVisible && b.DataContext is Choice { Value: EffectKind.Vignette });
        var from = Center(kind);
        var to = At(line.X(montage.Shown.StartOf(1).TotalSeconds + 0.5), Y(0));

        window.MouseDown(from, MouseButton.Left);
        Settle();
        Assert.Equal(EffectKind.Vignette, montage.DraggedEffect);
        window.MouseMove(from + new Point(12, 8));
        window.MouseMove(to);
        Settle();

        // Пока эффект в руке, подсвечен кусок, на который он встанет.
        Assert.Equal(EffectKind.Vignette, montage.DraggedEffect);
        Assert.Equal(1, montage.EffectDropClip);
        Shoot(window, "Montage-fx-drag");

        window.MouseUp(to, MouseButton.Left);
        Settle();

        // Эффект лёг на второй кусок и открылся его список.
        Assert.Null(montage.DraggedEffect);
        Assert.Equal(1, montage.Selected);
        Assert.Contains(montage.Shown.Clips[1].EffectStack.Items, item => item.Kind == EffectKind.Vignette);
        Assert.Empty(montage.Shown.Clips[0].EffectStack.Items);
        Assert.Contains(montage.VideoEffects, row => row.Name == vignette);
        Assert.Equal("1", montage.VideoFxCount);
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "EffectsScroll").Offset = new Vector(0, 0);
        Settle();
        Shoot(window, "Montage-fx-dropped");

        // Второй раз тот же эффект не кладётся: он уже есть на куске.
        montage.BeginEffectDrag(EffectKind.Vignette);
        montage.DropEffect(1);
        Assert.Single(montage.Shown.Clips[1].EffectStack.Items);

        // Бросили мимо куска — ничего не меняется.
        montage.BeginEffectDrag(EffectKind.Grain);
        Assert.False(montage.DropEffect(null));
        Assert.Null(montage.DraggedEffect);
        Assert.Single(montage.Shown.Clips[1].EffectStack.Items);

        // Щелчок по куску с эффектами сам показывает, что на него наложено.
        Pick(montage.Tab, MontageTab.Cut);
        Settle();
        window.MouseDown(At(line.X(montage.Shown.StartOf(1).TotalSeconds + 0.5), Y(0)), MouseButton.Left);
        window.MouseUp(At(line.X(montage.Shown.StartOf(1).TotalSeconds + 0.5), Y(0)), MouseButton.Left);
        Settle();
        Assert.Equal(MontageTab.Effects, montage.Tab.Selected!.Value);

        window.Close();

        Point Center(Visual what) => what.TranslatePoint(new Point(what.Bounds.Width / 2, what.Bounds.Height / 2), window)!.Value;
        double Y(int row) => 26 + line.MarkLane - line.Top + montage.Rows[row].Top + (montage.Rows[row].Height / 2);
        Point At(double x, double y) => tracks.TranslatePoint(new Point(x, y), window)!.Value;
    }

    /// <summary>
    /// Бросок файла в монтаж: кусок встаёт туда, куда его бросили, — и на одной дорожке,
    /// и на многих. Раньше в простом режиме место броска терялось и кусок уезжал в конец.
    /// </summary>
    [AvaloniaFact]
    public async Task Dropped_file_lands_where_it_was_dropped_in_both_modes()
    {
        var (window, main, montage) = await OpenAsync(clips.First);
        Assert.False(montage.IsExtended);
        var before = montage.Timeline.Length;

        // Простой режим: одна дорожка, бросок в середину первого куска.
        await main.DropAsync([clips.Second], (0, 2));
        await WaitAsync(() => montage.Timeline.Length > before);
        Assert.Contains(Starts(montage), start => Math.Abs(start - 2) < 0.01);

        // Расширенный режим: бросок на главную дорожку в другое место тоже не сдвигает кусок в конец.
        montage.IsExtended = true;
        Settle();
        before = montage.Timeline.Length;
        await main.DropAsync([clips.Dense], (0, 5));
        await WaitAsync(() => montage.Timeline.Length > before);
        Assert.Contains(Starts(montage), start => Math.Abs(start - 5) < 0.01);
        Settle();
        window.Close();
        await WaitAsync(() => main.App.Dialog is not null || !window.IsVisible);
        main.App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);

        static double[] Starts(MontageViewModel montage) =>
            [.. Enumerable.Range(0, montage.Shown.Clips.Count).Select(i => montage.Shown.StartOf(i).TotalSeconds)];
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
