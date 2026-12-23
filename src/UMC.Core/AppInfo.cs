// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Reflection;

namespace UMC.Core;

/// <summary>Название и версия программы.</summary>
public static class AppInfo
{
    public const string Name = "UrosMovieCore";
    public const string ShortName = "UMC";

    /// <summary>Версия из Directory.Build.props, без хеша коммита.</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
}
