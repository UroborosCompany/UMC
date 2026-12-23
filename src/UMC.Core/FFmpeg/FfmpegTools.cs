// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.FFmpeg;

/// <summary>Пути к ffmpeg и ffprobe.</summary>
public sealed record FfmpegTools(string Ffmpeg, string Ffprobe)
{
    /// <summary>Переменная окружения: папка с другой сборкой FFmpeg, для разработки и тестов.</summary>
    public const string DirectoryVariable = "UMC_FFMPEG_DIR";

    /// <summary>Ищет FFmpeg: папка из переменной окружения, папка ffmpeg рядом с программой, затем PATH.</summary>
    /// <returns>null, если пары ffmpeg и ffprobe нигде нет.</returns>
    public static FfmpegTools? Find()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        string?[] directories =
        [
            Environment.GetEnvironmentVariable(DirectoryVariable),
            Path.Combine(AppContext.BaseDirectory, "ffmpeg"),
            .. path.Split(Path.PathSeparator),
        ];
        return directories.OfType<string>().Select(In).FirstOrDefault(tools => tools is not null);
    }

    /// <summary>FFmpeg из указанной папки или null, если там нет обеих программ.</summary>
    public static FfmpegTools? In(string directory)
    {
        if (directory.Length == 0)
        {
            return null;
        }

        var extension = OperatingSystem.IsWindows() ? ".exe" : "";
        var tools = new FfmpegTools(
            Path.GetFullPath(Path.Combine(directory, "ffmpeg" + extension)),
            Path.GetFullPath(Path.Combine(directory, "ffprobe" + extension)));
        return File.Exists(tools.Ffmpeg) && File.Exists(tools.Ffprobe) ? tools : null;
    }

    /// <summary>Явно помечает путь как файл, чтобы имя вида «concat:1.mp4» не приняли за протокол.</summary>
    internal static string FileUrl(string path) => "file:" + path;
}
