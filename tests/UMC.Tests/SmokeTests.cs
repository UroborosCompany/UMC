// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Nikse.SubtitleEdit.Core.Common;
using Nikse.SubtitleEdit.Core.SubtitleFormats;
using UMC.App.Resources;
using Xunit;

namespace UMC.Tests;

/// <summary>Языки на месте, библиотека субтитров работает.</summary>
public class SmokeTests
{
    [Theory]
    [InlineData("ru-RU", "Субтитры")]
    [InlineData("en-US", "Subtitles")]
    public void Interface_is_translated(string culture, string expected) =>
        Assert.Equal(expected, Strings.ResourceManager.GetString("SubtitlesTitle", new CultureInfo(culture)));

    [Fact]
    public void Libse_converts_srt_to_webvtt()
    {
        var subtitle = new Subtitle();
        new SubRip().LoadSubtitle(
            subtitle,
            ["1", "00:00:01,500 --> 00:00:03,000", "Привет, мир!"],
            "test.srt");

        var vtt = new WebVTT().ToText(subtitle, "test");

        Assert.StartsWith("WEBVTT", vtt);
        Assert.Contains("00:00:01.500 --> 00:00:03.000", vtt);
        Assert.Contains("Привет, мир!", vtt);
    }
}
