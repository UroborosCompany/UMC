// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using UMC.App.Controls;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Conversion;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

/// <summary>Плеер конвертера и дорожки из других файлов.</summary>
public sealed class ConverterTracksTests(SampleMedia samples) : WindowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task Converter_plays_the_chosen_file()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var converter = main.Converter;
        var player = converter.Player;
        Assert.False(player.PlayCommand.CanExecute(null));
        await converter.AddAsync([samples.Series, samples.OldAvi, samples.Surround]);
        Assert.Equal(8, player.Length, 0.1);
        await WaitAsync(() => player.Frame is not null && converter.Poster is not null);
        Assert.True(converter.ShowsPoster);
        Settle();
        Shoot(window, "Converter-player");

        // Щелчок по картинке запускает видео, пробел останавливает.
        var screen = window.GetVisualDescendants().OfType<ConverterView>().Single().GetVisualDescendants().OfType<VideoScreen>().Single();
        var center = screen.TranslatePoint(screen.Bounds.Center, window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Assert.True(player.IsPlaying);
        Assert.False(converter.ShowsPoster);
        await WaitAsync(() => player.Position > 0.5);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(player.IsPlaying);

        // Слышно ту дорожку, которая будет включена в новом файле.
        var file = converter.Files[0];
        Assert.Equal(1, player.Audio!.Index);
        converter.ChooseDefaultCommand.Execute(file.Tracks[2]);
        Assert.Equal(2, player.Audio!.Index);

        player.ToggleFullScreenCommand.Execute(null);
        Settle();
        Assert.True(main.IsFullScreen);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(main.IsFullScreen);

        // У каждого файла своё место просмотра.
        player.Seek(5);
        converter.Selected = converter.Files[1];
        Assert.Equal((0, 4), (player.Position, Math.Round(player.Length)));
        converter.Selected = converter.Files[2];
        Assert.False(converter.HasPicture);
        Settle();
        Shoot(window, "Converter-sound");
        converter.Selected = file;
        Assert.Equal(5, player.Position, 0.01);

        // Другой раздел останавливает видео.
        player.PlayCommand.Execute(null);
        main.Section = Section.Queue;
        Assert.False(player.IsPlaying);
        await CloseAsync(window);
    }

    [AvaloniaFact]
    public async Task Tracks_come_from_other_files()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var converter = main.Converter;
        await converter.AddAsync([samples.Series]);
        var file = converter.Files[0];
        converter.Format.Selected = converter.Format.Find(Container.Mkv);

        // Новый звук вместо первой дорожки: она остаётся в списке, но в файл не войдёт.
        var old = file.Tracks[1];
        await converter.InsertTrackAsync(samples.OldAvi, TrackKind.Audio, old);
        var sound = file.Tracks[2];
        Assert.False(old.IsIncluded);
        Assert.True(sound is { IsForeign: true, IsDefault: true, IsIncluded: true });
        Assert.Equal(("rus", "Лекция 12.avi"), (sound.Source.Language, sound.Source.ForeignName));
        Assert.Same(sound.Source.External, converter.Player.Audio!.External);

        // Отмена возвращает всё как было.
        main.App.Toasts[^1].Run.Execute(null);
        Assert.Equal(4, file.Tracks.Count);
        Assert.True(old is { IsIncluded: true, IsDefault: true });
        await converter.InsertTrackAsync(samples.OldAvi, TrackKind.Audio, old);
        sound = file.Tracks[2];

        // Субтитры из файла.
        await converter.InsertTrackAsync(SaveSubtitles("Новые.srt"), TrackKind.Subtitle);
        var text = file.Tracks[^1];
        Assert.Equal(("rus", true), (text.Source.Language, text.IsForeign));

        // И картинки из видео с тремя дорожками: программа спрашивает какую.
        var picking = converter.InsertTrackAsync(samples.Subtitled, TrackKind.Subtitle);
        await WaitAsync(() => main.App.Dialog?.Options is not null);
        Assert.Equal(3, main.App.Dialog!.Options!.Choices.Count);
        Shoot(window, "Converter-pick-track");
        main.App.Dialog.Options.Selected = main.App.Dialog.Options.Choices[2];
        main.App.Dialog.Finish("ok");
        await picking;
        Assert.Equal("hdmv_pgs_subtitle", file.Tracks[^1].Source.Codec);

        // Название и сдвиг.
        await EditAsync(sound, "Лекция", "1,5");
        await EditAsync(text, "Мои", "-2");
        await EditAsync(file.Tracks[3], "Оригинал", "0");
        Settle();
        Shoot(window, "Converter-tracks");
        var menu = window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is MenuFlyout && b.DataContext == sound);
        menu.Flyout!.ShowAt(menu);
        Settle();
        Shoot(window, "Converter-track-menu");
        menu.Flyout.Hide();
        (window.Width, window.Height) = (940, 540);
        Settle();
        Shoot(window, "Converter-small");

        await converter.StartCommand.ExecuteAsync(null);
        await WaitAsync(() => !main.Queue.HasUnfinished);
        Shoot(window, "Queue-foreign-tracks");
        Assert.True(Assert.Single(main.Queue.Jobs).IsDone);
        var path = Assert.Single(Directory.GetFiles(Path.Combine(Folder, "Готовое")));
        var info = await new MediaReader(samples.RequireTools()).ReadAsync(path, Token);
        Assert.Equal(["h264", "mp3", "aac", "ass", "subrip", "hdmv_pgs_subtitle"], info.Tracks.Select(t => t.Codec));
        Assert.Equal((true, "Лекция", "rus"), (info.Tracks[1].IsDefault, info.Tracks[1].Title, info.Tracks[1].Language));
        Assert.Equal(("Оригинал", "Мои"), (info.Tracks[2].Title, info.Tracks[4].Title));

        var lines = (await new Core.Subtitles.SubtitleExtractor(samples.RequireTools())
            .ExtractAsync(info, info.Tracks[4], null, Token)).Lines;
        Assert.Equal(1960, lines[1].Start.TotalMilliseconds, 5.0);
        await CloseAsync(window);

        async Task EditAsync(TrackViewModel track, string title, string delay)
        {
            var editing = converter.EditTrackCommand.ExecuteAsync(track);
            var dialog = main.App.Dialog!;
            var body = Assert.IsType<TrackEditViewModel>(dialog.Body);
            body.DelayText = "завтра";
            Assert.NotNull(body.Check());
            (body.Title, body.DelayText) = (title, delay);
            Settle();
            Shoot(window, "Converter-edit-track");
            dialog.Finish("ok");
            await editing;
        }
    }

    [AvaloniaFact]
    public async Task File_without_the_track_is_explained()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        await main.Converter.AddAsync([samples.Series]);
        var adding = main.Converter.InsertTrackAsync(samples.Hdr, TrackKind.Audio);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.Equal("В этом файле нет звука.", main.App.Dialog!.Message);
        main.App.Dialog.Finish("ok");
        await adding;
        Assert.Equal(4, main.Converter.Files[0].Tracks.Count);
        await CloseAsync(window);
    }
}
