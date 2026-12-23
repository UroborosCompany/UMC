// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using Xunit;

namespace UMC.Tests;

/// <summary>Правила из утверждённого макета. FFmpeg здесь не нужен.</summary>
public class ConversionPlannerTests
{
    private static readonly MediaTrack Hevc =
        new() { Index = 0, Kind = TrackKind.Video, Codec = "hevc", Width = 1920, Height = 1080, FrameRate = 23.976, BitRate = 6_400_000 };

    private static readonly MediaTrack Flac = new() { Index = 1, Kind = TrackKind.Audio, Codec = "flac", Channels = 2, IsDefault = true };
    private static readonly MediaTrack Aac = new() { Index = 2, Kind = TrackKind.Audio, Codec = "aac", Channels = 6 };
    private static readonly MediaTrack Ass = new() { Index = 3, Kind = TrackKind.Subtitle, Codec = "ass" };
    private static readonly MediaInfo Series = Info(Hevc, Flac, Aac, Ass);

    private static readonly VideoDevice[] Cards = [VideoDevice.Nvidia, VideoDevice.Amd];
    private static readonly VideoCodec[] CardCodecs = [VideoCodec.H264, VideoCodec.H265, VideoCodec.Av1];

    private static readonly EncoderSupport BothCards = new(Cards.SelectMany(d => CardCodecs.Select(c => (d, c))));

    [Fact]
    public void Balanced_mode_copies_what_mp4_accepts()
    {
        var plan = Plan(Series, new());

        Assert.Equal([TrackDecision.Copy, TrackDecision.Encode, TrackDecision.Copy, TrackDecision.Encode], Decisions(plan));
        Assert.Equal(new EncodeAudio(1, AudioCodec.Aac, 192), plan.Tracks[1].Plan);
        Assert.Equal(PlanNote.StylesLost, plan.Tracks[3].Note);
        Assert.True(plan.CanStart);
        Assert.Null(plan.Device);
    }

    [Fact]
    public void Mkv_copies_everything()
    {
        var plan = Plan(Series, new() { Container = Container.Mkv });
        Assert.All(plan.Tracks, t => Assert.Equal(TrackDecision.Copy, t.Decision));
    }

    [Fact]
    public void Lossless_mode_refuses_what_it_cannot_copy()
    {
        var plan = Plan(Series, new() { Container = Container.WebM, Mode = ConversionMode.Lossless });

        Assert.Equal((TrackDecision.Impossible, PlanNote.NeedsEncoding), (plan.Tracks[0].Decision, plan.Tracks[0].Note));
        Assert.False(plan.CanStart);
        Assert.Throws<InvalidOperationException>(() => plan.ToJob("a.webm"));
    }

    [Fact]
    public void Lossless_mode_warns_when_few_players_open_the_result()
    {
        var plan = Plan(Series, new() { Mode = ConversionMode.Lossless });
        Assert.Equal((TrackDecision.Copy, PlanNote.FewPlayers), (plan.Tracks[1].Decision, plan.Tracks[1].Note));
        Assert.True(plan.CanStart);
    }

    [Fact]
    public void Codec_that_does_not_fit_container_is_reported()
    {
        var plan = Plan(Series, new() { Container = Container.WebM, VideoCodec = VideoCodec.H264 });
        Assert.Equal(PlanNote.CodecNotAllowed, plan.Tracks[0].Note);
        Assert.False(plan.CanStart);
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(6400, false)]
    [InlineData(8000, false)]
    public void Bitrate_limit_encodes_only_bigger_video(int kbps, bool encodes)
    {
        var plan = Plan(Series, new() { VideoKbps = kbps });
        Assert.Equal(encodes ? new RateControl.Bitrate(kbps) : null, (plan.Tracks[0].Plan as EncodeVideo)?.Rate);
    }

    [Fact]
    public void Bitrate_limit_encodes_video_with_unknown_bitrate()
    {
        var plan = Plan(Info(Hevc with { BitRate = null }), new() { VideoKbps = 8000 });
        Assert.Equal(TrackDecision.Encode, plan.Tracks[0].Decision);
    }

