// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Узнаёт через ffprobe, что находится внутри файла.</summary>
public sealed partial class MediaReader(FfmpegTools tools)
{
    /// <exception cref="FileNotFoundException">Файла нет.</exception>
    /// <exception cref="MediaReadException">Файл повреждён или это не видео и не звук.</exception>
    public async Task<MediaInfo> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(null, path);
        }

        var json = new StringBuilder();
        var result = await ExternalProcess.RunAsync(
            tools.Ffprobe,
            ["-v", "error", "-of", "json", "-show_format", "-show_streams", "-show_data_hash", "md5", FfmpegTools.FileUrl(path)],
            line => json.AppendLine(line),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            throw new MediaReadException(path, result.Log);
        }

        var info = Parse(json.ToString(), path, new FileInfo(path).Length);
        return info.Tracks.Count > 0 ? info : throw new MediaReadException(path, result.Log);
    }

    /// <summary>
    /// Узнаёт длину видео, если она не записана в файле: так бывает у записей из браузера и у оборванной записи экрана.
    /// Для этого приходится прочитать файл целиком.
    /// </summary>
    public async Task<MediaInfo> WithDurationAsync(MediaInfo media, CancellationToken cancellationToken = default)
    {
        if (media.Duration > TimeSpan.Zero || media.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Video or TrackKind.Audio) is not { } track)
        {
            return media;
        }

        var progress = new ProgressParser(null);
        await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error", "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-c", "copy", "-progress", "pipe:1", "-f", "null", "-",
            ],
            line => progress.Add(line),
            cancellationToken).ConfigureAwait(false);
        return progress.Position > TimeSpan.Zero ? media with { Duration = progress.Position } : media;
    }

    /// <summary>Разбирает ответ ffprobe.</summary>
    public static MediaInfo Parse(string json, string path, long size)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var format = root.TryGetProperty("format", out var f) ? f : default;

        var tracks = root.TryGetProperty("streams", out var streams)
            ? streams.EnumerateArray().Select(ParseTrack).ToList()
            : [];
        var bitRate = Integer(format, "bit_rate");
        EstimateVideoBitRate(tracks, bitRate);

        return new MediaInfo
        {
            Path = path,
            Size = size,
            Format = Text(format, "format_name") ?? "",
            Duration = Seconds(format, "duration") ?? tracks.Max(t => t.Duration),
            StartTime = Moment(format, "start_time"),
            BitRate = bitRate,
            Tracks = tracks,
        };
    }

    private static MediaTrack ParseTrack(JsonElement stream)
    {
        var tags = Child(stream, "tags");
        var disposition = Child(stream, "disposition");
        var kind = Text(stream, "codec_type") switch
        {
            "video" when Integer(disposition, "attached_pic") == 1 => TrackKind.Cover,
            "video" => TrackKind.Video,
            "audio" => TrackKind.Audio,
            "subtitle" => TrackKind.Subtitle,
            "attachment" => TrackKind.Attachment,
            _ => TrackKind.Data,
        };
        var isPicture = kind is TrackKind.Video or TrackKind.Cover;
        var language = Text(tags, "language");
        var width = isPicture ? (int?)Integer(stream, "width") : null;
        var height = isPicture ? (int?)Integer(stream, "height") : null;
        var pixel = (isPicture ? Ratio(Text(stream, "sample_aspect_ratio")?.Replace(':', '/')) : null) ?? 1;
        if (IsSideways(stream))
        {
            pixel = 1 / pixel;
            (width, height) = (height, width);
        }

        return new MediaTrack
        {
            Index = (int)Integer(stream, "index")!.Value,
            Kind = kind,
            Codec = Text(stream, "codec_name") ?? "unknown",
            Language = language is "und" ? null : language,
            Title = Text(tags, "title"),
            IsDefault = Integer(disposition, "default") == 1,
            IsForced = Integer(disposition, "forced") == 1,
            Duration = Seconds(stream, "duration") ?? TagDuration(tags),
            // В MKV битрейт дорожки лежит в тегах, если файл собран MKVToolNix.
            BitRate = Integer(stream, "bit_rate") ?? Integer(tags, "BPS") ?? Integer(tags, "BPS-eng"),
            Width = width,
            Height = height,
            PixelRatio = pixel,
            FrameRate = kind == TrackKind.Video
                ? Ratio(Text(stream, "avg_frame_rate")) ?? Ratio(Text(stream, "r_frame_rate"))
                : null,
            BitDepth = isPicture ? BitDepth(Text(stream, "pix_fmt")) : null,
            IsInterlaced = Text(stream, "field_order") is "tt" or "bb" or "tb" or "bt",
            Turn = isPicture ? Turn(stream) : 0,
            ColorSpace = isPicture && Text(stream, "color_space") is not "unknown" and var color ? color : null,
            ReorderedFrames = (int?)Integer(stream, "has_b_frames") ?? 0,
            SetupHash = Text(stream, "extradata_hash"),
            // PQ (HDR10, Dolby Vision) и HLG.
            IsHdr = Text(stream, "color_transfer") is "smpte2084" or "arib-std-b67",
            Channels = (int?)Integer(stream, "channels"),
            ChannelLayout = Text(stream, "channel_layout"),
            SampleRate = (int?)Integer(stream, "sample_rate"),
            // Считает строки только MKVToolNix. В MP4 число кадров включает и промежутки без текста.
            LineCount = kind == TrackKind.Subtitle
                ? (int?)(Integer(tags, "NUMBER_OF_FRAMES") ?? Integer(tags, "NUMBER_OF_FRAMES-eng"))
                : null,
        };
    }

    // Во многих MKV битрейт видео не записан. Если известны все звуковые дорожки, вычитаем их из общего.
    private static void EstimateVideoBitRate(List<MediaTrack> tracks, long? total)
    {
        var videos = tracks.Where(t => t.Kind == TrackKind.Video).ToList();
        var audio = tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        if (total is null || videos is not [{ BitRate: null } video] || audio.Any(t => t.BitRate is null))
        {
            return;
        }

        var rest = total.Value - audio.Sum(t => t.BitRate!.Value);
        if (rest > 0)
        {
            tracks[tracks.IndexOf(video)] = video with { BitRate = rest, IsBitRateEstimated = true };
        }
    }

    // Телефон пишет кадр лёжа и добавляет пометку «повернуть на 90°»; ffmpeg поворачивает его сам.
    private static bool IsSideways(JsonElement stream) => Turn(stream) % 180 != 0;

    private static int Turn(JsonElement stream)
    {
        var sideData = Child(stream, "side_data_list");
        return sideData.ValueKind == JsonValueKind.Array
            ? (int)(sideData.EnumerateArray().Select(d => Integer(d, "rotation")).FirstOrDefault(a => a is not null) ?? 0)
            : 0;
    }

    private static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement parent, string name)
    {
        var value = Child(parent, name);
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() is { Length: > 0 } text ? text : null,
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static long? Integer(JsonElement parent, string name) =>
        long.TryParse(Text(parent, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static TimeSpan? Seconds(JsonElement parent, string name) =>
        double.TryParse(Text(parent, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
            ? TimeSpan.FromSeconds(value)
            : null;

    private static TimeSpan Moment(JsonElement parent, string name) =>
        double.TryParse(Text(parent, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? TimeSpan.FromSeconds(value)
            : TimeSpan.Zero;

    // В MKV длительность дорожки записана тегом вида «00:24:10.123000000»; TimeSpan понимает до 7 знаков.
    private static TimeSpan? TagDuration(JsonElement tags)
    {
        var text = Text(tags, "DURATION") ?? Text(tags, "DURATION-eng");
        return text is not null
            && TimeSpan.TryParse(text.Length > 16 ? text[..16] : text, CultureInfo.InvariantCulture, out var value)
            && value > TimeSpan.Zero
                ? value
                : null;
    }

    private static double? Ratio(string? text)
    {
        var parts = text?.Split('/');
        return parts is [var top, var bottom]
            && double.TryParse(top, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(bottom, CultureInfo.InvariantCulture, out var b)
            && a > 0 && b > 0
                ? a / b
                : null;
    }

    private static int? BitDepth(string? pixelFormat)
    {
        if (pixelFormat is null)
        {
            return null;
        }

        var match = HighBitDepth().Match(pixelFormat);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 8;
    }

    // yuv420p10le, p010le, gray12le…
    [GeneratedRegex(@"(?:p0?|gray)(9|10|12|14|16)(?:le|be)$")]
    private static partial Regex HighBitDepth();
}
