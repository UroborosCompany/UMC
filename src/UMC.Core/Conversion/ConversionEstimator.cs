// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Media;

namespace UMC.Core.Conversion;

/// <param name="Size">Размер готового файла в байтах.</param>
/// <param name="VideoKbps">Битрейт нового видео; null, если оно не перекодируется.</param>
/// <param name="FramesPerSecond">Скорость кодирования; null, если видео не перекодируется.</param>
public sealed record ConversionEstimate(TimeSpan Time, long Size, int? VideoKbps, double? FramesPerSecond);

/// <summary>
/// Прикидывает время и размер до запуска. Начальные скорости взяты для средних компьютеров;
/// после первой же работы их заменяет скорость, измеренная на этом.
/// </summary>
/// <param name="measured">Измеренные скорости. Словарь пополняется, хранит его вызывающий.</param>
public sealed class ConversionEstimator(IDictionary<string, double> measured)
{
    private const double FullHdPixels = 1920 * 1080;

    public ConversionEstimate Estimate(ConversionPlan plan)
    {
        var source = plan.Source;
        var seconds = source.Duration?.TotalSeconds ?? 0;
        var megabytes = source.Size / 1048576.0;
        double kbps = 0, encoding = 0;
        int? videoKbps = null;
        double? speed = null;

        // У дорожек, битрейт которых в файле не записан, он примерно такой, чтобы вместе вышел размер файла.
        var media = source.Tracks.Where(t => t.Kind is TrackKind.Video or TrackKind.Audio).ToList();
        var unknown = media.Count(t => t.BitRate is null);
        var rest = seconds > 0 && unknown > 0
            ? Math.Max(0, (source.Size * 8 / seconds) - media.Sum(t => t.BitRate ?? 0)) / unknown
            : 0;

        foreach (var track in plan.Tracks)
        {
            switch (track.Plan)
            {
                case EncodeVideo video:
                    speed = Speed(video, track.Source);
                    videoKbps = VideoBitrate(video, track.Source);
                    kbps += videoKbps.Value;
                    encoding = Math.Max(encoding, seconds * FrameRate(video, track.Source) / speed.Value);
                    break;

                case EncodeAudio audio:
                    kbps += audio.Codec == AudioCodec.Flac ? 900 : audio.Kbps;
                    encoding = Math.Max(encoding, seconds / 140);
                    break;

                case CopyTrack:
                    kbps += (track.Source.BitRate ?? (track.Source.Kind is TrackKind.Video or TrackKind.Audio ? rest : 0)) / 1000.0;
                    break;
            }
        }

        // Копирование упирается в диск: считаем примерно 500 МБ/с.
        var time = TimeSpan.FromSeconds(0.4 + (megabytes / 520) + encoding);
        return new ConversionEstimate(time, (long)(kbps * 1000 / 8 * seconds), videoKbps, speed);
    }

    /// <summary>Запоминает настоящую скорость, чтобы следующие оценки были точнее.</summary>
    public void Learn(EncodeVideo plan, MediaTrack source, double framesPerSecond)
    {
        if (framesPerSecond <= 0)
        {
            return;
        }

        var full = framesPerSecond / SizeFactor(plan, source);
        var key = Key(plan);
        measured[key] = measured.TryGetValue(key, out var before) ? (before + full) / 2 : full;
    }

    private double Speed(EncodeVideo plan, MediaTrack source) =>
        (measured.TryGetValue(Key(plan), out var known) ? known : Typical(plan)) * SizeFactor(plan, source);

    private static string Key(EncodeVideo plan) => $"{plan.Device}/{plan.Codec}/{plan.Speed}";

    private static double SizeFactor(EncodeVideo plan, MediaTrack source) =>
        Math.Clamp(FullHdPixels / Pixels(plan, source), 0.25, 4);

    private static double Pixels(EncodeVideo plan, MediaTrack source) => plan.Size is { } size
        ? (double)size.Width * size.Height
        : (double)(source.Width ?? 1920) * (source.Height ?? 1080);

    private static double FrameRate(EncodeVideo plan, MediaTrack source) => plan.FrameRate ?? source.FrameRate ?? 25;

    // Кадров 1080p в секунду.
    private static double Typical(EncodeVideo plan)
    {
        double[] speeds = (plan.Device, plan.Speed) switch
        {
            (VideoDevice.Nvidia, _) => [520, 430, 360, 0],
            (VideoDevice.Amd, _) => [480, 440, 370, 0],
            (VideoDevice.Intel, _) => [400, 330, 280, 0],
            (_, EncodingSpeed.Fast) => [260, 95, 110, 45],
            (_, EncodingSpeed.Balanced) => [140, 46, 52, 24],
            _ => [58, 19, 15, 9],
        };
        return speeds[(int)plan.Codec] * (plan.Device != VideoDevice.Cpu && plan.Speed == EncodingSpeed.Fast ? 1.15 : 1);
    }

    private static int VideoBitrate(EncodeVideo plan, MediaTrack source)
    {
        if (plan.Rate is RateControl.Bitrate bitrate)
        {
            return bitrate.Kbps;
        }

        // Шесть шагов CRF меняют размер примерно вдвое.
        var kbps = 6000
            * Math.Pow(Pixels(plan, source) / FullHdPixels, 0.75)
            * Math.Sqrt(FrameRate(plan, source) / 30)
            * Math.Pow(2, (21 - ((RateControl.Quality)plan.Rate).Value) / 6.0)
            * plan.Codec switch { VideoCodec.H265 => 0.62, VideoCodec.Av1 => 0.52, VideoCodec.Vp9 => 0.65, _ => 1 }
            * (plan.Device == VideoDevice.Cpu ? 0.86 : 1);
        return (int)Math.Min(kbps, source.BitRate / 1000.0 * 1.02 ?? double.MaxValue);
    }
}
