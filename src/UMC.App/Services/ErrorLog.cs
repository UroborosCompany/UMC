// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core;

namespace UMC.App.Services;

/// <summary>Записывает непредвиденные ошибки, чтобы их можно было разобрать потом.</summary>
public sealed class ErrorLog(string folder)
{
    private const long LargestSize = 1024 * 1024;
    private readonly Lock _lock = new();

    public string FilePath { get; } = Path.Combine(folder, "errors.log");

    public void Write(Exception error)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(folder);
                if (new FileInfo(FilePath) is { Exists: true, Length: > LargestSize })
                {
                    File.Delete(FilePath);
                }

                File.AppendAllText(
                    FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {AppInfo.Name} {AppInfo.Version}, {Environment.OSVersion}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Журнал не важнее программы.
        }
    }
}
