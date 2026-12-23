// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using Xunit;

namespace UMC.Tests;

public class ProgressParserTests
{
    [Fact]
    public void Calculates_fraction_and_remaining_time()
    {
        var progress = Feed(TimeSpan.FromSeconds(100), "out_time_us=25000000", "total_size=1048576", "speed=2.5x", "progress=continue");

        Assert.Equal(new ConversionProgress(TimeSpan.FromSeconds(25), 0.25, 2.5, TimeSpan.FromSeconds(30), 1048576), progress);
    }

    [Fact]
    public void Survives_missing_values()
    {
        var progress = Feed(null, "мусор", "out_time_us=N/A", "total_size=N/A", "speed=N/A", "progress=continue");

        Assert.Equal(new ConversionProgress(TimeSpan.Zero, null, null, null, null), progress);
    }

    private static ConversionProgress? Feed(TimeSpan? duration, params string[] lines)
    {
        var parser = new ProgressParser(duration);
        // ToList обязателен: иначе Last разберёт только последнюю строку.
        return lines.Select(parser.Add).ToList()[^1];
    }
}
