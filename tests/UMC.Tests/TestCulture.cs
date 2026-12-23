// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.CompilerServices;
using UMC.App;

namespace UMC.Tests;

internal static class TestCulture
{
    /// <summary>Тесты идут на русском, какой бы ни была система: сервер сборки — английский.</summary>
    [ModuleInitializer]
    internal static void Set() => App.App.UseLanguage(new CultureInfo("ru-RU"));
}
