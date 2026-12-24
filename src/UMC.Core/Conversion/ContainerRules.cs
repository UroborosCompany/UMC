// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Conversion;

/// <summary>Какие дорожки можно положить в файл каждого формата.</summary>
public static class ContainerRules
{
    public static string Extension(Container container) => container switch
    {
        Container.ThreeGp => ".3gp",
        _ => "." + container.ToString().ToLowerInvariant(),
    };

    public static bool IsAudioOnly(Container container) => container is Container.Mp3 or Container.M4a or Container.Flac
        or Container.Wav or Container.Ogg or Container.Opus or Container.Wma or Container.Ac3;

    /// <summary>Устроены как MP4: оглавление можно перенести в начало файла.</summary>
    internal static bool IsMp4Family(Container container) => container is Container.Mp4 or Container.M4v or Container.Mov
        or Container.F4v or Container.ThreeGp or Container.M4a;

    /// <summary>Субтитры в них хранятся обычным текстом.</summary>
    internal static bool HoldsMovText(Container container) =>
        container is Container.Mp4 or Container.M4v or Container.Mov or Container.ThreeGp;

    internal static bool HoldsCover(Container container) =>
        container is Container.Mp4 or Container.M4v or Container.M4a or Container.Mp3 or Container.Flac;

    /// <summary>Сжатие без потерь или без сжатия: битрейт для них не задают.</summary>
    public static bool IsLossless(AudioCodec codec) => codec is AudioCodec.Flac or AudioCodec.Pcm;

    /// <summary>Кодек хранит HDR. У остальных яркость приходится пересчитывать для обычного экрана.</summary>
    public static bool HoldsHdr(VideoCodec codec) =>
        codec is VideoCodec.H265 or VideoCodec.Av1 or VideoCodec.Vp9 or VideoCodec.ProRes;

    /// <summary>Имя кодека в ffprobe.</summary>
    public static string SourceName(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "h264",
        VideoCodec.H265 => "hevc",
        VideoCodec.Av1 => "av1",
        VideoCodec.Vp9 => "vp9",
        VideoCodec.Mpeg4 => "mpeg4",
        VideoCodec.Mpeg2 => "mpeg2video",
        VideoCodec.Wmv => "wmv2",
        VideoCodec.Theora => "theora",
        VideoCodec.ProRes => "prores",
        VideoCodec.Gif => "gif",
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
    };

    /// <summary>Имя кодека в ffprobe.</summary>
    public static string SourceName(AudioCodec codec) => codec switch
    {
        AudioCodec.Wma => "wmav2",
        AudioCodec.Pcm => "pcm_s16le",
        _ => codec.ToString().ToLowerInvariant(),
    };

    /// <summary>Файл с таким видео откроется на обычных устройствах.</summary>
    public static bool PlaysVideo(Container container, string codec) => container switch
    {
        Container.Mp4 or Container.M4v => codec is "h264" or "hevc" or "av1",
        Container.Mov => codec is "h264" or "hevc" or "prores" or "mjpeg",
        Container.Mkv => true,
        Container.WebM => codec is "vp9" or "av1" or "vp8",
        Container.Avi => codec is "h264" or "mpeg4" or "msmpeg4v3" or "mjpeg",
        Container.Ts => codec is "h264" or "hevc" or "mpeg2video",
        Container.M2ts => codec is "h264" or "hevc" or "mpeg2video" or "vc1",
        Container.Wmv => codec is "wmv1" or "wmv2" or "wmv3" or "vc1",
        Container.Mpg or Container.Vob => codec is "mpeg2video" or "mpeg1video",
        Container.Flv => codec is "h264" or "flv1",
        Container.F4v => codec is "h264",
        Container.ThreeGp => codec is "h264" or "mpeg4" or "h263",
        Container.Ogv => codec is "theora",
        Container.Gif => codec is "gif",
        _ => false,
    };

    /// <summary>Записать можно, но откроют не все плееры. Только по прямой просьбе пользователя.</summary>
    public static bool AcceptsVideo(Container container, string codec) =>
        PlaysVideo(container, codec) || (container, codec) is
            (Container.Mp4 or Container.M4v, "mpeg4" or "mpeg2video") or
            (Container.Mp4, "vp9") or
            (Container.Mov, "mpeg4" or "mpeg2video" or "dvvideo");

    /// <inheritdoc cref="PlaysVideo"/>
    public static bool PlaysAudio(Container container, string codec) => container switch
    {
        Container.Mp4 or Container.M4v or Container.Ts => codec is "aac" or "mp3" or "ac3" or "eac3",
        Container.Mov => codec is "aac" or "mp3" or "ac3" or "eac3" or "alac" or "pcm_s16le" or "pcm_s24le",
        // Звук с Blu-ray и DVD в сыром виде MKV не принимает.
        Container.Mkv => codec is not ("pcm_bluray" or "pcm_dvd"),
        Container.WebM => codec is "opus" or "vorbis",
        Container.Avi => codec is "mp3" or "ac3" or "pcm_s16le",
        Container.M2ts => codec is "ac3" or "eac3" or "dts" or "aac",
        Container.Wmv or Container.Wma => codec is "wmav1" or "wmav2" or "wmapro",
        Container.Mpg or Container.Vob => codec is "mp2" or "ac3",
        // MP3 во Flash бывает не с любой частотой звука, поэтому берём только AAC.
        Container.Flv or Container.F4v or Container.ThreeGp => codec is "aac",
        Container.Ogv or Container.Ogg => codec is "vorbis" or "opus" or "flac",
        Container.Mp3 => codec is "mp3",
        Container.M4a => codec is "aac" or "alac",
        Container.Flac => codec is "flac",
        Container.Wav => codec is "pcm_s16le" or "pcm_s24le" or "pcm_s32le" or "pcm_f32le" or "pcm_u8",
        Container.Opus => codec is "opus",
        Container.Ac3 => codec is "ac3",
        _ => false,
    };

    /// <inheritdoc cref="AcceptsVideo"/>
    public static bool AcceptsAudio(Container container, string codec) =>
        PlaysAudio(container, codec) || (container, codec) is
            (Container.Mp4 or Container.M4v, "flac" or "opus" or "alac" or "dts" or "truehd") or
            (Container.Ts, "dts" or "mp2" or "opus") or
            (Container.M4a, "ac3");

    public static VideoCodec DefaultVideo(Container container) => container switch
    {
        Container.WebM => VideoCodec.Av1,
        Container.Wmv => VideoCodec.Wmv,
        Container.Mpg or Container.Vob => VideoCodec.Mpeg2,
        Container.Ogv => VideoCodec.Theora,
        Container.Gif => VideoCodec.Gif,
        _ => VideoCodec.H264,
    };

    public static AudioCodec DefaultAudio(Container container) => container switch
    {
        Container.WebM or Container.Opus => AudioCodec.Opus,
        Container.Avi or Container.Mp3 => AudioCodec.Mp3,
        Container.Flac => AudioCodec.Flac,
        Container.Wav => AudioCodec.Pcm,
        Container.Mpg => AudioCodec.Mp2,
        Container.Vob or Container.M2ts or Container.Ac3 => AudioCodec.Ac3,
        Container.Wmv or Container.Wma => AudioCodec.Wma,
        Container.Ogv or Container.Ogg => AudioCodec.Vorbis,
        _ => AudioCodec.Aac,
    };
}
