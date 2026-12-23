// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using SkiaSharp;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Субтитры из видео в редактор и обратно.</summary>
public class SubtitleTracksTests(SampleMedia samples)
{
    private static readonly SubtitleContent Russian = new(SubtitleKind.SubRip,
    [
        new(TimeSpan.FromSeconds(0.2), TimeSpan.FromSeconds(1.5), "Туман сегодня не рассеется."),
        new(TimeSpan.FromSeconds(1.6), TimeSpan.FromSeconds(1.9), "Значит, <i>пойдём</i> по реке: 100 %, 'так'."),
    ]);

    // Свой шрифт «UMC Blocks» с единственной буквой.
    private const string Blocks =
        "AAEAAAAKAIAAAwAgT1MvMkUhRo0AAAEoAAAAYGNtYXAADACUAAABkAAAADRnbHlmKBs1YAAAAcwAAAAYaGVhZGL+RGQAAACsAAAANmhoZWEHbg"
        + "OGAAAA5AAAACRobXR4A+gAAAAAAYgAAAAGbG9jYQAMAAAAAAHEAAAABm1heHAABAAGAAABCAAAACBuYW1lBVkZsAAAAeQAAAB4cG9zdAADAAAA"
        + "AAJcAAAAIAABAAAAAQAA44bgd18PPPUAAwPoAAAAAAAAAAAAAAAAAAAAAAAAAAAD6AOEAAAAAwACAAAAAAAAAAEAAAOE/5wAAAPoAAAAAAPoAA"
        + "EAAAAAAAAAAAAAAAAAAAABAAEAAAACAAQAAQAAAAAAAgAAAAAAAAAAAAAAAAAAAAAAAwPoAZAABQAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAPz8/PwAAAEEAQQOE/5wAAAOEAGQAAAAAAAAAAAAAAAAAAAAgAAAD6AAAAAAAAAAAAAIAAAADAAAAFA"
        + "ADAAEAAAAUAAQAIAAAAAQABAABAAAAQf//AAAAQf///8AAAQAAAAAAAAAAAAwAAAABAAAAAAPoA4QAAwAAMREhEQPoA4T8fAAAAAUAQgADAAEE"
        + "CQABABQAAAADAAEECQACAA4AFAADAAEECQADAAIAIgADAAEECQAEABQAAAADAAEECQAGABIAJABVAE0AQwAgAEIAbABvAGMAawBzAFIAZQBnAH"
        + "UAbABhAHIAVQBVAE0AQwBCAGwAbwBjAGsAcwADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Container.Mkv, "Фильм.mkv")]
    [InlineData(Container.Mp4, "Фильм, часть 1's.mp4")]
    [InlineData(Container.Mov, "a.mov")]
    [InlineData(Container.WebM, "a.webm")]
    public async Task Adds_a_track_and_reads_it_back(Container container, string name)
    {
        var tools = samples.RequireTools();
        var reader = new MediaReader(tools);
        var media = await MakeAsync(container, name);
        var before = media.Tracks.Count;

        var plan = SubtitleEmbedding.AsTrack(media, Russian, "Мои.srt", "rus", isDefault: true);
        Assert.Equal(container, plan.Container);
        Assert.All(plan.Tracks.SkipLast(1), t => Assert.Equal(TrackDecision.Copy, t.Decision));
        var output = Path.Combine(samples.NewFolder(), "готово" + ContainerRules.Extension(container));
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);

        var result = await reader.ReadAsync(output, Token);
        Assert.Equal(before + 1, result.Tracks.Count);
        Assert.Equal(media.Tracks.Select(t => (t.Codec, t.Language)), result.Tracks.SkipLast(1).Select(t => (t.Codec, t.Language)));
        Assert.Equal(["rus"], result.Tracks.Where(t => t.Kind == TrackKind.Subtitle && t.IsDefault).Select(t => t.Language));
        Assert.Equal([output], Directory.GetFiles(Path.GetDirectoryName(output)!));

