// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using UMC.App.Services;
using Xunit;

namespace UMC.Tests;

public partial class TranslationTests
{
    [Fact]
    public void English_is_complete()
    {
        var russian = Read(CultureInfo.InvariantCulture);
        var english = Read(CultureInfo.GetCultureInfo("en"));

        Assert.NotEmpty(russian);
        Assert.Equal(russian.Keys.Order(StringComparer.Ordinal), english.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(english, p => Cyrillic().IsMatch(p.Value));

        // Вместо {0} подставляется число или имя: потерянное место в переводе спрячет их.
        Assert.All(russian, p => Assert.Equal(Places(p.Value), Places(english[p.Key])));
    }

    [Theory]
    [InlineData(0, "0 КБ")]
    [InlineData(1, "1 КБ")]
    [InlineData(50_000, "49 КБ")]
    [InlineData(1_500_000, "1,4 МБ")]
    [InlineData(2_000_000_000, "1,86 ГБ")]
    public void Size_is_readable(double bytes, string expected) => Assert.Equal(expected, Texts.Size(bytes).Replace('\u00A0', ' '));

    private static Dictionary<string, string> Read(CultureInfo culture) =>
        new ResourceManager("UMC.App.Resources.Strings", typeof(Texts).Assembly)
            .GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    private static IEnumerable<string> Places(string text) =>
        Place().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

    [GeneratedRegex("[А-Яа-яЁё]")]
    private static partial Regex Cyrillic();

    [GeneratedRegex(@"\{\d")]
    private static partial Regex Place();
}
