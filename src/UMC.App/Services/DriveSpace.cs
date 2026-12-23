// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.App.Services;

/// <param name="Free">Свободно байт.</param>
/// <param name="LargestFile">Файлы больше этого диск не принимает; null — ограничения нет.</param>
public sealed record DriveSpace(string Name, long Free, long? LargestFile = null)
{
    /// <summary>Диск, на котором лежит путь; null, если узнать нельзя, например у сетевой папки.</summary>
    public static DriveSpace? Of(string path)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
            return drive.IsReady
                ? new DriveSpace(
                    drive.Name.TrimEnd('\\'),
                    drive.AvailableFreeSpace,
                    // Так отформатированы многие флешки и карты памяти.
                    drive.DriveFormat.Equals("FAT32", StringComparison.OrdinalIgnoreCase) ? uint.MaxValue : null)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
