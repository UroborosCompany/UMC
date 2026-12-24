// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using Avalonia.Headless.XUnit;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Hardware;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

public class ConversionQueueTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task Error_in_one_task_does_not_stop_others()
    {
        var (queue, plan) = await CreateAsync(ConversionMode.Fast);
        var folder = samples.NewFolder();
        var taken = Path.Combine(folder, "taken.mp4");
        await File.WriteAllTextAsync(taken, "чужой файл", Token);

        var bad = queue.Add(plan, taken);
        var good = queue.Add(plan, Path.Combine(folder, "good.mp4"));
        queue.Start();
        await WaitAsync(() => good.State == QueueItemState.Done);

        Assert.Equal((QueueItemState.Failed, ConversionError.OutputExists), (bad.State, bad.Error!.Error));
        Assert.Equal("чужой файл", await File.ReadAllTextAsync(taken, Token));

        File.Delete(taken);
        Assert.True(queue.IsPaused);
        queue.Retry(bad);
        queue.Start();
        await WaitAsync(() => bad.State == QueueItemState.Done);
        Assert.Null(bad.Error);
    }

    [AvaloniaFact]
    public async Task Pause_stops_progress_and_can_be_cancelled()
    {
        var folder = samples.NewFolder();
        var (queue, plan) = await CreateAsync(ConversionMode.Best, await LongAsync());
        var item = queue.Add(plan, Path.Combine(folder, "a.mp4"));
        queue.Start();
        await WaitAsync(() => item.Progress is not null);

        queue.PauseAll();
        var elapsed = item.Elapsed;
        // На занятом компьютере отчёты, отправленные до паузы, доходят с опозданием: ждём, пока они закончатся.
        TimeSpan position;
        var checks = 0;
        do
        {
            Assert.True(++checks <= 10, "На паузе работа продолжается.");
            position = item.Progress!.Position;
            await Task.Delay(1200, Token);
        }
        while (item.Progress!.Position != position);
        Assert.Equal((QueueItemState.Running, elapsed), (item.State, item.Elapsed));

        queue.Start();
        await WaitAsync(() => item.Progress!.Position > position);

        // Отмена работает и на паузе, временный файл убирается.
        queue.Hold(item, true);
        queue.StopAll();
        await WaitAsync(() => item.State == QueueItemState.Waiting);
        Assert.Empty(Directory.GetFiles(folder));
        Assert.False(item.IsHeld);
        Assert.Null(item.Progress);
    }

    [AvaloniaFact]
    public async Task Exit_waits_for_a_task_already_removed()
    {
        var (queue, plan) = await CreateAsync(ConversionMode.Best, await LongAsync());
        var folder = samples.NewFolder();
        var item = queue.Add(plan, Path.Combine(folder, "a.mp4"));
        queue.Start();
        await WaitAsync(() => item.Progress is not null);
        Assert.NotEmpty(Directory.GetFiles(folder));

        queue.Remove(item);
        await queue.ShutDownAsync();
        Assert.Empty(Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [AvaloniaFact]
    public async Task Respects_limits_and_order()
    {
        var (queue, plan) = await CreateAsync(ConversionMode.Fast);
        var folder = samples.NewFolder();
        var items = Enumerable.Range(0, 3).Select(n => queue.Add(plan, Path.Combine(folder, $"{n}.mp4"))).ToList();
        var finished = 0;
        var most = 0;
        List<QueueItem> started = [];
        queue.Finished += () => finished++;
        queue.ItemChanged += item =>
        {
            most = Math.Max(most, queue.Items.Count(i => i.State == QueueItemState.Running));
            if (item.State == QueueItemState.Running && !started.Contains(item))
            {
                started.Add(item);
            }
        };

        queue.Move(items[2], items[0]);
        queue.Start();
        await WaitAsync(() => finished > 0);

        Assert.Equal((1, 1), (most, finished));
        Assert.Equal([items[2], items[0], items[1]], started);
        Assert.All(items, i => Assert.Equal(QueueItemState.Done, i.State));
    }

    [AvaloniaFact]
    public async Task Cards_and_processor_work_together()
    {
        // Настоящих видеокарт может не быть: тогда работу заканчивает процессор, но места в очереди всё равно раздельные.
        var tools = samples.RequireTools();
        var source = await new MediaReader(tools).ReadAsync(samples.Series, Token);
        VideoDevice[] cards = [VideoDevice.Nvidia, VideoDevice.Amd];
        var planner = new ConversionPlanner(new EncoderSupport(cards.Select(c => (c, VideoCodec.H264))));
        var plan = planner.Plan(source, new() { VideoCodec = VideoCodec.H264 }, new Dictionary<int, TrackChoice> { [0] = new(Action: TrackAction.Encode) });
        var queue = new ConversionQueue(new MediaConverter(tools));
        var folder = samples.NewFolder();
        var items = Enumerable.Range(0, 3).Select(n => queue.Add(plan, Path.Combine(folder, $"{n}.mp4"))).ToList();
        queue.LimitFor = d => d == VideoDevice.Amd ? 0 : 1;
        queue.Start();
        Assert.Equal([QueueItemState.Running, QueueItemState.Waiting, QueueItemState.Waiting], items.Select(i => i.State));

        queue.LimitFor = _ => 1;
        queue.StartWaiting();
        Assert.Equal(VideoDevice.Amd, items[1].Plan.Device);
        await WaitAsync(() => items.All(i => i.State == QueueItemState.Done));
    }

    [Fact]
    public void Card_load_is_the_busiest_engine()
    {
        const string luid = "luid_0x00000000_0x0000D1B2_phys_0";
        var load = GpuLoad.Summarize(
            [
                ($"pid_1_{luid}_eng_0_engtype_3D", 10), ($"pid_1_{luid}_eng_5_engtype_VideoEncode", 40),
                ($"pid_2_{luid}_eng_5_engtype_VideoEncode", 35), ("pid_2_luid_0x00000000_0x00000001_phys_0_eng_5_engtype_3D", 99),
            ],
            new Dictionary<long, VideoDevice> { [0xD1B2] = VideoDevice.Amd });
        Assert.Equal(75, load[VideoDevice.Amd]);
    }

    [Fact]
    public async Task Reads_processor_name_and_load()
    {
        Assert.False(string.IsNullOrEmpty(HardwareInfo.Read().Processor));
        using var monitor = new LoadMonitor();
        monitor.Read();
        await Task.Delay(300, Token);
        Assert.InRange(monitor.Read()[VideoDevice.Cpu], 0, 100);
    }

    /// <summary>Видео, которое точно не закончится само: короткий образец может успеть раньше паузы или отмены.</summary>
    private async Task<string> LongAsync()
    {
        var path = Path.Combine(samples.NewFolder(), "Долго.mkv");
        await ExternalProcess.RunAsync(
            samples.RequireTools().Ffmpeg,
            ["-v", "error", "-stream_loop", "9", "-i", samples.Series, "-map", "0:v:0", "-c", "copy", path],
            _ => { },
            Token);
        return path;
    }

    private async Task<(ConversionQueue Queue, ConversionPlan Plan)> CreateAsync(ConversionMode mode, string? path = null)
    {
        var tools = samples.RequireTools();
        var source = await new MediaReader(tools).ReadAsync(path ?? samples.Series, Token);
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, new() { Mode = mode, VideoKbps = 500, VideoCodec = VideoCodec.H265 });
        return (new ConversionQueue(new MediaConverter(tools)), plan);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var time = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(time.Elapsed < TimeSpan.FromMinutes(2), "Не дождались.");
            await Task.Delay(30, Token);
        }
    }
}
