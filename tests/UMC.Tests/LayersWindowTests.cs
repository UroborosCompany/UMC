// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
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
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Расширенный режим монтажа в настоящем окне: дорожки, метки, тексты, проект.</summary>
public sealed class LayersWindowTests(NumberedClips clips) : WindowTests, IClassFixture<NumberedClips>
{
    [AvaloniaFact]
    public async Task Extended_mode_adds_tracks_and_simple_mode_keeps_them()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        Assert.False(montage.IsExtended);
        Assert.False(View<TracksView>(window).IsEffectivelyVisible);
        // В простом режиме клавиши дорожек молчат.
        window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
        Assert.Empty(montage.Shown.Layers);
        Assert.Empty(montage.Shown.Marks);

        montage.IsExtended = true;
        Settle();
        Assert.True(View<TracksView>(window).IsEffectivelyVisible);
        Assert.False(View<TimelineView>(window).IsEffectivelyVisible);
        Assert.Single(montage.Rows);
        Assert.Equal(2, montage.Bin.Count);

        // Метка: сразу можно печатать, буквы не срабатывают как клавиши.
        montage.Seek(3);
        window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None);
        Settle();
        Assert.Equal("MarkBox", (window.FocusManager!.GetFocusedElement() as TextBox)?.Name);
        window.KeyTextInput("Склеить");
        Assert.Equal("Склеить", Assert.Single(montage.Shown.Marks).Note);

        // Два текста в одно и то же время: на разных дорожках.
        montage.Seek(1);
        View<TracksView>(window).Focus();
        window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
        Settle();
        window.KeyTextInput("Раз");
        montage.AddTextCommand.Execute(null);
        montage.CaptionText = "Два";
        Assert.Equal(["Два", "Раз"], montage.Shown.Layers.SelectMany(l => l.Items).Select(i => i.Text!.Text).Order());
        Assert.Equal(2, montage.Rows.Count(r => r.Kind == LayerKind.Text));

        // Музыка без картинки встаёт на звуковую дорожку, видео поверх – на свою.
        var music = Music("Музыка.wav", 6);
        await montage.PutFilesAsync([music], MontageViewModel.NewRow, 2);
        await montage.PutFilesAsync([clips.Silent], MontageViewModel.NewRow, 5);
        Assert.Equal([LayerKind.Text, LayerKind.Text, LayerKind.Video, LayerKind.Video, LayerKind.Audio], montage.Rows.Select(r => r.Kind));

        // Значки дорожек как в Kdenlive: картинка и текст нумеруются снизу вверх (главная – V1), звук – сверху вниз.
        Assert.Equal(["V4", "V3", "V2", "V1", "A1"], montage.Rows.Select(r => r.Badge));
        Assert.True(montage.IsPlaceSeen);
        montage.ItemSize.Value = 40;
        montage.ItemX.Value = 25;
        Assert.Equal(16, montage.Shown.Length.TotalSeconds, 1);
        Settle();
        Shoot(window, "Layers");

        // Монитор клипа: файл из списка видно, не ставя его в ролик.
        Assert.False(montage.IsClipMonitorSeen);
        montage.ShowSourceCommand.Execute(montage.Bin[0]);
        await WaitAsync(() => montage.ClipPlayer.Frame is not null);
        // Кадр исходника: перематываем на середину и ждём, пока экран перерисуется.
        montage.ClipPlayer.Seek(4);
        for (var i = 0; i < 20; i++)
        {
            Settle();
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal(4, montage.ClipPlayer.Position, 1);
        Settle();
        Assert.True(montage.IsClipMonitorSeen);
        Assert.Equal(montage.Bin[0].Name, montage.ClipName);
        var monitor = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ClipMonitor");
        Assert.True(monitor.IsEffectivelyVisible);
        Assert.Single(monitor.GetVisualDescendants().OfType<VideoScreen>());
        Shoot(window, "Layers-clip");

        // В простом режиме второго монитора нет.
        montage.IsExtended = false;
        Settle();
        Assert.False(montage.IsClipMonitorSeen);
        montage.IsExtended = true;
        Settle();

        // Микшер справа от дорожек: полоса на каждую дорожку, громкость и тишина.
        var mixer = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MixerPane");
        Assert.True(mixer.IsEffectivelyVisible);
        Assert.Equal(montage.MixRows.Count, mixer.GetVisualDescendants().OfType<Slider>().Count());
        var strip = montage.MixRows[0];
        var gain = montage.Shown.Main.Gain;
        strip.Volume.Value = -18;
        Assert.Equal(-18, montage.Shown.Main.Gain);
        strip.IsMuted = true;
        Assert.True(montage.Shown.Main.IsMuted);
        strip.IsMuted = false;
        strip.Volume.Value = gain;
        Settle();
        Shoot(window, "Layers-mixer");

        // В простом режиме микшера нет.
        montage.IsExtended = false;
        Settle();
        Assert.False(mixer.IsEffectivelyVisible);
        montage.IsExtended = true;
        Settle();

        // Простой режим ничего не теряет и говорит об этом.
        var before = montage.Shown;
        montage.IsExtended = false;
        Settle();
        Assert.True(montage.IsMoreHidden);
        Assert.True(View<TimelineView>(window).IsEffectivelyVisible);
        Assert.True(before.LooksLike(montage.Shown));
        Shoot(window, "Layers-simple");
        montage.IsExtended = true;

        await montage.StartCommand.ExecuteAsync(null);
        var job = main.Queue.Jobs.Single();
        await WaitAsync(() => job.IsDone || job.IsFailed);
        Assert.True(job.IsDone, string.Join("\n", job.Log.Select(l => l.Text)));
        Assert.Equal(400, clips.Frames(job.Item.OutputPath).Length, 2.0);
        // Ролик в очереди, но проект с дорожками ещё не сохранён: о нём спросят.
        await CloseWithoutSavingAsync(window);
    }

    [AvaloniaFact]
    public async Task Tracks_obey_the_mouse()
    {
        var (window, _, montage) = await OpenAsync(clips.First, clips.Second);
        montage.IsExtended = true;
        await montage.PutFilesAsync([Music("Музыка.wav", 4)], MontageViewModel.NewRow, 1);
        Settle();
        var tracks = View<TracksView>(window);
        var line = montage.Timeline;
        var music = montage.Item!.Id;

        // Звук тянут вправо: у стыка кусков он прилипает.
        Drag(2, Y(1), 9.05, Y(1));
        Assert.Equal(montage.Shown.StartOf(1), montage.Shown.Find(music)!.At);

        // Без магнита – ровно туда, куда привели.
        window.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.None);
        Assert.False(montage.IsMagnet);
        Drag(9, Y(1), 8.05 + 1 - 3, Y(1));
        Assert.InRange(montage.Shown.Find(music)!.At.TotalSeconds, 4.9, 5.2);

        // Правый край подрезают.
        var end = montage.Shown.Find(music)!.End.TotalSeconds;
        DragX(line.X(end) - 5, Y(1), line.X(end - 1) - 5, Y(1));
        Assert.Equal(end - 1, montage.Shown.Find(music)!.End.TotalSeconds, 0.05);

        // Запертую дорожку мышь не двигает.
        montage.ToggleLockCommand.Execute(montage.Rows[1]);
        var at = montage.Shown.Find(music)!.At;
        Drag(6, Y(1), 2, Y(1));
        Assert.Equal(at, montage.Shown.Find(music)!.At);
        montage.ToggleLockCommand.Execute(montage.Rows[1]);

        // Второй кусок подняли на новую дорожку, потом вернули в начало главной.
        Drag(12, Y(0), 12, line.Rows + 60);
        Assert.Single(montage.Shown.Clips);
        Assert.Equal(2, montage.Rows.Count(r => r.Kind == LayerKind.Video));
        var upper = montage.Rows.First(r => r.Kind == LayerKind.Video && !r.IsMain);
        Settle();
        Drag(montage.Item!.At.TotalSeconds + 1, Middle(upper), 0.5, Middle(montage.Rows.Single(r => r.IsMain)));
        Assert.Equal([clips.Second, clips.First], montage.Shown.Clips.Select(c => c.Source.Path));

        // Файл из списка вытащили на дорожку.
        var before = montage.Shown.Clips.Count;
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "BinBox");
        Settle();
        var file = list.TranslatePoint(new Point(40, 20), window)!.Value;
        window.MouseDown(file, MouseButton.Left);
        window.MouseMove(file + new Point(20, 20));
        window.MouseMove(At(line.X(15), Middle(montage.Rows.Single(r => r.IsMain))));
        Shoot(window, "Layers-drag");
        window.MouseUp(At(line.X(15), Middle(montage.Rows.Single(r => r.IsMain))), MouseButton.Left);
        Assert.Equal(before + 1, montage.Shown.Clips.Count);

        await CloseWithoutSavingAsync(window);

        double Y(int row) => Middle(montage.Rows[row]);
        double Middle(LayerRow row) => 26 + line.MarkLane - line.Top + row.Top + (row.Height / 2);
        Point At(double x, double y) => tracks.TranslatePoint(new Point(x, y), window)!.Value;
        void Drag(double from, double y, double to, double toY) => DragX(line.X(from), y, line.X(to), toY);
        void DragX(double from, double y, double to, double toY)
        {
            window.MouseDown(At(from, y), MouseButton.Left);
            window.MouseMove(At((from + to) / 2, (y + toY) / 2));
            window.MouseMove(At(to, toY));
            window.MouseUp(At(to, toY), MouseButton.Left);
        }
    }

    [AvaloniaFact]
    public async Task Project_is_saved_opened_and_restored_after_a_crash()
    {
        var (window, main, montage) = await OpenAsync(clips.First, clips.Second);
        montage.IsExtended = true;
        montage.Seek(2);
        montage.AddTextCommand.Execute(null);
        montage.CaptionText = "День первый";
        montage.ToggleMarkCommand.Execute(null);
        montage.NoteText = "Начало";
        Assert.True(montage.IsChanged);

        var path = Path.Combine(Folder, "Поход.umcp");
        Assert.True(await montage.SaveToAsync(path));
        Assert.False(montage.IsChanged);
        Assert.Equal("Поход.umcp", montage.ProjectName);
        Assert.Contains("Поход", main.Title);
        var saved = montage.Shown;

        montage.DeleteCommand.Execute(null);
        montage.Select(1);
        montage.DeleteCommand.Execute(null);
        Assert.True(montage.IsChanged);

        // Копия на случай сбоя появляется сама и пропадает, когда всё сохранено.
        await montage.BackUpAsync();
        var backup = Directory.GetFiles(Path.Combine(Folder, "Настройки"), "montage-backup.umcp").Single();
        var crashed = await File.ReadAllBytesAsync(backup, TestContext.Current.CancellationToken);
        var left = montage.Shown;

        // Проект бросили в окно: программа спросит о правках и вернёт сохранённое.
        var open = main.DropAsync([path]);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("no");
        await open;
        Assert.Equal(saved.Clips.Count, montage.Shown.Clips.Count);
        Assert.Equal("День первый", montage.Shown.Layers.Single().Items.Single().Text!.Text);
        Assert.Equal("Начало", montage.Shown.Marks.Single().Note);
        Assert.False(montage.IsChanged);
        Assert.False(File.Exists(backup));
        await CloseAsync(window);
        main.Dispose();

        // Программа «упала»: копия осталась, при новом запуске её предлагают вернуть.
        await File.WriteAllBytesAsync(backup, crashed, TestContext.Current.CancellationToken);
        var opening = OpenAsync(clips.Tools);
        MainViewModel? next = null;
        await WaitAsync(() => (next = Current) is { App.Dialog: not null } && next != main);
        next!.App.Dialog!.Finish("yes");
        var (second, _) = await opening;
        await WaitAsync(() => next.Montage.HasClips);
        Assert.Equal(left.Clips.Count, next.Montage.Shown.Clips.Count);
        Assert.True(next.Montage.IsChanged);
        Assert.Equal("Поход.umcp", next.Montage.ProjectName);
        await CloseWithoutSavingAsync(second);
        Assert.False(File.Exists(backup));
    }

    [AvaloniaFact]
    public async Task Extended_mode_looks_right()
    {
        var pictures = Environment.GetEnvironmentVariable("UMC_CLIPS") is { Length: > 0 } folder
            ? Directory.GetFiles(folder).Order().ToArray()
            : [clips.First, clips.Second, clips.Hevc];
        var (window, _, montage) = await OpenAsync(pictures);
        montage.IsExtended = true;
        var length = montage.Timeline.Length;
        montage.Select(0);
        montage.NoteText = "Отсюда только тропа";
        montage.Seek(length * 0.05);
        montage.AddTextCommand.Execute(null);
        montage.CaptionText = "Поход по реке";
        montage.AddTextCommand.Execute(null);
        montage.CaptionText = "День второй";
        Pick(montage.CaptionPlaces, CaptionPlace.Top);
        await montage.PutFilesAsync([pictures[^1]], MontageViewModel.NewRow, length * 0.12);
        montage.ItemSize.Value = 35;
        montage.ItemX.Value = 28;
        montage.ItemY.Value = -26;
        var item = montage.Item!.Id;
        await montage.PutFilesAsync([Music("Музыка.wav", (int)(length * 0.8))], MontageViewModel.NewRow, 1);
        foreach (var (share, note) in new[] { (0.1, "Вырезать до поворота"), (0.45, "Склеить с костром"), (0.8, "Финал") })
        {
            montage.Seek(length * share);
            montage.ToggleMarkCommand.Execute(null);
            montage.NoteText = note;
        }

        montage.SelectItem(item);
        montage.Seek(length * 0.15);
        await WaitAsync(() => montage.Bin.Where(b => b.HasVideo).All(b => b.Picture is not null));
        foreach (var (name, width, height) in new[] { ("", 1440.0, 860.0), ("-small", window.MinWidth, window.MinHeight) })
        {
            (window.Width, window.Height) = (width, height);
            Pick(montage.Tab, MontageTab.Cut);
            montage.SelectItem(item);
            await ShootAsync("item");
            montage.SelectItem(montage.Shown.Layers[0].Items[0].Id);
            await ShootAsync("text");
            montage.SelectMark(montage.Shown.Marks[1].At);
            await ShootAsync("mark");
            montage.Select(0);
            await ShootAsync("clip");
            Pick(montage.Tab, MontageTab.Effects);
            Pick(montage.Part, EffectsPart.Picture);
            await ShootAsync("effects");
            Pick(montage.Part, EffectsPart.Caption);
            await ShootAsync("caption");
            Pick(montage.Tab, MontageTab.Whole);
            await ShootAsync("whole");

            async Task ShootAsync(string part)
            {
                for (var i = 0; i < 25; i++)
                {
                    Settle();
                    await Task.Delay(80, TestContext.Current.CancellationToken);
                }

                Shoot(window, $"Layers-{part}{name}");
            }
        }

        await CloseWithoutSavingAsync(window);
    }

    private async Task<(MainWindow Window, MainViewModel Main, MontageViewModel Montage)> OpenAsync(params string[] files)
    {
        var (window, main) = await OpenAsync(clips.Tools);
        main.Section = Section.Montage;
        await main.DropAsync(files);
        Settle();
        return (window, main, main.Montage);
    }

    private static async Task CloseWithoutSavingAsync(Window window)
    {
        var main = (MainViewModel)window.DataContext!;
        window.Close();
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    /// <summary>Звук без картинки.</summary>
    private string Music(string name, int seconds)
    {
        var path = Path.Combine(Folder, name);
        using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg, ["-v", "error", "-f", "lavfi", "-i", $"sine=330:d={seconds}", "-y", path]))!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    private static T View<T>(Window window) where T : Visual => window.GetVisualDescendants().OfType<T>().Single();

    private static void Pick(Picker picker, object value) => picker.Selected = picker.Find(value);
}
