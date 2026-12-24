// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

/// <summary>План и настоящий ffmpeg вместе: всё, что планировщик разрешил, должно получиться.</summary>
public class PipelineTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<Container, ConversionMode> AllContainers()
    {
        var data = new TheoryData<Container, ConversionMode>();
        foreach (var container in Enum.GetValues<Container>())
        {
            data.Add(container, ConversionMode.Fast);
            data.Add(container, ConversionMode.Lossless);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllContainers))]
    public async Task Every_allowed_plan_works(Container container, ConversionMode mode)
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        string[] files =
        [
            samples.Series, samples.OldAvi, samples.Surround, samples.Hdr10,
            samples.Wmv, samples.Interlaced, samples.Phone, samples.Subtitled,
        ];

        foreach (var file in files)
        {
            var source = await new MediaReader(tools).ReadAsync(file, Token);
            var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, new() { Container = container, Mode = mode });
            if (!plan.CanStart)
            {
                // Из одного звука GIF не сделать.
                var hasPicture = source.Tracks.Any(t => t.Kind == TrackKind.Video);
                Assert.True(
                    mode == ConversionMode.Lossless || ContainerRules.IsAudioOnly(container) || (container == Container.Gif && !hasPicture),
                    $"{file} → {container}");
                continue;
            }

            var output = Path.Combine(folder, Path.GetFileName(file) + ContainerRules.Extension(container));
            ConversionResult result;
            try
            {
                result = await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
            }
            catch (ConversionException e)
            {
                throw new InvalidOperationException($"{file} → {container}: {e.Error}\n{e.Log}", e);
            }

            Assert.False(result.IsShorterThanSource, file);
            var info = await new MediaReader(tools).ReadAsync(output, Token);
            Assert.Equal(
                plan.Tracks.Where(t => t.Plan is not null).Select(t => t.Source.Kind),
                info.Tracks.Select(t => t.Kind));
        }
    }

    [Fact]
    public async Task Scales_and_changes_frame_rate_of_vertical_video()
    {
        var info = await ConvertAsync(samples.Phone, new() { MaxHeight = 480, FrameRate = 25 });
        var video = info.Tracks[0];
        Assert.Equal((480, 854, 25.0), (video.Width, video.Height, video.FrameRate));
    }

    [Fact]
    public async Task Reads_vertical_interlaced_and_hdr_video()
    {
        var reader = new MediaReader(samples.RequireTools());
        var phone = (await reader.ReadAsync(samples.Phone, Token)).Tracks[0];
        Assert.Equal((720, 1280), (phone.Width, phone.Height));
        Assert.True((await reader.ReadAsync(samples.Interlaced, Token)).Tracks[0].IsInterlaced);
        Assert.True((await reader.ReadAsync(samples.Hdr10, Token)).Tracks[0].IsHdr);
        Assert.False(phone.IsInterlaced || phone.IsHdr);
    }

    [Fact]
    public async Task Removes_interlacing_and_hdr_when_encoding()
    {
        var old = await ConvertAsync(samples.Interlaced, new());
        Assert.False(old.Tracks[0].IsInterlaced);

        var sdr = await ConvertAsync(samples.Hdr10, new() { VideoCodec = VideoCodec.H264 });
        Assert.Equal((false, 8), (sdr.Tracks[0].IsHdr, sdr.Tracks[0].BitDepth));
    }

    [Fact]
    public async Task Keeps_hdr_in_h265()
    {
        var info = await ConvertAsync(samples.Hdr10, new() { VideoCodec = VideoCodec.H265, MaxHeight = 720, FrameRate = 24 });
        Assert.Equal((true, 10), (info.Tracks[0].IsHdr, info.Tracks[0].BitDepth));
    }

    [Fact]
    public async Task Marks_chosen_audio_as_default()
    {
        var tools = samples.RequireTools();
        var source = await new MediaReader(tools).ReadAsync(samples.Series, Token);
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, new() { Container = Container.Mkv }, defaultAudio: 2);
        var output = Path.Combine(samples.NewFolder(), "a.mkv");
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);

        var audio = (await new MediaReader(tools).ReadAsync(output, Token)).Tracks.Where(t => t.Kind == TrackKind.Audio);
        Assert.Equal([false, true], audio.Select(t => t.IsDefault));
    }

    [Fact]
    public async Task Remux_does_not_encode_and_is_fast()
    {
        var time = Stopwatch.StartNew();
        await ConvertAsync(samples.Series, new() { Container = Container.Mkv, Mode = ConversionMode.Lossless });
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(3), time.Elapsed.ToString());
    }

    /// <summary>Видеокарты здесь может не быть, но ffmpeg проверяет настройки раньше, чем ищет её.</summary>
    [Theory]
    [InlineData(VideoDevice.Nvidia)]
    [InlineData(VideoDevice.Amd)]
    [InlineData(VideoDevice.Intel)]
    public async Task Card_encoders_accept_our_options(VideoDevice device)
    {
        var tools = samples.RequireTools();
        string[] badOption = ["Unrecognized option", "Unable to parse", "Error setting option", "Error applying encoder options", "out of range"];

        foreach (var codec in new[] { VideoCodec.H264, VideoCodec.H265, VideoCodec.Av1 })
        {
            foreach (var speed in Enum.GetValues<EncodingSpeed>())
            {
                foreach (var rate in new RateControl[] { new RateControl.Quality(14), new RateControl.Quality(32), new RateControl.Bitrate(4500) })
                {
                    var (works, log) = await EncoderProbe.TryAsync(tools, device, codec, Token, rate, speed);
                    Assert.True(works || log.Length > 0);
                    Assert.All(badOption, text => Assert.DoesNotContain(text, log));
                }
            }
        }
    }

    [Theory]
    [InlineData(VideoDevice.Nvidia)]
    [InlineData(VideoDevice.Amd)]
    [InlineData(VideoDevice.Intel)]
    public async Task Processor_finishes_what_card_could_not(VideoDevice device)
    {
        var tools = samples.RequireTools();
        var support = await EncoderProbe.RunAsync(tools, Token);
        var folder = samples.NewFolder();
        var job = new ConversionJob
        {
            Source = await new MediaReader(tools).ReadAsync(samples.Phone, Token),
            OutputPath = Path.Combine(folder, "a.mp4"),
            Container = Container.Mp4,
            Tracks = [new EncodeVideo(0, VideoCodec.H264, new RateControl.Quality(23), EncodingSpeed.Fast, device)],
        };

        var result = await new MediaConverter(tools).RunAsync(job, cancellationToken: Token);
        Assert.Equal(!support.Supports(device, VideoCodec.H264), result.FellBackToCpu);

        if (result.FellBackToCpu)
        {
            var strict = job with { OutputPath = Path.Combine(folder, "b.mp4"), FallBackToCpu = false };
            var error = await Assert.ThrowsAsync<ConversionException>(
                () => new MediaConverter(tools).RunAsync(strict, cancellationToken: Token));
            Assert.Equal(ConversionError.EncoderFailed, error.Error);
        }

        Assert.Single(Directory.GetFiles(folder));
    }

    private async Task<MediaInfo> ConvertAsync(string input, ConversionSettings settings)
    {
        var tools = samples.RequireTools();
        var reader = new MediaReader(tools);
        var plan = new ConversionPlanner(EncoderSupport.CpuOnly).Plan(await reader.ReadAsync(input, Token), settings);
        var output = Path.Combine(samples.NewFolder(), "результат" + ContainerRules.Extension(settings.Container));
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
        return await reader.ReadAsync(output, Token);
    }
}