        var content = await new SubtitleExtractor(tools).ExtractAsync(result, result.Tracks[^1], cancellationToken: Token);
        Assert.Equal(Russian.Lines.Select(l => (l.PlainText, l.Start, l.End)), content.Lines.Select(l => (l.PlainText, l.Start, l.End)));
        Assert.Contains("<i>пойдём</i>", content.Lines[1].Text);
    }

    [Fact]
    public async Task Keeps_flags_of_other_tracks()
    {
        var tools = samples.RequireTools();
        var media = await MakeAsync(Container.Mkv, "a.mkv");
        foreach (var isDefault in new[] { false, true })
        {
            var plan = SubtitleEmbedding.AsTrack(media, Russian, "a.srt", null, isDefault);
            var output = Path.Combine(samples.NewFolder(), "b.mkv");
            await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
            var result = (await new MediaReader(tools).ReadAsync(output, Token)).Tracks.Where(t => t.Kind == TrackKind.Subtitle).ToList();
            Assert.Equal([!isDefault, false, isDefault], result.Select(t => t.IsDefault));
            Assert.Equal([false, true, false], result.Select(t => t.IsForced));
            Assert.Null(result[2].Language);
        }
    }

    [Fact]
    public async Task Keeps_styles_in_mkv_and_drops_them_in_mp4()
    {
        var tools = samples.RequireTools();
        var ass = Path.Combine(samples.NewFolder(), "a.ass");
        await File.WriteAllTextAsync(ass, """
            [Script Info]
            ScriptType: v4.00+

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Знак,Arial,33,&H0000FFFF,&H0000FFFF,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,1,1,8,10,10,10,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.20,0:00:01.50,Знак,,0,0,0,,{\pos(20,20)}Туман
            """, Token);
        var content = SubtitleFiles.Read(ass).Content;
        var extractor = new SubtitleExtractor(tools);
        var reader = new MediaReader(tools);
        foreach (var container in new[] { Container.Mkv, Container.Mp4 })
        {
            var plan = SubtitleEmbedding.AsTrack(await MakeAsync(container, "a" + ContainerRules.Extension(container)), content, "a.ass", "rus", true);
            var output = Path.Combine(samples.NewFolder(), "b" + ContainerRules.Extension(container));
            await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
            var media = await reader.ReadAsync(output, Token);
            var back = await extractor.ExtractAsync(media, media.Tracks[^1], cancellationToken: Token);
            var isMkv = container == Container.Mkv;
            Assert.Equal(isMkv ? SubtitleKind.Ass : SubtitleKind.SubRip, back.Kind);
            Assert.Equal(isMkv, back.ToText("a").Contains("Style: Знак,Arial,33", StringComparison.Ordinal));
            Assert.Equal("Туман", back.Lines[0].PlainText);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Burns_own_subtitles(bool isLarge)
    {
        var tools = samples.RequireTools();
        var media = await MakeAsync(Container.Mkv, "Фильм [1], 'проба'.mkv");
        var plan = SubtitleEmbedding.Burned(
            media, Russian, "a.srt", isLarge ? 40 : null, new ConversionPlanner(EncoderSupport.CpuOnly), device: null);
        Assert.Equal(Container.Mp4, plan.Container);
        var output = Path.Combine(samples.NewFolder(), "Готово, 'раз'; [2].mp4");
        await new MediaConverter(tools).RunAsync(plan.ToJob(output), cancellationToken: Token);
        Assert.Equal([output], Directory.GetFiles(Path.GetDirectoryName(output)!));

        var result = await new MediaReader(tools).ReadAsync(output, Token);
        Assert.Equal(media.Tracks.Count, result.Tracks.Count);
        using var frame = SKBitmap.Decode(await new FrameGrabber(tools).GrabAsync(result, TimeSpan.FromSeconds(1), 640, Token));
        var bright = Enumerable.Range(0, frame.Height).Count(y =>
            Enumerable.Range(0, frame.Width).Any(x => frame.GetPixel(x, y) is { Red: > 200, Green: > 200, Blue: > 200 }));
        Assert.InRange(bright, isLarge ? 25 : 8, isLarge ? 80 : 24);
    }

    [Fact]
    public async Task Keeps_the_cover_and_fonts_in_mkv()
    {
        var tools = samples.RequireTools();
        var reader = new MediaReader(tools);
        var media = await MakeAsync(Container.Mkv, "a.mkv");
        var folder = samples.NewFolder();
        var picture = Path.Combine(folder, "c.png");
        var font = Path.Combine(folder, "f.ttf");
        var source = Path.Combine(folder, "100%d, 'шрифт'.mkv");
        await File.WriteAllBytesAsync(font, Convert.FromBase64String(Blocks), Token);
        await RunAsync("-f", "lavfi", "-i", "color=red:s=64x64", "-frames:v", "1", picture);
        await RunAsync(
            "-i", media.Path, "-map", "0", "-c", "copy",
            "-attach", picture, "-metadata:s:4", "mimetype=image/png", "-metadata:s:4", "filename=cover.png",
            "-attach", font, "-metadata:s:5", "mimetype=application/x-truetype-font", "-metadata:s:5", "filename=../f.ttf", source);
        media = await reader.ReadAsync(source, Token);
        Assert.Equal((TrackKind.Cover, TrackKind.Attachment), (media.Tracks[4].Kind, media.Tracks[5].Kind));

        var output = Path.Combine(samples.NewFolder(), "50%d.mkv");
        await new MediaConverter(tools).RunAsync(
            SubtitleEmbedding.AsTrack(media, Russian, "a.srt", "rus", true).ToJob(output), cancellationToken: Token);
        var kinds = (await reader.ReadAsync(output, Token)).Tracks.Select(t => t.Kind).ToList();
        Assert.Equal((1, 3, 1, 1), (
            kinds.Count(k => k == TrackKind.Video),
            kinds.Count(k => k == TrackKind.Subtitle),
            kinds.Count(k => k == TrackKind.Cover),
            kinds.Count(k => k == TrackKind.Attachment)));
        Assert.Equal([output], Directory.GetFileSystemEntries(Path.GetDirectoryName(output)!));

        // «A» в шрифте из видео — сплошной квадрат. В любом другом шрифте белого было бы намного меньше.
        var ass = Path.Combine(folder, "a.ass");
        await File.WriteAllTextAsync(ass, """
            [Script Info]
            ScriptType: v4.00+
            PlayResX: 640
            PlayResY: 360

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, Outline, Shadow, Alignment
            Style: Default,UMC Blocks,100,&H00FFFFFF,0,0,5

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.00,0:00:02.00,Default,,0,0,0,,AAAA
            """, Token);
        var burned = SubtitleEmbedding.Burned(
            media, SubtitleFiles.Read(ass).Content, "a.ass", null, new ConversionPlanner(EncoderSupport.CpuOnly), device: null);
        output = Path.Combine(samples.NewFolder(), "50%d, 'a'.mp4");
        await new MediaConverter(tools).RunAsync(burned.ToJob(output), cancellationToken: Token);
        Assert.Equal([output], Directory.GetFileSystemEntries(Path.GetDirectoryName(output)!));
        var result = await reader.ReadAsync(output, Token);
        using var frame = SKBitmap.Decode(await new FrameGrabber(tools).GrabAsync(result, TimeSpan.FromSeconds(1), 640, Token));
        Assert.InRange(frame.Pixels.Count(p => p.Green > 200), 30_000, 42_000);
    }

    [Fact]
    public async Task Goes_to_mkv_if_a_track_would_be_lost()
    {
        var media = await MakeAsync(Container.Mp4, "a.mp4");
        var odd = media with { Tracks = [.. media.Tracks.Select(t => t.Kind == TrackKind.Audio ? t with { Codec = "wmav2" } : t)] };
        Assert.Equal(Container.Mkv, SubtitleEmbedding.AsTrack(odd, Russian, "a.srt", null, true).Container);
        Assert.Equal(
            Container.Mkv,
            SubtitleEmbedding.AsTrack(media with { Path = "a.avi" }, Russian, "a.srt", null, true).Container);
    }

    [Fact]
    public async Task Explains_why_a_track_cannot_be_opened()
    {
        var tools = samples.RequireTools();
        var extractor = new SubtitleExtractor(tools);
        var media = await MakeAsync(Container.Mkv, "a.mkv");
        var track = media.Tracks.First(t => t.Kind == TrackKind.Subtitle);
        var error = await Assert.ThrowsAsync<SubtitleException>(
            () => extractor.ExtractAsync(media, track with { Codec = "hdmv_pgs_subtitle" }, cancellationToken: Token));
        Assert.Equal(SubtitleError.Pictures, error.Error);

        var gone = await Assert.ThrowsAsync<ConversionException>(
            () => extractor.ExtractAsync(media with { Path = media.Path + "x" }, track, cancellationToken: Token));
        Assert.Equal(ConversionError.InputNotFound, gone.Error);
    }

    [Fact]
    public void Detects_language()
    {
        Assert.Equal("rus", new SubtitleContent(SubtitleKind.SubRip,
        [
            new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Я не знаю, что это было, но он уже здесь."),
            new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Ты видел, как они ушли? Нет, я только что пришёл."),
        ]).DetectLanguage());
        Assert.Null(new SubtitleContent(SubtitleKind.SubRip, []).DetectLanguage());
    }

    /// <summary>Две секунды видео со звуком и двумя дорожками субтитров: по умолчанию и «форсированной».</summary>
    private async Task<MediaInfo> MakeAsync(Container container, string name)
    {
        var tools = samples.RequireTools();
        var path = Path.Combine(samples.NewFolder(), name);
        var text = Path.Combine(samples.NewFolder(), "a.srt");
        await File.WriteAllTextAsync(text, "1\n00:00:00,100 --> 00:00:00,150\nOld line\n", Token);
        var (video, audio, subtitles) = container switch
        {
            Container.WebM => ("libvpx-vp9", "libopus", "webvtt"),
            Container.Mkv => ("libx264", "aac", "srt"),
            _ => ("libx264", "aac", "mov_text"),
        };
        await RunAsync(
            "-f", "lavfi", "-i", "color=c=0x203040:s=640x360:r=25:d=2", "-f", "lavfi", "-i", "sine=d=2",
            "-i", text, "-i", text, "-map", "0", "-map", "1", "-map", "2", "-map", "3",
            "-c:v", video, "-c:a", audio, "-c:s", subtitles, "-ac", "2",
            "-metadata:s:2", "language=eng", "-metadata:s:3", "language=fre",
            "-disposition:2", "default", "-disposition:3", "forced", path);
        return await new MediaReader(tools).ReadAsync(path, Token);
    }

    /// <param name="args">Последним идёт путь результата.</param>
    private async Task RunAsync(params string[] args)
    {
        var result = await ExternalProcess.RunAsync(
            samples.RequireTools().Ffmpeg, ["-v", "error", .. args.SkipLast(1), "file:" + args[^1]], _ => { }, Token);
        Assert.True(result.ExitCode == 0, result.Log);
    }
}
