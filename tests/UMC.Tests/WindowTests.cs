// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Hardware;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Общее для тестов с настоящим окном: своя папка, окно, файл субтитров, снимки.</summary>
public abstract class WindowTests : IDisposable
{
    private MainViewModel? _main;

    /// <summary>Модель окна, которое открыто сейчас или ещё открывается.</summary>
    protected MainViewModel? Current => _main;

    protected string Folder { get; } = Directory.CreateTempSubdirectory("UMC окно ").FullName;

    public void Dispose()
    {
        // Окно могли не закрыть, а открытый плеер держит видео, и Windows его не удалит.
        _main?.Converter.Player.Dispose();
        _main?.Montage.Dispose();
        _main?.Subtitles.Player.Dispose();
        SampleMedia.Delete(Folder);
    }

    /// <summary>Двенадцать строк из макета.</summary>
    protected string SaveSubtitles(string name, string encoding = "UTF-8")
    {
        const string Text = """
            1
            00:00:01,120 --> 00:00:03,240
            Туман сегодня не рассеется.

            2
            00:00:03,960 --> 00:00:05,880
            Значит, <i>пойдём</i> по реке.

            3
            00:00:07,520 --> 00:00:09,760
            Ты видел огонь
            на том берегу?

            4
            00:00:10,200 --> 00:00:10,850
            Видел.

            5
            00:00:12,720 --> 00:00:15,880
            Там кто-то ждёт нас
            уже третью ночь.

            6
            00:00:16,560 --> 00:00:18,400
            Тогда не будем медлить.

            7
            00:00:20,280 --> 00:00:23,720
            Фонарь погаси, как только
            услышишь воду.

            8
            00:00:25,200 --> 00:00:27,080
            А если он нас заметит?

            9
            00:00:30,440 --> 00:00:32,160
            Он уже заметил.

            10
            00:00:36,200 --> 00:00:38,240
            Держись левой стороны тропы
            и не оборачивайся.

            11
            00:00:39,720 --> 00:00:41,040
            Слышишь ?

            12
            00:00:43,160 --> 00:00:45,560
            Вода. Мы почти пришли.

            """;
        var path = Path.Combine(Folder, name);
        SubtitleFiles.Write(path, Text, TextEncoding.Named(encoding));
        return path;
    }

    /// <summary>Окно без видеокарт, чтобы на любом компьютере всё шло одинаково.</summary>
    protected async Task<(MainWindow Window, MainViewModel Main)> OpenAsync(FfmpegTools? tools)
    {
        var app = new AppServices(
            Path.Combine(Folder, "Настройки"),
            tools,
            () => Task.FromResult((EncoderSupport.CpuOnly, new HardwareInfo("Процессор", new Dictionary<VideoDevice, string>()))));
        app.Settings.OutputFolder = Directory.CreateDirectory(Path.Combine(Folder, "Готовое")).FullName;
        var main = new MainViewModel(app, _ => { });
        _main = main;
        var window = new MainWindow { DataContext = main };
        window.Show();
        var started = main.StartAsync();
        if (tools is not null)
        {
            await started;
        }

        return (window, main);
    }

    protected static async Task CloseAsync(Window window)
    {
        window.Close();
        await WaitAsync(() => !window.IsVisible);
    }

    protected static async Task WaitAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddMinutes(1);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "Не дождались.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Даёт окну разложить элементы и выполнить отложенное.</summary>
    protected static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Снимки для просмотра глазами: задайте UMC_SCREENSHOT=папка.</summary>
    protected static void Shoot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var picture = window.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("UMC_SCREENSHOT") is { Length: > 0 } folder)
        {
            picture.Save(Path.Combine(Directory.CreateDirectory(folder).FullName, name + ".png"), new PngBitmapEncoderOptions());
        }
    }
}
