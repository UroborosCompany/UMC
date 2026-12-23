// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Conversion;

/// <summary>Какие дорожки можно положить в файл каждого формата.</summary>
public static class ContainerRules
{
    public static string Extension(Container container) => container switch
    {
        Container.WebM => ".webm",
        _ => "." + container.ToString().ToLowerInvariant(),
    };

    public static bool IsAudioOnly(Container container) => container is Container.Mp3 or Container.Flac;

    /// <summary>Имя кодека в ffprobe.</summary>
    public static string SourceName(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "h264",
        VideoCodec.H265 => "hevc",
        VideoCodec.Av1 => "av1",
        VideoCodec.Vp9 => "vp9",
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
    };

    /// <summary>Имя кодека в ffprobe.</summary>
    public static string SourceName(AudioCodec codec) => codec.ToString().ToLowerInvariant();

    /// <summary>Файл с таким видео откроется на обычных устройствах.</summary>
    public static bool PlaysVideo(Container container, string codec) => container switch
    {
        Container.Mp4 => codec is "h264" or "hevc" or "av1",
        Container.Mov => codec is "h264" or "hevc" or "prores" or "mjpeg",
        Container.Mkv => true,
        Container.WebM => codec is "vp9" or "av1" or "vp8",
        Container.Avi => codec is "h264" or "mpeg4" or "msmpeg4v3" or "mjpeg",
        Container.Ts => codec is "h264" or "hevc" or "mpeg2video",
        _ => false,
    };

    /// <summary>Записать можно, но откроют не все плееры. Только по прямой просьбе пользователя.</summary>
    public static bool AcceptsVideo(Container container, string codec) =>
        PlaysVideo(container, codec) || (container, codec) is
            (Container.Mp4, "mpeg4" or "vp9" or "mpeg2video") or
            (Container.Mov, "mpeg4" or "mpeg2video" or "dvvideo");

    /// <inheritdoc cref="PlaysVideo"/>
    public static bool PlaysAudio(Container container, string codec) => container switch
    {
        Container.Mp4 or Container.Ts => codec is "aac" or "mp3" or "ac3" or "eac3",
        Container.Mov => codec is "aac" or "mp3" or "ac3" or "eac3" or "alac" or "pcm_s16le" or "pcm_s24le",
        // Звук с Blu-ray и DVD в сыром виде MKV не принимает.
        Container.Mkv => codec is not ("pcm_bluray" or "pcm_dvd"),
        Container.WebM => codec is "opus" or "vorbis",
        Container.Avi => codec is "mp3" or "ac3" or "pcm_s16le",
        Container.Mp3 => codec is "mp3",
        Container.Flac => codec is "flac",
        _ => false,
    };

    /// <inheritdoc cref="AcceptsVideo"/>
    public static bool AcceptsAudio(Container container, string codec) =>
        PlaysAudio(container, codec) || (container, codec) is
            (Container.Mp4, "flac" or "opus" or "alac" or "dts" or "truehd") or
            (Container.Ts, "dts" or "mp2" or "opus");

    public static VideoCodec DefaultVideo(Container container) =>
        container == Container.WebM ? VideoCodec.Av1 : VideoCodec.H264;

    public static AudioCodec DefaultAudio(Container container) => container switch
    {
        Container.WebM => AudioCodec.Opus,
        Container.Avi or Container.Mp3 => AudioCodec.Mp3,
        Container.Flac => AudioCodec.Flac,
        _ => AudioCodec.Aac,
    };
}
