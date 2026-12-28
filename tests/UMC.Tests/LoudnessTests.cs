// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

/// <summary>Громкость и пик звука: цифры из ffmpeg и случай без звука.</summary>
public sealed class LoudnessTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Loudness_is_read_from_the_sound_track()
    {
        var tools = samples.RequireTools();
        var reader = new LoudnessReader(tools);
        var media = await new MediaReader(tools).ReadAsync(samples.Series, Token);
        var loudness = await reader.ReadAsync(media, Token);

        Assert.True(loudness.IsKnown, string.Join("; ", media.Tracks.Select(t => $"{t.Kind}:{t.Index}:{t.Codec}")));
        Assert.NotNull(loudness.Lufs);
        Assert.NotNull(loudness.Peak);

        // Синус на четверть шкалы: громкость около −20 LUFS, пик ниже нуля.
        Assert.InRange(loudness.Lufs!.Value, -40, -5);
        Assert.InRange(loudness.Peak!.Value, -40, 0);
    }

    [Fact]
    public async Task File_without_sound_has_no_loudness()
    {
        var tools = samples.RequireTools();
        var reader = new LoudnessReader(tools);
        var media = await new MediaReader(tools).ReadAsync(samples.Hdr, Token);

        Assert.False((await reader.ReadAsync(media, Token)).IsKnown);
    }

    [Fact]
    public void Summary_of_ffmpeg_is_parsed_to_the_last_numbers()
    {
        const string Log = """
            [Parsed_ebur128_0 @ 000001] t: 0.1 M: -18.0 S: -18.0 I: -18.0 LUFS LRA: 0.0 LU
            [Parsed_ebur128_0 @ 000001] Summary:

              Integrated loudness:
                I:         -18.4 LUFS
                Threshold: -28.5 LUFS

              Loudness range:
                LRA:         4.2 LU
                Threshold: -38.5 LUFS
                LRA low:   -21.1 LUFS
                LRA high:  -16.9 LUFS

              True peak:
                Peak:       -1.2 dBFS
            """;

        var loudness = Loudness.Parse(Log);
        Assert.Equal(-18.4, loudness.Lufs!.Value, 3);
        Assert.Equal(-1.2, loudness.Peak!.Value, 3);

        // По ходу работы ffmpeg печатает такие строки на каждом шаге: важен итог, то есть последние.
        Assert.Equal(-20.1, Loudness.Parse("I: -3.5 LUFS\nPeak: -0.2 dBFS\nI: -20.1 LUFS\nPeak: -6.4 dBFS").Lufs!.Value, 3);
        Assert.Equal(-6.4, Loudness.Parse("I: -3.5 LUFS\nPeak: -0.2 dBFS\nI: -20.1 LUFS\nPeak: -6.4 dBFS").Peak!.Value, 3);
    }
}
