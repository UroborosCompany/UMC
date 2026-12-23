// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Достаёт из видео один кадр.</summary>
public sealed class FrameGrabber(FfmpegTools tools)
{
    /// <returns>Картинка JPEG или null, если кадра в этом месте нет.</returns>
    public async Task<byte[]?> GrabAsync(
        MediaInfo media,
        TimeSpan position,
        int maxWidth,
        CancellationToken cancellationToken = default)
    {
        // У звуковых файлов вместо кадра показываем обложку.
        var track = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video)
            ?? media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Cover);
        if (track is null)
        {
            return null;
        }

        var filter = $"scale='min({maxWidth.ToString(CultureInfo.InvariantCulture)},iw)':-2";
        if (track.IsHdr)
        {
            filter += "," + FfmpegCommand.HdrToSdr;
        }

        var seek = track.Kind == TrackKind.Video ? position : TimeSpan.Zero;
        var (result, picture) = await ExternalProcess.ReadBytesAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error",
                "-ss", seek.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
                "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-frames:v", "1", "-vf", filter,
                "-c:v", "mjpeg", "-q:v", "3", "-pix_fmt", "yuvj420p", "-f", "image2pipe", "pipe:1",
            ],
            cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 && picture.Length > 0 ? picture : null;
    }
}