    [Theory]
    [InlineData(ConversionMode.Balanced, null, null, VideoDevice.Nvidia)]
    [InlineData(ConversionMode.Fast, null, VideoDevice.Amd, VideoDevice.Amd)]
    [InlineData(ConversionMode.Best, null, VideoDevice.Amd, VideoDevice.Cpu)]
    [InlineData(ConversionMode.Best, VideoDevice.Amd, null, VideoDevice.Amd)]
    [InlineData(ConversionMode.Balanced, VideoDevice.Intel, null, VideoDevice.Cpu)]
    public void Chooses_device(ConversionMode mode, VideoDevice? wanted, VideoDevice? preferred, VideoDevice expected)
    {
        var settings = new ConversionSettings { Mode = mode, Device = wanted, VideoCodec = VideoCodec.H264 };
        Assert.Equal(expected, new ConversionPlanner(BothCards, preferred).Plan(Series, settings).Device);
    }

    [Fact]
    public void Uses_processor_without_cards_and_for_vp9()
    {
        var vp9 = new ConversionSettings { Container = Container.WebM, VideoCodec = VideoCodec.Vp9 };
        Assert.Equal(VideoDevice.Cpu, Plan(Series, vp9).Device);
        Assert.Equal(VideoDevice.Cpu, new ConversionPlanner(EncoderSupport.CpuOnly).Plan(Series, new() { VideoCodec = VideoCodec.H264 }).Device);
    }

    [Theory]
    [InlineData(1920, 1080, 720, 1280, 720)]
    [InlineData(3840, 1600, 1080, 1920, 800)]
    [InlineData(1080, 1920, 720, 720, 1280)]
    [InlineData(720, 576, 480, 600, 480)]
    public void Fits_frame_into_box(int width, int height, int box, int newWidth, int newHeight)
    {
        var plan = Plan(Info(Hevc with { Width = width, Height = height }), new() { MaxHeight = box });
        Assert.Equal(new FrameSize(newWidth, newHeight), ((EncodeVideo)plan.Tracks[0].Plan!).Size);
    }

    [Fact]
    public void Small_video_is_not_enlarged_and_same_frame_rate_is_not_changed()
    {
        var plan = Plan(Series, new() { MaxHeight = 2160, FrameRate = 24 });
        Assert.Equal(TrackDecision.Copy, plan.Tracks[0].Decision);
    }

    [Fact]
    public void Audio_file_takes_one_track()
    {
        var plan = new ConversionPlanner(BothCards).Plan(Series, new() { Container = Container.Mp3 }, defaultAudio: 2);

        Assert.Equal([TrackDecision.Drop, TrackDecision.Drop, TrackDecision.Encode, TrackDecision.SideFile], Decisions(plan));
        Assert.Equal(PlanNote.OnlyOneAudio, plan.Tracks[1].Note);
        Assert.Equal(2, ((EncodeAudio)plan.Tracks[2].Plan!).Channels);
    }

    [Fact]
    public void Channels_are_only_reduced()
    {
        var stereo = Plan(Series, new() { Channels = 2 });
        Assert.Equal(2, ((EncodeAudio)stereo.Tracks[2].Plan!).Channels);
        var surround = Plan(Series, new() { Channels = 6 });
        Assert.Null(((EncodeAudio)surround.Tracks[1].Plan!).Channels);
        Assert.Equal(TrackDecision.Copy, surround.Tracks[2].Decision);
    }

    [Fact]
    public void User_choice_for_a_track_wins()
    {
        var choices = new Dictionary<int, TrackChoice>
        {
            [0] = new(Action: TrackAction.Encode),
            [1] = new(Action: TrackAction.Copy),
            [2] = new(Include: false),
        };
        var plan = new ConversionPlanner(BothCards).Plan(Series, new(), choices, defaultAudio: 1);

        Assert.Equal([TrackDecision.Encode, TrackDecision.Copy, TrackDecision.Drop, TrackDecision.Encode], Decisions(plan));
        Assert.Equal(1, plan.ToJob("a.mp4").DefaultAudio);
    }

    [Fact]
    public void Nothing_to_write_means_cannot_start()
    {
        Assert.False(Plan(Info(Hevc), new() { Container = Container.Mp3 }).CanStart);
        Assert.False(Plan(Info(Ass with { Codec = "hdmv_pgs_subtitle" }), new()).CanStart);
    }

    [Fact]
    public void Hdr_goes_to_h265_unless_h264_is_chosen()
    {
        var hdr = Info(Hevc with { IsHdr = true, BitDepth = 10, Codec = "vp9" });
        Assert.Equal(VideoCodec.H265, ((EncodeVideo)Plan(hdr, new()).Tracks[0].Plan!).Codec);
        Assert.Equal(PlanNote.HdrToSdr, Plan(hdr, new() { VideoCodec = VideoCodec.H264 }).Tracks[0].Note);
    }

