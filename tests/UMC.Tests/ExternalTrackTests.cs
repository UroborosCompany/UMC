// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Hardware;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

/// <summary>Звук из другого файла в готовом видео.</summary>
public sealed class ExternalTrackTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>В чужом файле секунда тишины, затем тон: по нему видно, куда звук попал.</summary>
    [Theory]
    [InlineData(Container.Mkv, 0, 1)]
    [InlineData(Container.Mkv, 1.5, 2.5)]
    [InlineData(Container.Mkv, -0.5, 0.5)]
    [InlineData(Container.Mp4, 0, 1)]
    [InlineData(Container.Mp4, 1.5, 2.5)]
    [InlineData(Container.Mp4, -0.5, 0.5)]
    [InlineData(Container.WebM, 1.5, 2.5)]
    public async Task Sound_starts_with_the_chosen_delay(Container container, double delay, double expected)
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        var sound = Path.Combine(folder, "тон.wav");
        await RunAsync(tools, "-f", "lavfi", "-i", "aevalsrc='if(gte(t,1),0.5*sin(2764*t),0)':d=5", sound);

        var reader = new MediaReader(tools);
        var source = await reader.ReadAsync(samples.Hdr, Token);
        var track = (await reader.ReadAsync(sound, Token)).Tracks[0];
        source = source.With(track with { External = new ExternalTrack(sound, 0), Delay = TimeSpan.FromSeconds(delay) }, 0);
        var output = Path.Combine(folder, "a" + ContainerRules.Extension(container));
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, new() { Container = container });
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);

        // Видео нужно в выводе, чтобы время считалось от его начала.
        var log = await RunAsync(tools, "-i", output, "-af", "aresample=async=1:first_pts=0,silencedetect=n=-30dB:d=0.1", "-f", "null", "-");
        var end = log.Split("silence_end: ")[1].Split(' ')[0];
        Assert.Equal(expected, double.Parse(end, System.Globalization.CultureInfo.InvariantCulture), 0.06);
    }

    private static async Task<string> RunAsync(FfmpegTools tools, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(tools.Ffmpeg, ["-hide_banner", "-nostdin", "-y", .. arguments])
        {
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        var log = await process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        Assert.True(process.ExitCode == 0, log);
        return log;
    }
}
