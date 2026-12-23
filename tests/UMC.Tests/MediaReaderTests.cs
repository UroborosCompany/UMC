// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

public class MediaReaderTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_tracks_languages_and_bitrates()
    {
        var info = await new MediaReader(samples.RequireTools()).ReadAsync(samples.Series, Token);

        Assert.Equal(8, info.Duration!.Value.TotalSeconds, 0.2);
        Assert.Equal(
            [
                (TrackKind.Video, "h264", null), (TrackKind.Audio, "flac", "rus"),
                (TrackKind.Audio, "aac", "jpn"), (TrackKind.Subtitle, "ass", "rus"),
            ],
            info.Tracks.Select(t => (t.Kind, t.Codec, t.Language)));
        Assert.Equal("Дубляж", info.Tracks[1].Title);

        var video = info.Tracks[0];
        Assert.Equal((640, 360, 30.0, 8), (video.Width, video.Height, video.FrameRate, video.BitDepth));
        Assert.Equal(8, video.Duration!.Value.TotalSeconds, 0.2);
        Assert.True(info.BitRate > 0);
    }

    [Fact]
    public async Task Reads_ten_bit_video()
    {
        var info = await new MediaReader(samples.RequireTools()).ReadAsync(samples.Hdr, Token);
        Assert.Equal(10, info.Tracks[0].BitDepth);
    }

    [Fact]
    public async Task Rejects_file_that_is_not_media()
    {
        var reader = new MediaReader(samples.RequireTools());
        var path = Path.Combine(samples.NewFolder(), "документ.mp4");
        await File.WriteAllTextAsync(path, "это не видео", Token);

        await Assert.ThrowsAsync<MediaReadException>(() => reader.ReadAsync(path, Token));
        await Assert.ThrowsAsync<FileNotFoundException>(() => reader.ReadAsync(path + ".нет", Token));
    }

    [Fact]
    public void Takes_bitrate_from_tags_and_estimates_missing_video_bitrate()
    {
        const string Json = """
            {
              "streams": [
                { "index": 0, "codec_type": "video", "codec_name": "hevc", "pix_fmt": "p010le", "avg_frame_rate": "24000/1001" },
                { "index": 1, "codec_type": "audio", "codec_name": "ac3", "tags": { "BPS": "448000", "DURATION": "00:24:10.500000000" } },
                { "index": 2, "codec_type": "video", "codec_name": "mjpeg", "disposition": { "attached_pic": 1 } }
              ],
              "format": { "format_name": "matroska,webm", "bit_rate": "5448000" }
            }
            """;

        var info = MediaReader.Parse(Json, "a.mkv", 1);

        Assert.Equal((5_000_000L, true), (info.Tracks[0].BitRate, info.Tracks[0].IsBitRateEstimated));
        Assert.Equal((448_000L, false), (info.Tracks[1].BitRate, info.Tracks[1].IsBitRateEstimated));
        Assert.Equal(10, info.Tracks[0].BitDepth);
        Assert.Equal(23.976, info.Tracks[0].FrameRate!.Value, 0.001);
        Assert.Equal(TrackKind.Cover, info.Tracks[2].Kind);
        Assert.Equal(new TimeSpan(0, 0, 24, 10, 500), info.Duration);
    }
}
