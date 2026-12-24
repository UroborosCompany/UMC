// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Subtitles;

/// <summary>Достаёт из видео дорожку субтитров.</summary>
public sealed class SubtitleExtractor(FfmpegTools tools)
{
    /// <param name="progress">Прочитанная доля файла: дорожка разбросана по нему всему, поэтому большой фильм читается не сразу.</param>
    /// <param name="range">Какую часть прочитать; время строк считается от её начала. null — всю.</param>
    /// <exception cref="SubtitleException">Дорожка состоит из картинок, или в ней нет текста.</exception>
    /// <exception cref="ConversionException">FFmpeg не смог прочитать файл.</exception>
    public async Task<SubtitleContent> ExtractAsync(
        MediaInfo media,
        MediaTrack track,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        (TimeSpan From, TimeSpan Length)? range = null)
    {
        if (!track.IsTextSubtitle)
        {
            throw new SubtitleException(track.IsImageSubtitle ? SubtitleError.Pictures : SubtitleError.Unknown);
        }

        if (!File.Exists(media.Path))
        {
            throw new ConversionException(ConversionError.InputNotFound);
        }

        var (codec, format, extension) = track.Codec switch
        {
            "ass" or "ssa" => ("copy", "ass", ".ass"),
            "webvtt" => ("copy", "webvtt", ".vtt"),
            _ => ("srt", "srt", ".srt"),
        };
        var temporary = Path.Combine(Path.GetTempPath(), $"umc-{Guid.NewGuid():N}{extension}");
        var parser = new ProgressParser(media.Duration);
        try
        {
            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                [
                    "-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1",
                    .. range is { } part ? (string[])["-ss", Seconds(part.From), "-t", Seconds(part.Length)] : [],
                    "-i", FfmpegTools.FileUrl(media.Path),
                    "-map", $"0:{track.Index}", "-c", codec, "-f", format, FfmpegTools.FileUrl(temporary),
                ],
                line =>
                {
                    if (parser.Add(line)?.Fraction is { } fraction)
                    {
                        progress?.Report(fraction);
                    }
                },
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new ConversionException(MediaConverter.ErrorFromLog(result.Log), result.Log);
            }

            return await Task.Run(() => SubtitleFiles.Read(temporary, TextEncoding.Utf8).Content, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}
