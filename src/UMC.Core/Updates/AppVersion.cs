// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics.CodeAnalysis;

namespace UMC.Core.Updates;

/// <summary>Версия программы: «0.1.3» или «0.1.3-beta». Та же версия с добавкой считается более ранней.</summary>
public sealed record AppVersion(Version Number, string? Suffix) : IComparable<AppVersion>
{
    /// <summary>До версии 1.0 все выпуски предварительные.</summary>
    public bool IsPreview => Number.Major == 0 || Suffix is not null;

    /// <param name="text">Можно и так, как в метке выпуска: «v0.1.3».</param>
    public static bool TryParse(string? text, [NotNullWhen(true)] out AppVersion? version)
    {
        version = null;
        var parts = (text ?? "").TrimStart('v').Split('+')[0].Split('-', 2);
        if (!Version.TryParse(parts[0], out var number) || number.Build < 0 || number.Revision >= 0)
        {
            return false;
        }

        version = new AppVersion(number, parts.Length > 1 ? parts[1] : null);
        return true;
    }

    public int CompareTo(AppVersion? other) =>
        other is null ? 1
        : Number.CompareTo(other.Number) is var order and not 0 ? order
        : Suffix is null || other.Suffix is null ? (Suffix is null).CompareTo(other.Suffix is null)
        : string.CompareOrdinal(Suffix, other.Suffix);

    public override string ToString() => Suffix is null ? Number.ToString() : $"{Number}-{Suffix}";
}
