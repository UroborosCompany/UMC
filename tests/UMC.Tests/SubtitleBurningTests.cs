// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using SkiaSharp;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

public class SubtitleBurningTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1, null, false)]
    [InlineData(1, 240, false)]
    [InlineData(3, null, true)]
    [InlineData(3, 240, true)]
    public async Task Draws_subtitles_on_frames(int track, int? height, bool atTop)
    {
        var tools = samples.RequireTools();
        var source = await new MediaReader(tools).ReadAsync(samples.Subtitled, Token);
        var output = Path.Combine(samples.NewFolder(), "a.mp4");
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(
            source,
            new() { Mode = ConversionMode.Fast, MaxHeight = height },
            new Dictionary<int, TrackChoice> { [track] = new(Action: TrackAction.Burn) });
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);

        var info = await new MediaReader(tools).ReadAsync(output, Token);
        var picture = await new FrameGrabber(tools).GrabAsync(info, TimeSpan.FromSeconds(1), 640, Token);
        using var frame = SKBitmap.Decode(picture);
        Assert.Equal(height ?? 360, frame.Height);
        Assert.Equal((atTop, !atTop), (IsBright(frame, 0, 0.3), IsBright(frame, 0.7, 1)));
    }

    [Fact]
    public async Task Saves_subtitles_next_to_the_result()
    {
        var tools = samples.RequireTools();
        var source = await new MediaReader(tools).ReadAsync(samples.Subtitled, Token);
        var folder = samples.NewFolder();
        var output = Path.Combine(folder, "Кино.avi");
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, new() { Container = Container.Avi });
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);

        Assert.Equal(["Кино.avi", "Кино.eng.srt", "Кино.rus.srt"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        Assert.Contains("ПРИВЕТ, МИР", await File.ReadAllTextAsync(Path.Combine(folder, "Кино.rus.srt"), Token));

        // Чужие субтитры с тем же именем не затираем.
        File.Delete(output);
        var error = await Assert.ThrowsAsync<ConversionException>(
            () => new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token));
        Assert.Equal(ConversionError.OutputExists, error.Error);
    }

    [Fact]
    public async Task Grabs_a_frame_or_nothing()
    {
        var grabber = new FrameGrabber(samples.RequireTools());
        var reader = new MediaReader(samples.RequireTools());
        var phone = await reader.ReadAsync(samples.Phone, Token);
        using var frame = SKBitmap.Decode(await grabber.GrabAsync(phone, TimeSpan.Zero, 320, Token));
        Assert.Equal((320, 568), (frame.Width, frame.Height));
        Assert.Null(await grabber.GrabAsync(phone, TimeSpan.FromHours(1), 320, Token));
        Assert.NotNull(await grabber.GrabAsync(await reader.ReadAsync(samples.Hdr10, Token), TimeSpan.Zero, 320, Token));
    }

    private static bool IsBright(SKBitmap frame, double from, double to)
    {
        for (var y = (int)(frame.Height * from); y < (int)(frame.Height * to); y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (frame.GetPixel(x, y).Green > 200)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