    [Fact]
    public void Burning_encodes_video_and_takes_one_subtitle()
    {
        var two = Info(Hevc, Ass, Ass with { Index = 4, Codec = "subrip" });
        var plan = Plan(two, new() { Subtitles = SubtitleHandling.Burn });

        Assert.Equal([TrackDecision.Encode, TrackDecision.Burn, TrackDecision.Drop], Decisions(plan));
        Assert.Equal(3, ((EncodeVideo)plan.Tracks[0].Plan!).BurnedSubtitle);
        Assert.Equal(PlanNote.OnlyOneBurned, plan.Tracks[2].Note);

        var second = new ConversionPlanner(BothCards).Plan(two, new(), new Dictionary<int, TrackChoice> { [4] = new(Action: TrackAction.Burn) });
        Assert.Equal([TrackDecision.Encode, TrackDecision.Encode, TrackDecision.Burn], Decisions(second));
    }

    [Fact]
    public void Side_files_are_named_after_the_result()
    {
        var info = Info(Hevc, Ass with { Language = "rus" }, Ass with { Index = 4, Language = "rus" }, Ass with { Index = 5 });
        var plan = Plan(info, new() { Subtitles = SubtitleHandling.SideFile });
        Assert.Equal(["Фильм.rus.srt", "Фильм.rus.2.srt", "Фильм.srt"], plan.SubtitleFilesFor("Фильм.mp4").Select(f => f.Path));
    }

    [Fact]
    public void Files_are_spread_between_cards()
    {
        var planner = new ConversionPlanner(BothCards);
        var settings = new ConversionSettings { VideoCodec = VideoCodec.H264 };
        Assert.Equal(
            [VideoDevice.Nvidia, VideoDevice.Amd, VideoDevice.Nvidia],
            Enumerable.Range(0, 3).Select(turn => planner.Plan(Series, settings, turn: turn).Device!.Value));
        Assert.Equal(Cards, planner.Plan(Series, settings).Devices);
        Assert.Equal([VideoDevice.Amd], new ConversionPlanner(BothCards, VideoDevice.Amd).Plan(Series, settings).Devices);
        Assert.Equal([VideoDevice.Cpu], new ConversionPlanner(BothCards.Only(_ => false)).Plan(Series, settings).Devices);
    }

    [Fact]
    public void Estimate_learns_from_real_speed()
    {
        var measured = new Dictionary<string, double>();
        var estimator = new ConversionEstimator(measured);
        var info = Info(Hevc with { FrameRate = 25 }) with { Duration = TimeSpan.FromSeconds(100) };
        var plan = Plan(info, new() { VideoKbps = 3000 });

        var before = estimator.Estimate(plan);
        Assert.Equal((3000, 37_500_000), (before.VideoKbps, before.Size));
        estimator.Learn((EncodeVideo)plan.Tracks[0].Plan!, info.Tracks[0], 100);
        Assert.Equal(25, estimator.Estimate(plan).Time.TotalSeconds, 1.0);
    }

    [Fact]
    public void Presets_survive_saving()
    {
        var folder = Directory.CreateTempSubdirectory("umc");
        try
        {
            var path = Path.Combine(folder.FullName, "настройки", "presets.json");
            var store = new PresetStore(path);
            Assert.Empty(store.Load());

            var preset = new Preset("Для «Тумана»", BuiltInPresets.Web with { VideoKbps = 4500 });
            store.Save(preset);
            store.Save(new Preset("Второй", new()));
            store.Save(preset);
            Assert.Equal(["Второй", preset.Name], store.Load().Select(p => p.Name));
            Assert.Equal(preset, store.Load()[1]);

            store.Delete("Второй");
            Assert.Single(store.Load());

            File.WriteAllText(path, "{ испорчено");
            Assert.Empty(store.Load());
            Assert.True(File.Exists(path + ".bad"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static MediaInfo Info(params MediaTrack[] tracks) =>
        new() { Path = "a", Format = "x", Size = 1, Tracks = tracks };

    private static ConversionPlan Plan(MediaInfo info, ConversionSettings settings) =>
        new ConversionPlanner(BothCards).Plan(info, settings);

    private static IEnumerable<TrackDecision> Decisions(ConversionPlan plan) => plan.Tracks.Select(t => t.Decision);
}
