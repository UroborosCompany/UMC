// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text.RegularExpressions;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Громкость звука в файле: средняя по EBU R128 и самый громкий пик.</summary>
public sealed record Loudness(double? Lufs, double? Peak)
{
    /// <summary>Громкость ещё не считали.</summary>
    public static Loudness None { get; } = new(null, null);

    /// <summary>Что-то из двух уже известно.</summary>
    public bool IsKnown => Lufs is not null || Peak is not null;

    /// <summary>Разобрать ответ ffmpeg с итогом фильтра ebur128.</summary>
    public static Loudness Parse(string log)
    {
        // ffmpeg печатает итог последним, поэтому берём последние совпадения.
        return new Loudness(Last(log, I), Last(log, PeakLine));
    }

    private static readonly Regex I = new(@"I:\s*(-?\d+(?:[.,]\d+)?)\s*LUFS", RegexOptions.CultureInvariant);
    private static readonly Regex PeakLine = new(@"Peak:\s*(-?\d+(?:[.,]\d+)?)\s*dBFS", RegexOptions.CultureInvariant);

    private static double? Last(string log, Regex pattern)
    {
        double? value = null;
        foreach (Match match in pattern.Matches(log))
        {
            if (double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                value = number;
            }
        }

        return value;
    }
}

/// <summary>Считает громкость звуковой дорожки: один проход ffmpeg с фильтром ebur128.</summary>
public sealed class LoudnessReader(FfmpegTools tools)
{
    /// <summary>Громкость дорожки; <see cref="Loudness.None"/>, если звука нет или ffmpeg не справился.</summary>
    public async Task<Loudness> ReadAsync(MediaInfo media, CancellationToken cancellationToken = default)
    {
        var track = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio);
        if (track is null)
        {
            return Loudness.None;
        }

        // Итог фильтра ffmpeg печатает в поток ошибок — это и есть Log процесса.
        var result = await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "info", "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-af", "ebur128=peak=true", "-f", "null", "-",
            ],
            _ => { },
            cancellationToken).ConfigureAwait(false);

        return result.ExitCode != 0 ? Loudness.None : Loudness.Parse(result.Log);
    }
}
