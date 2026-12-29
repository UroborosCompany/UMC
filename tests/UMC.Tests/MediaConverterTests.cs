// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.Conversion;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

public class MediaConverterTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Copies_video_and_converts_other_tracks_to_mp4()
    {
        var output = Path.Combine(samples.NewFolder(), "новая папка", "Серия 03.mp4");
        var progress = new ProgressLog();

        var (result, info) = await ConvertAsync(samples.Series, output, Container.Mp4, progress,
            new CopyTrack(0),
            new EncodeAudio(1, AudioCodec.Aac, 192),
            new CopyTrack(2),
            new EncodeSubtitle(3, SubtitleCodec.MovText));

        Assert.Equal(["h264", "aac", "aac", "mov_text"], info.Tracks.Select(t => t.Codec));
        Assert.Equal([null, "rus", "jpn", "rus"], info.Tracks.Select(t => t.Language));
        Assert.False(result.IsShorterThanSource);
        Assert.Equal([output], Directory.GetFiles(Path.GetDirectoryName(output)!));

        Assert.NotEmpty(progress.Items);
        Assert.Equal(1, progress.Items[^1].Fraction!.Value, 0.05);
        Assert.Equal(progress.Items.OrderBy(p => p.Position), progress.Items);
    }

    [Theory]
    [InlineData(VideoCodec.H264, "h264", 800)]
    [InlineData(VideoCodec.H264, "h264", 2500)]
    [InlineData(VideoCodec.H265, "hevc", 1200)]
    [InlineData(VideoCodec.Av1, "av1", 1200)]
    [InlineData(VideoCodec.Vp9, "vp9", 1200)]
    public async Task Keeps_chosen_video_bitrate(VideoCodec codec, string name, int kbps)
    {
        var output = Path.Combine(samples.NewFolder(), "a.mp4");

        var (_, info) = await ConvertAsync(samples.Series, output, Container.Mp4, null,
            new EncodeVideo(0, codec, new RateControl.Bitrate(kbps), EncodingSpeed.Fast));

        Assert.Equal(name, info.Tracks[0].Codec);
        Assert.InRange(info.Tracks[0].BitRate!.Value, kbps * 800, kbps * 1200);
    }

    [Theory]
    [InlineData(96)]
    [InlineData(256)]
    public async Task Passes_chosen_audio_bitrate_to_the_right_track(int kbps)
    {
        var output = Path.Combine(samples.NewFolder(), "a.mp4");
        var source = await new MediaReader(samples.RequireTools()).ReadAsync(samples.Series, Token);
        var command = FfmpegCommand.Build(
            new ConversionJob
            {
                Source = source,
                OutputPath = output,
                Container = Container.Mp4,
                Tracks = [new CopyTrack(0), new EncodeAudio(1, AudioCodec.Aac, kbps)],
            },
            output);

        Assert.Equal($"{kbps}k", command[command.ToList().IndexOf("-b:1") + 1]);
    }

    [Fact]
    public async Task Smaller_crf_gives_bigger_file()
    {
        var folder = samples.NewFolder();
        var (good, _) = await ConvertAsync(samples.Series, Path.Combine(folder, "20.mp4"), Container.Mp4, null, Quality(20));
        var (small, _) = await ConvertAsync(samples.Series, Path.Combine(folder, "35.mp4"), Container.Mp4, null, Quality(35));
        Assert.True(good.Size > small.Size * 1.5);

        static EncodeVideo Quality(int value) => new(0, VideoCodec.H264, new RateControl.Quality(value), EncodingSpeed.Fast);
    }

    [Theory]
    [InlineData(Container.Mkv)]
    [InlineData(Container.Mp4)]
    public async Task Copies_old_avi_without_encoding(Container container)
    {
        var output = Path.Combine(samples.NewFolder(), "a." + container);
        var (_, info) = await ConvertAsync(samples.OldAvi, output, container, null, new CopyTrack(0), new CopyTrack(1));
        Assert.Equal(["mpeg4", "mp3"], info.Tracks.Select(t => t.Codec));
        Assert.Equal(4, info.Duration!.Value.TotalSeconds, 0.2);
    }

    [Fact]
    public async Task Encodes_video_with_odd_size()
    {
        var output = Path.Combine(samples.NewFolder(), "a.mov");
        var (_, info) = await ConvertAsync(samples.OldAvi, output, Container.Mov, null,
            new EncodeVideo(0, VideoCodec.H264, new RateControl.Quality(23), EncodingSpeed.Fast));
        Assert.Equal((320, 240), (info.Tracks[0].Width, info.Tracks[0].Height));
    }

    [Fact]
    public async Task Encodes_side_surround_to_opus()
    {
        var output = Path.Combine(samples.NewFolder(), "a.webm");
        var (_, info) = await ConvertAsync(samples.Surround, output, Container.WebM, null,
            new EncodeAudio(0, AudioCodec.Opus, 256));
        Assert.Equal(("opus", 6), (info.Tracks[0].Codec, info.Tracks[0].Channels));
    }

    [Theory]
    [InlineData(VideoCodec.H265, "hevc", 10)]
    [InlineData(VideoCodec.H264, "h264", 8)]
    public async Task Keeps_ten_bits_where_devices_can_play_them(VideoCodec codec, string name, int bits)
    {
        var output = Path.Combine(samples.NewFolder(), "a.mp4");
        var (_, info) = await ConvertAsync(samples.Hdr, output, Container.Mp4, null,
            new EncodeVideo(0, codec, new RateControl.Quality(28), EncodingSpeed.Fast));
        Assert.Equal((name, bits), (info.Tracks[0].Codec, info.Tracks[0].BitDepth));
    }

    [Fact]
    public async Task Cancel_stops_ffmpeg_and_leaves_no_files()
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        var source = await new MediaReader(tools).ReadAsync(samples.Series, Token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var job = new ConversionJob
        {
            Source = source,
            OutputPath = Path.Combine(folder, "a.mp4"),
            Container = Container.Mp4,
            Tracks = [new EncodeVideo(0, VideoCodec.H265, new RateControl.Quality(18), EncodingSpeed.Best)],
        };
        string[] duringWork = [];
        var progress = new ProgressLog(() =>
        {
            duringWork = Directory.GetFiles(folder);
            cancel.Cancel();
        });

        var time = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new MediaConverter(tools).RunAsync(job, progress, cancellationToken: cancel.Token));

        Assert.EndsWith(".part", Assert.Single(duringWork));
        // На быстрой машине отмена приходит уже после последнего отчёта: важно, что ход работы
        // вообще был и что ни один отчёт не перескочил через целое.
        Assert.NotEmpty(progress.Items);
        Assert.All(progress.Items, item => Assert.InRange(item.Fraction ?? 0, 0, 1));
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(15));
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public async Task Cancel_waits_for_a_file_held_by_another_program()
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var job = new ConversionJob
        {
            Source = await new MediaReader(tools).ReadAsync(samples.Series, Token),
            OutputPath = Path.Combine(folder, "a.mp4"),
            Container = Container.Mp4,
            Tracks = [new EncodeVideo(0, VideoCodec.H265, new RateControl.Quality(18), EncodingSpeed.Best)],
        };
        Task? release = null;
        var progress = new ProgressLog(() =>
        {
            // Так файл держит антивирус: читать и писать можно, удалить нельзя.
            var held = new FileStream(Assert.Single(Directory.GetFiles(folder)), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            release ??= Task.Delay(TimeSpan.FromSeconds(3), Token).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
            cancel.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new MediaConverter(tools).RunAsync(job, progress, cancellationToken: cancel.Token));

        Assert.Empty(Directory.GetFileSystemEntries(folder));
        await release!;
    }

    [Fact]
    public async Task Leftovers_are_removed_by_the_next_start()
    {
        var data = samples.NewFolder();
        var folder = samples.NewFolder();
        var part = Path.Combine(folder, "UMC-0123abcd.part");
        var foreign = Path.Combine(folder, "Чужой.part");
        await File.WriteAllTextAsync(part, "недоделано", Token);
        await File.WriteAllTextAsync(foreign, "чужое", Token);

        // Список аварийно закрытой копии. Файл с чужим именем не трогаем, даже если он туда попал.
        await File.WriteAllTextAsync(Path.Combine(data, "unfinished-1.txt"), $"{part}\n{foreign}\n", Token);
        await new TemporaryFiles(data).CleanAsync();
        Assert.Equal([foreign], Directory.GetFiles(folder));
        Assert.Empty(Directory.GetFiles(data));

        // Копия ещё работает: её файлы убирать нельзя.
        await File.WriteAllTextAsync(part, "недоделано", Token);
        var working = new TemporaryFiles(data);
        working.Add(part);
        await new TemporaryFiles(data).CleanAsync();
        Assert.True(File.Exists(part));
        await working.RemoveAsync(part);
        Assert.False(File.Exists(part));
        Assert.Empty(Directory.GetFiles(data));
    }

    [Fact]
    public async Task File_held_for_long_is_removed_later()
    {
        // Linux удаляет и открытый файл.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Только для Windows.");
        var data = samples.NewFolder();
        var part = Path.Combine(samples.NewFolder(), "UMC-0123abcd.part");
        var files = new TemporaryFiles(data);
        files.Add(part);
        await using (new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
        {
            await files.RemoveAsync(part);
            Assert.True(File.Exists(part));
            Assert.Single(Directory.GetFiles(data));
        }

        for (var time = Stopwatch.StartNew(); File.Exists(part); await Task.Delay(100, Token))
        {
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(20));
        }
    }

    [Fact]
    public async Task Error_in_progress_handler_stops_ffmpeg()
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        var job = new ConversionJob
        {
            Source = await new MediaReader(tools).ReadAsync(samples.Series, Token),
            OutputPath = Path.Combine(folder, "a.mp4"),
            Container = Container.Mp4,
            Tracks = [new EncodeVideo(0, VideoCodec.H265, new RateControl.Quality(18), EncodingSpeed.Best)],
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => new MediaConverter(tools).RunAsync(
            job, new ProgressLog(() => throw new InvalidOperationException()), cancellationToken: Token));

        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public async Task Failure_reports_reason_and_leaves_no_files()
    {
        samples.RequireTools();
        var folder = samples.NewFolder();

        // FLAC нельзя положить в WebM.
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            ConvertAsync(samples.Series, Path.Combine(folder, "a.webm"), Container.WebM, null, new CopyTrack(1)));

        Assert.Equal(ConversionError.TrackNotSupported, error.Error);
        Assert.NotEmpty(error.Log);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public async Task Never_touches_source_or_existing_file()
    {
        samples.RequireTools();
        var folder = samples.NewFolder();
        var existing = Path.Combine(folder, "a.mkv");
        await File.WriteAllTextAsync(existing, "важный файл", Token);

        var exists = await Assert.ThrowsAsync<ConversionException>(() =>
            ConvertAsync(samples.Series, existing, Container.Mkv, null, new CopyTrack(0)));
        var same = await Assert.ThrowsAsync<ConversionException>(() =>
            ConvertAsync(samples.Series, samples.Series, Container.Mkv, null, new CopyTrack(0)));

        Assert.Equal(ConversionError.OutputExists, exists.Error);
        Assert.Equal(ConversionError.OutputIsInput, same.Error);
        Assert.Equal("важный файл", await File.ReadAllTextAsync(existing, Token));
    }

    [Fact]
    public async Task Notices_that_source_breaks_off()
    {
        samples.RequireTools();
        var folder = samples.NewFolder();
        var broken = Path.Combine(folder, "обрыв.mkv");
        var bytes = await File.ReadAllBytesAsync(samples.Series, Token);
        await File.WriteAllBytesAsync(broken, bytes[..(bytes.Length / 2)], Token);

        var (result, _) = await ConvertAsync(broken, Path.Combine(folder, "a.mkv"), Container.Mkv, null, new CopyTrack(0));

        Assert.True(result.IsShorterThanSource);
    }

    [Theory]
    [InlineData("av_interleaved_write_frame(): No space left on device", ConversionError.DiskFull)]
    [InlineData("[mov] moov atom not found", ConversionError.InputDamaged)]
    [InlineData("Unknown encoder 'h264_amf'", ConversionError.EncoderFailed)]
    [InlineData("что-то новое", ConversionError.Unknown)]
    public void Recognizes_error_from_log(string log, ConversionError expected) =>
        Assert.Equal(expected, MediaConverter.ErrorFromLog(log));

    private async Task<(ConversionResult Result, MediaInfo Info)> ConvertAsync(
        string input, string output, Container container, IProgress<ConversionProgress>? progress, params TrackPlan[] tracks)
    {
        var tools = samples.RequireTools();
        var reader = new MediaReader(tools);
        var job = new ConversionJob
        {
            Source = await reader.ReadAsync(input, Token),
            OutputPath = output,
            Container = container,
            Tracks = tracks,
        };
        var result = await new MediaConverter(tools).RunAsync(job, progress, cancellationToken: Token);
        return (result, await reader.ReadAsync(output, Token));
    }

    private sealed class ProgressLog(Action? onFirst = null) : IProgress<ConversionProgress>
    {
        public List<ConversionProgress> Items { get; } = [];

        public void Report(ConversionProgress value)
        {
            Items.Add(value);
            if (Items.Count == 1)
            {
                onFirst?.Invoke();
            }
        }
    }
}
