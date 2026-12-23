// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Headless;
using UMC.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace UMC.Tests;

/// <summary>Запускает интерфейс без экрана, чтобы тесты работали и на сервере сборки.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
