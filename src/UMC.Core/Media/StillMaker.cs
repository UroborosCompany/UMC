// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>
/// Картинка в короткий ролик. Так «Стоп-кадр» становится обычным куском: дальше монтаж
/// не знает, что внутри картинка, и режет его как любое видео.
/// </summary>
public sealed class StillMaker(FfmpegTools tools)
{
    /// <returns>false, если ролик не получился.</returns>
    public async Task<bool> MakeAsync(
        string picture,
        string video,
        double seconds,
        double? frameRate = null,
        CancellationToken cancellationToken = default)
    {
        var rate = (frameRate ?? 25).ToString("0.###", CultureInfo.InvariantCulture);
        var result = await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error",
                "-loop", "1", "-i", FfmpegTools.FileUrl(picture),
                "-t", seconds.ToString("0.###", CultureInfo.InvariantCulture),
                "-r", rate,
                // Стороны бывают нечётные, а H.264 любит чётные.
                "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p",
                "-an",
                FfmpegTools.FileUrl(video),
            ],
            _ => { },
            cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }
}
