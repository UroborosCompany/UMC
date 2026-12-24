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
        (VideoDevice.Cpu, VideoCodec.Mpeg4) => "mpeg4",
        (VideoDevice.Cpu, VideoCodec.Mpeg2) => "mpeg2video",
        (VideoDevice.Cpu, VideoCodec.Wmv) => "wmv2",
        (VideoDevice.Cpu, VideoCodec.Theora) => "libtheora",
        (VideoDevice.Cpu, VideoCodec.ProRes) => "prores_ks",
        (VideoDevice.Cpu, VideoCodec.Gif) => "gif",
        // VP9 умеет только Quick Sync, а старые кодеки – ни одна видеокарта. Их кодирует процессор.
        (_, not (VideoCodec.H264 or VideoCodec.H265 or VideoCodec.Av1)) => null,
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
        if (plan.Codec == VideoCodec.Gif)
        {
            // Цвета выбирает фильтр: у каждого кадра своя палитра.
            return [$"-c:{n}", name];
        }

        // H.264 с 10 битами не играют телевизоры и телефоны, а старые кодеки его не знают.
        var tenBits = highBitDepth && ContainerRules.HoldsHdr(plan.Codec);
        var pixels = plan.Codec == VideoCodec.ProRes ? "yuv422p10le"
            : plan.Device == VideoDevice.Cpu ? tenBits ? "yuv420p10le" : "yuv420p"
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
        if (plan.Codec is VideoCodec.Mpeg4 or VideoCodec.Mpeg2 or VideoCodec.Wmv or VideoCodec.Theora or VideoCodec.ProRes)
        {
            return Classic(plan);
        }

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

    /// <summary>Кодеки со своими старыми шкалами качества.</summary>
    private static List<(string, string)> Classic(EncodeVideo plan)
    {
        if (plan.Codec == VideoCodec.ProRes)
        {
            // Размер файла задаёт только профиль: LT, обычный или HQ.
            var profile = plan.Rate switch
            {
                RateControl.Quality { Value: <= 18 } or RateControl.Bitrate { Kbps: >= 180_000 } => "3",
                RateControl.Quality { Value: <= 23 } or RateControl.Bitrate { Kbps: >= 120_000 } => "2",
                _ => "1",
            };
            return [("profile", profile), ("vendor", "apl0")];
        }

        List<(string, string)> options = plan.Rate is RateControl.Quality quality
            ? [("q", Number(Scale(plan.Codec, quality.Value)))]
            : Bitrate(plan, limitPeaks: plan.Codec != VideoCodec.Theora);
        if (plan.Codec != VideoCodec.Theora && plan.Speed != EncodingSpeed.Fast)
        {
            options.AddRange([("mbd", "rd"), ("trellis", "1")]);
        }

        switch (plan.Codec)
        {
            case VideoCodec.Mpeg2:
                options.AddRange([("g", "15"), ("bf", "2")]);
                if (plan.Rate is RateControl.Quality)
                {
                    // Без этого размера буфера формат DVD не сходится.
                    options.AddRange([("maxrate", "40000k"), ("bufsize", "8000k")]);
                }

                break;
            case VideoCodec.Mpeg4:
                options.AddRange([("g", "240"), ("bf", "2")]);
                break;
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
        VideoCodec.Mpeg4 or VideoCodec.Mpeg2 or VideoCodec.Wmv => Math.Clamp((int)Math.Round((crf - 13) * 0.5), 2, 31),
        // У Theora шкала наоборот: 10 – лучше всего.
        VideoCodec.Theora => Math.Clamp((int)Math.Round(10 - ((crf - 14) * 0.4)), 0, 10),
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
