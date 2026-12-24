// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Hardware;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Работа с настоящим окном: файлы, настройки, очередь, выход.</summary>
public sealed class MainWindowTests(SampleMedia samples) : WindowTests
{
    [AvaloniaFact]
    public async Task All_sections_open()
    {
        var (window, main) = await OpenAsync(null);
        Assert.NotNull(main.App.Dialog);
        main.App.Dialog.Finish("ok");

        foreach (var section in Enum.GetValues<Section>())
        {
            main.Section = section;
            Shoot(window, section.ToString());
        }

        foreach (var tab in Enum.GetValues<SettingsTab>())
        {
            main.Settings.Open(tab);
            Shoot(window, $"Settings-{tab}");
        }

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Queue_finishes_when_one_file_is_missing()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var lost = Path.Combine(Folder, "Пропал.mkv");
        File.Copy(samples.Series, lost);
        await main.Converter.AddAsync([lost, samples.OldAvi, samples.Series]);
        Assert.Equal(3, main.Converter.Files.Count);
        await WaitAsync(() => main.Converter.Files.All(f => f.Image is not null));
        Shoot(window, "Converter-files");

        // Выбранный файл открыт в плеере, но на паузе плеер скоро его отпускает.
        await WaitAsync(() => !main.Converter.Player.HoldsFile);
        Assert.NotNull(main.Converter.Player.Frame);
        // Windows закрывает файл не сразу после ffmpeg.
        await WaitAsync(() => TryDelete(lost));
        await main.Converter.StartCommand.ExecuteAsync(null);
        Assert.Equal(Section.Queue, main.Section);
        await WaitAsync(() => !main.Queue.HasUnfinished);

        Assert.Equal([true, false, false], main.Queue.Jobs.Select(j => j.IsFailed));
        Assert.True(main.Queue.IsLogTab);
        Assert.True(main.Queue.Jobs[0].HasLog);
        Assert.True(main.Queue.IsPaused);
        Shoot(window, "Queue-finished");

        // Файл вернулся: повтор доделывает задачу.
        File.Copy(samples.Series, lost);
        main.Queue.RetryAllCommand.Execute(null);
        await WaitAsync(() => !main.Queue.HasUnfinished);
        Assert.All(main.Queue.Jobs, j => Assert.True(j.IsDone));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(Folder, "Готовое")).Length);

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Bitrate_and_format_change_the_plan()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        await main.Converter.AddAsync([samples.Series, samples.OldAvi]);
        var converter = main.Converter;
        var file = converter.Files[0];

        converter.Bitrate.Selected = converter.Bitrate.Find(1000);
        Assert.IsType<EncodeVideo>(file.Plan.Tracks[0].Plan);
        Assert.False(converter.CanSetQuality);

        // Свой битрейт только для второго файла.
        converter.Selected = converter.Files[1];
        converter.Scope.Selected = converter.Scope.Choices[1];
        converter.Bitrate.Selected = converter.Bitrate.Choices[^1];
        await WaitAsync(() => main.App.Dialog is not null);
        var dialog = main.App.Dialog!;
        dialog.Input = "50";
        dialog.Buttons[^1].Press.Execute(null);
        Assert.NotNull(dialog.Error);
        dialog.Input = "700";
        dialog.Buttons[^1].Press.Execute(null);
        await WaitAsync(() => main.App.Dialog is null);
        Assert.Equal(new RateControl.Bitrate(700), Assert.IsType<EncodeVideo>(converter.Files[1].Plan.Tracks[0].Plan).Rate);
        Assert.Equal(new RateControl.Bitrate(1000), Assert.IsType<EncodeVideo>(file.Plan.Tracks[0].Plan).Rate);

        // Без звука и с субтитрами в кадре.
        converter.Selected = file;
        foreach (var track in file.Tracks.Where(t => t.IsAudio))
        {
            track.IsIncluded = false;
        }

        Assert.DoesNotContain(file.Plan.Tracks, t => t.Source.Kind == TrackKind.Audio && t.Plan is not null);

        converter.RemoveCommand.Execute(null);
        Assert.Single(converter.Files);
        main.App.Toasts[^1].Run.Execute(null);
        Assert.Equal(file, converter.Files[0]);

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Exit_asks_and_leaves_nothing_behind()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        await main.Converter.AddAsync([samples.Series]);
        main.Converter.Mode.Selected = main.Converter.Mode.Find(ConversionMode.Best);
        main.Converter.VideoCodec.Selected = main.Converter.VideoCodec.Find(VideoCodec.Vp9);
        main.Converter.Format.Selected = main.Converter.Format.Find(Container.WebM);
        await main.Converter.StartCommand.ExecuteAsync(null);
        await WaitAsync(() => main.Queue.Jobs[0].Percent > 0);

        window.Close();
        Assert.True(window.IsVisible);
        main.App.Dialog!.Finish(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(main.Queue.Jobs[0].IsRunning);

        window.Close();
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("ok");
        await WaitAsync(() => !window.IsVisible);
        Assert.Empty(Directory.GetFiles(Path.Combine(Folder, "Готовое")));
    }

    [AvaloniaFact]
    public async Task Lack_of_space_is_noticed_before_the_work()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        await main.Converter.AddAsync([samples.Series, samples.OldAvi]);

        // Флешка в FAT32: общего места много, но один файл слишком велик.
        main.App.FindSpace = _ => new DriveSpace("E:", 100_000_000_000, 10_000);
        var adding = main.Converter.AddToQueueCommand.ExecuteAsync(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.Contains("FAT32", main.App.Dialog!.Message, StringComparison.Ordinal);
        main.App.Dialog.Finish("cancel");
        await adding;
        Assert.Empty(main.Queue.Jobs);

        main.App.FindSpace = _ => new DriveSpace("D:", 100_000);
        adding = main.Converter.AddToQueueCommand.ExecuteAsync(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Settle();
        Shoot(window, "Space");
        Assert.StartsWith("На диске D: свободно ", main.App.Dialog!.Message, StringComparison.Ordinal);
        main.App.Dialog.Finish("go");
        await adding;
        Assert.Equal(2, main.Queue.Jobs.Count);
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Unexpected_error_is_written_down()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        main.App.Report(new InvalidOperationException("проверка"));
        main.App.Report(new InvalidOperationException("ещё одна"));
        Assert.Single(main.App.Toasts);
        var log = File.ReadAllText(main.App.Errors.FilePath);
        Assert.Contains("проверка", log, StringComparison.Ordinal);
        Assert.Contains("ещё одна", log, StringComparison.Ordinal);
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Waiting_tasks_are_reordered_with_the_mouse()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        await main.Converter.AddAsync([samples.Series, samples.OldAvi, samples.Hdr]);
        await main.Converter.AddToQueueCommand.ExecuteAsync(null);
        main.Section = Section.Queue;
        window.UpdateLayout();

        var names = main.Queue.Jobs.Select(j => j.Name).ToList();
        var rows = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "Table")
            .GetVisualDescendants().OfType<ListBoxItem>().ToList();
        var from = Center(rows[0].GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("grip")), window);
        var to = Center(rows[2], window);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X, to.Y));
        window.MouseUp(new Point(from.X, to.Y), MouseButton.Left);

        Assert.Equal([names[1], names[2], names[0]], main.Queue.Jobs.Select(j => j.Name));
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Subtitles_change_format_and_save()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var subtitles = main.Subtitles;
        var source = SaveSubtitles("Туман. Трейлер.srt", "windows-1251");
        await main.DropAsync([source]);
        Assert.Equal(Section.Subtitles, main.Section);
        Assert.Equal(12, subtitles.Rows.Count);
        Assert.Equal("Туман. Трейлер.srt – UrosMovieCore", main.Title);
        Assert.Contains("Windows-1251", subtitles.Status);
        Assert.Equal([4, 10], subtitles.Rows.Where(r => r.HasProblem).Select(r => r.Number));
        subtitles.Selected = subtitles.Rows[6];
        Assert.Equal("7/12", subtitles.Counter);
        Shoot(window, "Subtitles-file");

        subtitles.Format.Selected = subtitles.Format.Find(SubtitleKind.Ass);
        Assert.Equal("*Туман. Трейлер.ass – UrosMovieCore", main.Title);
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Assert.True(subtitles.ShowsText);
        Assert.Contains("Dialogue: 0,0:00:01.12", subtitles.Text);
        Shoot(window, "Subtitles-text");
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);

        // Возврат к прежнему формату и отмена.
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(subtitles.IsChanged);
        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.True(subtitles.IsChanged);

        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        await WaitAsync(() => !subtitles.IsChanged);
        var saved = SubtitleFiles.Read(Path.ChangeExtension(source, ".ass"));
        Assert.Equal("UTF-8", saved.Encoding!.Name);
        Assert.Equal("Туман сегодня не рассеется.", saved.Content.Lines[0].Text);

        // Тот же файл в исходном формате остался в прежней кодировке.
        Assert.Equal("Windows-1251", SubtitleFiles.Read(source).Encoding!.Name);

        // MicroDVD спрашивает частоту кадров, а чужой файл .sub не заменяется без спроса.
        File.WriteAllText(Path.ChangeExtension(source, ".sub"), "чужой");
        subtitles.Format.Selected = subtitles.Format.Find(SubtitleKind.MicroDvd);
        await WaitAsync(() => main.App.Dialog is not null);
        Shoot(window, "Subtitles-rate");
        main.App.Dialog!.Options!.Selected = main.App.Dialog.Options.Find(25.0);
        main.App.Dialog.Finish("ok");
        await WaitAsync(() => subtitles.IsChanged);
        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.True(subtitles.IsChanged);
        Assert.Equal("чужой", File.ReadAllText(Path.ChangeExtension(source, ".sub")));

        // Программа не закроется молча с несохранёнными изменениями.
        window.Close();
        await WaitAsync(() => main.App.Dialog is not null);
        Shoot(window, "Subtitles-exit");
        main.App.Dialog!.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Subtitles_offer_every_format_and_encoding()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var subtitles = main.Subtitles;
        await main.DropAsync([SaveSubtitles("Туман.srt", "koi8-r")]);

        subtitles.Format.Selected = subtitles.Format.Choices[^1];
        await WaitAsync(() => main.App.Dialog is not null);
        var list = Assert.IsType<FormatListViewModel>(main.App.Dialog!.Body);
        list.Search = "you sbv";
        Assert.Equal("YouTube sbv", Assert.Single(list.Kinds).Name);
        list.Search = "scenarist";
        Shoot(window, "Subtitles-formats");
        list.Search = "scenarist closed";
        main.App.Dialog.Finish("ok");
        await WaitAsync(() => subtitles.IsChanged);
        Assert.Equal("Scenarist Closed Captions", subtitles.Format.Selected!.Text);
        Assert.Equal(8, subtitles.Format.Choices.Count);

        // В этом формате нет русских букв: сохранить молча нельзя.
        subtitles.SaveCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("cancel");
        subtitles.UndoCommand.Execute(null);
        Assert.Equal(7, subtitles.Format.Choices.Count);

        subtitles.ReopenCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        var options = main.App.Dialog!.Options!;
        Assert.StartsWith("KOI8-R", options.Selected!.Text);
        Assert.Contains("Туман", main.App.Dialog.Message);
        options.Selected = options.Choices[1];
        Assert.DoesNotContain("Туман", main.App.Dialog.Message);
        Shoot(window, "Subtitles-encoding");
        main.App.Dialog.Finish("cancel");

        // Ошибка открытия не портит открытый файл.
        var letter = Path.Combine(Folder, "Письмо.txt");
        File.WriteAllText(letter, "Просто текст.");
        var opening = main.DropAsync([letter]);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("ok");
        await opening;
        Assert.Equal(12, subtitles.Rows.Count);

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Subtitles_never_lose_changes_silently()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var subtitles = main.Subtitles;
        var source = SaveSubtitles("Туман.srt", "windows-1251");
        var bytes = File.ReadAllBytes(source);
        await main.DropAsync([source]);
        subtitles.Format.Selected = subtitles.Format.Find(SubtitleKind.WebVtt);
        Assert.True(subtitles.IsChanged);

        // Пустой новый файл не считается изменённым, поэтому спросить надо до его создания.
        subtitles.NewCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("cancel");
        await WaitAsync(() => !subtitles.NewCommand.IsRunning);
        Assert.Equal(12, subtitles.Rows.Count);

        // Другая кодировка: предупреждение без кнопки «Сохранить», исходный файл цел.
        subtitles.ReopenCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.Equal(2, main.App.Dialog!.Buttons.Count);
        main.App.Dialog.Finish("ok");
        await WaitAsync(() => main.App.Dialog?.Options is not null);
        main.App.Dialog!.Options!.Selected = main.App.Dialog.Options.Choices[2];
        main.App.Dialog.Finish("ok");
        await WaitAsync(() => !subtitles.ReopenCommand.IsRunning);
        Assert.False(subtitles.IsChanged);
        Assert.Contains("DOS 866", subtitles.Status);
        Assert.DoesNotContain("Туман", subtitles.Rows[0].Line.Text);
        Assert.Equal(bytes, File.ReadAllBytes(source));

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Subtitles_convert_in_a_batch()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var first = SaveSubtitles("Серия 1.srt", "windows-1251");
        var second = SaveSubtitles("Серия 2.srt", "cp866");
        var bad = Path.Combine(Folder, "Письмо.txt");
        File.WriteAllText(bad, "Просто текст.");
        File.WriteAllText(Path.Combine(Folder, "Готовое", "Серия 1.vtt"), "старый");

        var converting = main.DropAsync([first, second, bad]);
        await WaitAsync(() => main.App.Dialog is not null);
        var batch = Assert.IsType<BatchViewModel>(main.App.Dialog!.Body);
        await WaitAsync(() => batch.Files.All(f => f.File is not null || f.IsBad));
        Assert.Equal([false, false, true], batch.Files.Select(f => f.IsBad));
        batch.Kind.Selected = batch.Kind.Find(SubtitleKind.MicroDvd);
        Assert.True(batch.NeedsRate);
        Shoot(window, "Subtitles-batch");
        batch.Kind.Selected = batch.Kind.Find(SubtitleKind.WebVtt);
        Assert.False(batch.CanSetEncoding);
        main.App.Dialog.Buttons[^1].Press.Execute(null);

        // О файле, который не вышел, рассказывает отдельное окно.
        await WaitAsync(() => main.App.Dialog?.Document is not null);
        Assert.Contains("Письмо.txt", main.App.Dialog!.Document);
        main.App.Dialog.Finish("ok");
        await converting;

        var folder = Path.Combine(Folder, "Готовое");
        Assert.Equal("старый", File.ReadAllText(Path.Combine(folder, "Серия 1.vtt")));
        foreach (var name in new[] { "Серия 1 (2).vtt", "Серия 2.vtt" })
        {
            var result = SubtitleFiles.Read(Path.Combine(folder, name));
            Assert.Equal(SubtitleKind.WebVtt, result.Content.Kind);
            Assert.Equal("Туман сегодня не рассеется.", result.Content.Lines[0].Text);
        }

        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Subtitles_are_extracted_from_video()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var subtitles = main.Subtitles;
        var video = Path.Combine(Folder, "Кино.mkv");
        File.Copy(samples.Subtitled, video);
        await main.DropAsync([SaveSubtitles("Кино.rus.srt", "utf-8")]);
        Assert.Equal(video, subtitles.VideoPath);

        subtitles.ExtractCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        var options = main.App.Dialog!.Options!;
        Assert.Equal(["Русский", "Английский", "Дорожка 3"], options.Choices.Select(c => c.Text));
        Assert.Equal([true, true, false], options.Choices.Select(c => c.IsEnabled));
        Shoot(window, "Subtitles-extract");
        options.Selected = options.Choices[1];
        main.App.Dialog.Finish("ok");
        await WaitAsync(() => !subtitles.ExtractCommand.IsRunning);
        Assert.Equal("Hello", Assert.Single(subtitles.Rows).Line.Text);
        Assert.Equal("Кино.eng.srt – UrosMovieCore", main.Title);
        Assert.False(subtitles.IsChanged);

        // Карандаш у дорожки в конвертере.
        main.Section = Section.Converter;
        await main.DropAsync([video]);
        var tracks = main.Converter.Selected!.Tracks.Where(t => t.IsSubtitle).ToList();
        main.Converter.OpenEditorCommand.Execute(tracks[0]);
        await WaitAsync(() => main.Title.StartsWith("Кино.rus.srt", StringComparison.Ordinal));
        Assert.Equal(Section.Subtitles, main.Section);
        Assert.Equal("ПРИВЕТ, МИР", Assert.Single(subtitles.Rows).Line.Text);

        // Из картинок текст не извлечь: объясняем и не трогаем открытое.
        main.Converter.OpenEditorCommand.Execute(tracks[2]);
        await WaitAsync(() => main.App.Dialog is not null);
        Shoot(window, "Subtitles-pictures");
        main.App.Dialog!.Finish("ok");
        Dispatcher.UIThread.RunJobs();
        Assert.Single(subtitles.Rows);
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Subtitles_are_added_to_video()
    {
        var tools = samples.RequireTools();
        var (window, main) = await OpenAsync(tools);
        var subtitles = main.Subtitles;
        Assert.False(subtitles.EmbedCommand.CanExecute(null));
        File.Copy(samples.Subtitled, Path.Combine(Folder, "Кино.mkv"));
        await main.DropAsync([SaveSubtitles("Кино.srt", "windows-1251")]);

        async Task<EmbedViewModel> OpenDialogAsync()
        {
            subtitles.EmbedCommand.Execute(null);
            await WaitAsync(() => main.App.Dialog?.Body is EmbedViewModel);
            return (EmbedViewModel)main.App.Dialog!.Body!;
        }

        var body = await OpenDialogAsync();
        Assert.Equal("rus", body.Language.Value);
        Shoot(window, "Subtitles-embed");
        main.App.Dialog!.Finish("ok");
        await WaitAsync(() => !subtitles.EmbedCommand.IsRunning);

        // Задача уже в очереди: удаление и правка файла на неё не влияют.
        File.Delete(Path.Combine(Folder, "Кино.srt"));

        body = await OpenDialogAsync();
        body.Way.Selected = body.Way.Find(true);
        Assert.True(body.CanSetSize);
        Shoot(window, "Subtitles-burn");
        main.App.Dialog!.Finish("ok");
        await WaitAsync(() => !subtitles.EmbedCommand.IsRunning);

        main.Section = Section.Queue;
        main.Queue.ShowAll(main.App.Queue.Items[0]);
        main.App.Queue.Start();
        await WaitAsync(() => main.App.Queue.Items.All(i => i.State is QueueItemState.Done or QueueItemState.Failed));
        Assert.All(main.App.Queue.Items, i => Assert.Null(i.Error));
        main.Queue.Tab.Selected = main.Queue.Tab.Find(QueueTab.Tracks);
        Shoot(window, "Queue-subtitles");

        var folder = Path.Combine(Folder, "Готовое");
        Assert.Equal(["Кино.mkv", "Кино.mp4"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        var added = (await new MediaReader(tools).ReadAsync(Path.Combine(folder, "Кино.mkv"), TestContext.Current.CancellationToken)).Tracks;
        Assert.Equal(5, added.Count);
        Assert.Equal(("subrip", "rus", true), (added[^1].Codec, added[^1].Language, added[^1].IsDefault));
        await CloseAsync(window);
    }

    private static Point Center(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static bool TryDelete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
