// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;

namespace UMC.Core.Conversion;

/// <summary>Настройки кодировщиков видео: своих для каждого кодека и каждой видеокарты.</summary>
public static class VideoEncoders
{
    /// <summary>Имя кодировщика в ffmpeg или null, если устройство этот кодек не поддерживает.</summary>
    public static string? Name(VideoCodec codec, VideoDevice device) => (device, codec) switch
    {
        (VideoDevice.Cpu, VideoCodec.H264) => "libx264",
        (VideoDevice.Cpu, VideoCodec.H265) => "libx265",
        (VideoDevice.Cpu, VideoCodec.Av1) => "libsvtav1",
        (VideoDevice.Cpu, VideoCodec.Vp9) => "libvpx-vp9",
        // VP9 умеет только Quick Sync, поэтому для всех видеокарт его кодирует процессор.
        (_, VideoCodec.Vp9) => null,
        _ => Family(codec) + device switch
        {
            VideoDevice.Nvidia => "_nvenc",
            VideoDevice.Amd => "_amf",
            VideoDevice.Intel => "_qsv",
            _ => throw new ArgumentOutOfRangeException(nameof(device)),
        },
    };

    /// <param name="n">Номер дорожки в результате.</param>
    /// <param name="highBitDepth">Сохранить 10 бит на цвет, если кодек это умеет.</param>
    internal static IEnumerable<string> Arguments(EncodeVideo plan, int n, bool highBitDepth)
    {
        var name = Name(plan.Codec, plan.Device)
            ?? throw new ArgumentException($"{plan.Device} cannot encode {plan.Codec}", nameof(plan));
        // H.264 с 10 битами не играют телевизоры и телефоны.
        var tenBits = highBitDepth && plan.Codec != VideoCodec.H264;
        var pixels = plan.Device == VideoDevice.Cpu
            ? tenBits ? "yuv420p10le" : "yuv420p"
            : tenBits ? "p010le" : "nv12";

        List<(string Key, string Value)> options = [("c", name), ("pix_fmt", pixels)];
        options.AddRange(plan.Device switch
        {
            VideoDevice.Nvidia => Nvenc(plan),
            VideoDevice.Amd => Amf(plan),
            VideoDevice.Intel => QuickSync(plan),
            _ => Software(plan),
        });
        return options.SelectMany(o => new[] { $"-{o.Key}:{n}", o.Value });
    }

    private static List<(string, string)> Software(EncodeVideo plan)
    {
        List<(string, string)> options = plan.Codec switch
        {
            VideoCodec.H264 => [("preset", Pick(plan, "veryfast", "medium", "slow"))],
            // Без log-level x265 пишет сводку мимо настроек журнала FFmpeg.
            VideoCodec.H265 => [("preset", Pick(plan, "veryfast", "medium", "slow")), ("x265-params", "log-level=warning")],
            VideoCodec.Av1 => [("preset", Pick(plan, "10", "7", "4"))],
            VideoCodec.Vp9 => [("deadline", "good"), ("cpu-used", Pick(plan, "5", "3", "1")), ("row-mt", "1")],
            _ => throw new ArgumentOutOfRangeException(nameof(plan)),
        };

        if (plan.Rate is RateControl.Quality quality)
        {
            options.Add(("crf", Number(Scale(plan.Codec, quality.Value))));
            if (plan.Codec == VideoCodec.Vp9)
            {
                // Без нулевого битрейта libvpx считает CRF только нижней границей.
                options.Add(("b", "0"));
            }
        }
        else if (plan.Codec == VideoCodec.Vp9)
        {
            // В обычном режиме libvpx за один проход превышает битрейт в полтора раза, с постоянным держит его.
            var kbps = $"{Number(((RateControl.Bitrate)plan.Rate).Kbps)}k";
            options.AddRange([("b", kbps), ("minrate", kbps), ("maxrate", kbps), ("bufsize", kbps)]);
        }
        else
        {
            // SVT-AV1 ограничение всплесков в этом режиме не принимает.
            options.AddRange(Bitrate(plan, limitPeaks: plan.Codec != VideoCodec.Av1));
        }

        return options;
    }

    private static List<(string, string)> Nvenc(EncodeVideo plan) =>
    [
        ("preset", Pick(plan, "p2", "p5", "p7")), ("tune", "hq"), ("rc", "vbr"), ("spatial-aq", "1"),
        .. plan.Rate is RateControl.Quality quality
            ? [("cq", Number(Scale(plan.Codec, quality.Value))), ("b", "0")]
            : Bitrate(plan, limitPeaks: true),
    ];

    private static List<(string, string)> Amf(EncodeVideo plan)
    {
        List<(string, string)> options =
            [("usage", "transcoding"), ("quality", Pick(plan, "speed", "balanced", "quality"))];
        if (plan.Rate is not RateControl.Quality quality)
        {
            return [.. options, ("rc", "vbr_peak"), .. Bitrate(plan, limitPeaks: true)];
        }

        // У AV1 своя шкала от 0 до 255, вчетверо подробнее общей.
        var qp = Scale(plan.Codec, quality.Value) * (plan.Codec == VideoCodec.Av1 ? 4 : 1);
        options.AddRange([("rc", "cqp"), ("qp_i", Number(qp)), ("qp_p", Number(qp + 2))]);
        if (plan.Codec == VideoCodec.H264)
        {
            options.Add(("qp_b", Number(qp + 4)));
        }

        return options;
    }

    private static List<(string, string)> QuickSync(EncodeVideo plan) =>
    [
        ("preset", Pick(plan, "veryfast", "medium", "slower")),
        .. plan.Rate is RateControl.Quality quality
            ? [("global_quality", Number(Scale(plan.Codec, quality.Value)))]
            : Bitrate(plan, limitPeaks: true),
    ];

    private static List<(string, string)> Bitrate(EncodeVideo plan, bool limitPeaks)
    {
        var kbps = ((RateControl.Bitrate)plan.Rate).Kbps;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(kbps);

        List<(string, string)> options = [("b", $"{Number(kbps)}k")];
        if (limitPeaks)
        {
            // Чтобы файл играл с флешки и по сети.
            options.AddRange([("maxrate", $"{Number(kbps * 3L / 2)}k"), ("bufsize", $"{Number(kbps * 2L)}k")]);
        }

        return options;
    }

    // Приближённо: на одном и том же числе разные кодеки дают разное качество.
    private static int Scale(VideoCodec codec, int crf) => codec switch
    {
        VideoCodec.H264 => crf,
        VideoCodec.H265 => Math.Min(51, crf + 3),
        VideoCodec.Av1 => Math.Min(63, (int)Math.Round((crf * 1.25) + 4)),
        VideoCodec.Vp9 => Math.Min(63, (int)Math.Round((crf * 1.25) + 2)),
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
    };

    private static string Family(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "h264",
        VideoCodec.H265 => "hevc",
        VideoCodec.Av1 => "av1",
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
    };

    private static string Pick(EncodeVideo plan, string fast, string balanced, string best) => plan.Speed switch
    {
        EncodingSpeed.Fast => fast,
        EncodingSpeed.Balanced => balanced,
        EncodingSpeed.Best => best,
        _ => throw new ArgumentOutOfRangeException(nameof(plan)),
    };

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
