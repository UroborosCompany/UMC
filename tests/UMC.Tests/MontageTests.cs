// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using UMC.Core.Playback;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Ролики, в которых яркость кадра равна его номеру: по готовому файлу видно, какие кадры в него попали.</summary>
public sealed class NumberedClips : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("UMC монтаж ").FullName;
    private readonly FfmpegTools? _tools = FfmpegTools.Find();

    public NumberedClips()
    {
        if (_tools is null)
        {
            return;
        }

        var text = PathOf("t.srt");
        File.WriteAllText(text, "1\n00:00:00,500 --> 00:00:01,000\nПервая\n\n2\n00:00:03,000 --> 00:00:05,000\nВторая\n\n3\n00:00:06,000 --> 00:00:07,000\nТретья\n");
        First = Make("Первый 'день'.mkv", "320x240", 25, 200, 0, 440, ["-i", text, "-map", "0", "-map", "1", "-map", "2"], X264(50));
        Second = Make("Второй.mkv", "320x240", 25, 200, 20, 880, ["-i", text, "-map", "0", "-map", "1", "-map", "2"], X264(50));
        Hevc = Make("Другой.mp4", "480x240", 30, 200, 0, 660, [], ["-c:v", "libx265", "-preset", "ultrafast", "-qp", "8", "-bf", "3", "-x265-params", "keyint=30:open-gop=1:log-level=error"]);
        Dense = Make("Частый.ts", "320x240", 25, 100, 0, 440, [], X264(10));
        Dense4 = Make("Частый.mp4", "320x240", 25, 100, 0, 440, [], X264(10));
        Silent = Make("Немой.mp4", "240x320", 25, 100, 0, null, [], X264(25));
        Logo = PathOf("знак.png");
        Run("-f", "lavfi", "-i", "color=white:s=64x32", "-frames:v", "1", Logo);

        static string[] X264(int gop) => ["-c:v", "libx264", "-preset", "veryfast", "-qp", "8", "-bf", "2", "-g", $"{gop}", "-sc_threshold", "0"];
    }

    /// <summary>25 кадров в секунду, 8 секунд, ключевые кадры каждые 2 секунды, субтитры.</summary>
    public string First { get; } = "";

    /// <summary>Такой же, но яркость на 20 больше.</summary>
    public string Second { get; } = "";

    /// <summary>H.265 с открытыми группами, 30 кадров в секунду, другой размер.</summary>
    public string Hevc { get; } = "";

    /// <summary>TS, ключевые кадры каждые 0,4 секунды.</summary>
    public string Dense { get; } = "";
    public string Dense4 { get; } = "";

    /// <summary>Вертикальный, без звука.</summary>
    public string Silent { get; } = "";
    public string Logo { get; } = "";

    public FfmpegTools Tools
    {
        get
        {
            Assert.SkipWhen(_tools is null && Environment.GetEnvironmentVariable("CI") is null, "FFmpeg не найден.");
            Assert.NotNull(_tools);
            return _tools;
        }
    }

    public string NewFolder() => Directory.CreateDirectory(PathOf(Guid.NewGuid().ToString("N")[..8])).FullName;
    public void Dispose() => SampleMedia.Delete(_folder);

    /// <summary>Яркость каждого кадра, то есть их номера.</summary>
    public int[] Frames(string file)
    {
        using var process = Process.Start(new ProcessStartInfo(Tools.Ffmpeg,
            ["-v", "error", "-i", file, "-map", "0:v:0", "-fps_mode", "passthrough", "-vf", "extractplanes=y,crop=16:16,scale=1:1", "-f", "rawvideo", "-"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        using var bytes = new MemoryStream();
        var errors = process.StandardError.ReadToEndAsync();
        process.StandardOutput.BaseStream.CopyTo(bytes);
        process.WaitForExit();
        Assert.Equal("", errors.Result);
        return [.. bytes.ToArray().Select(b => b - 16)];
    }

    /// <summary>Сколько секунд занимает дорожка на самом деле.</summary>
    public double Length(string file, string stream)
    {
        using var process = Process.Start(new ProcessStartInfo(Tools.Ffprobe,
            ["-v", "error", "-select_streams", stream, "-show_entries", "packet=pts_time,duration_time", "-of", "csv=p=0", file])
        {
            RedirectStandardOutput = true,
        })!;
        var packets = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(',')).Where(p => p[0] != "N/A")
            .Select(p => (Start: Parse(p[0]), Length: p.Length > 1 && p[1] != "N/A" ? Parse(p[1]) : 0)).ToList();
        return packets.Max(p => p.Start + p.Length) - packets.Min(p => p.Start);

        static double Parse(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    }

    private string Make(string name, string size, int rate, int count, int first, int? tone, string[] extra, string[] codec)
    {
        var path = PathOf(name);
        var seconds = (count / (double)rate).ToString(CultureInfo.InvariantCulture);
        string[] sound = tone is null ? [] : ["-f", "lavfi", "-i", $"sine={tone}:r=48000:d={seconds}"];
        Run(["-f", "lavfi", "-i", $"color=black:s={size}:r={rate}:d={seconds},format=yuv420p,geq=lum='16+{first}+N':cb=128:cr=128", .. sound, .. extra, .. codec, "-c:a", "aac", "-c:s", "srt", path]);
        return path;
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    public void Run(params string[] arguments)
    {
        using var process = Process.Start(_tools!.Ffmpeg, ["-v", "error", "-nostdin", "-y", .. arguments]);
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}

public class MontageTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private static readonly MontagePlanner Planner = new(EncoderSupport.CpuOnly);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finds_key_frames()
    {
        foreach (var (file, step) in ((string, double)[])[(clips.First, 2), (clips.Hevc, 1), (clips.Dense, 0.4)])
        {
            var media = await ReadAsync(file);
            var reader = new KeyframeReader(clips.Tools);
            var all = new Keyframes();
            await reader.ReadAsync(media, all, Token);

            var found = all.Between(0, 3.9);
            Assert.Equal(Enumerable.Range(0, (int)Math.Ceiling(3.9 / step)).Select(i => i * step), found, (a, b) => Math.Abs(a - b) < 0.03);
            Assert.Equal(double.PositiveInfinity, all.ReadUntil);
            Assert.Equal(2, (await reader.BeforeAsync(media, S(2.2), Token)).TotalSeconds, 0.03);
            Assert.Equal(step, (await reader.BeforeAsync(media, S(step + 0.03), Token)).TotalSeconds, 0.03);
        }
    }

    [Fact]
    public async Task Says_why_pieces_cannot_be_copied()
    {
        var first = Clip(await ReadAsync(clips.First), 0, 4);
        var second = Clip(await ReadAsync(clips.Second), 0, 4);
        var hevc = Clip(await ReadAsync(clips.Hevc), 0, 4);
        var silent = Clip(await ReadAsync(clips.Silent), 0, 3);
        var settings = new MontageSettings();

        Assert.Equal(ExactReason.None, Why(settings, first, first with { Start = S(5), End = S(6) }, second));
        Assert.Equal(ExactReason.Wanted, Why(settings with { IsExact = true }, first));
        Assert.Equal(ExactReason.Codec, Why(settings, first, hevc));
        Assert.Equal(ExactReason.FrameSize, Why(settings, first, silent));
        Assert.Equal(ExactReason.Effects, Why(settings, first with { Speed = 2 }));
        Assert.Equal(ExactReason.Effects, Why(settings, first with { Effects = new ClipEffects { Volume = 50 } }));
        Assert.Equal(ExactReason.Effects, Why(settings, first with { Transition = TransitionKind.Fade }, second));
        Assert.Equal(ExactReason.None, Why(settings, first with { Transition = TransitionKind.Fade }));
        Assert.Equal(ExactReason.Container, Why(settings with { Container = Container.WebM }, first));

        static ExactReason Why(MontageSettings settings, params MontageClip[] pieces) => Planner.WhyExact(new Montage(pieces), settings);
    }

    [Fact]
    public async Task Reads_what_joining_depends_on()
    {
        var first = (await ReadAsync(clips.First)).Tracks[0];
        var second = (await ReadAsync(clips.Second)).Tracks[0];
        var hevc = (await ReadAsync(clips.Hevc)).Tracks[0];

        Assert.Equal(2, first.ReorderedFrames);
        Assert.Equal(0, first.Turn);
        Assert.False(string.IsNullOrEmpty(first.SetupHash));
        Assert.Equal(first.SetupHash, second.SetupHash);
        Assert.NotEqual(first.SetupHash, hevc.SetupHash);
        Assert.True((await ReadAsync(clips.Dense)).StartTime > TimeSpan.Zero);
    }

    /// <summary>Картинки-субтитры есть только в одном куске: их пропускаем, а текст после них не должен перепутаться.</summary>
    [Fact]
    public async Task Skipped_picture_subtitles_do_not_shift_the_text()
    {
        var folder = clips.NewFolder();
        // Пустая картинка Blu-ray на второй секунде: её только копируют, поэтому рисовать в ней ничего не нужно.
        var pictures = Path.Combine(folder, "п.sup");
        File.WriteAllBytes(pictures, [.. Segment(0x16, [7, 128, 4, 56, 16, 0, 0, 128, 0, 0, 0]), .. Segment(0x80, [])]);
        var withPictures = Path.Combine(folder, "С картинками.mkv");
        clips.Run("-i", clips.First, "-i", pictures, "-map", "0:v", "-map", "0:a", "-map", "1:s", "-map", "0:s", "-c", "copy", withPictures);
        var text = Path.Combine(folder, "Два текста.mkv");
        clips.Run("-i", clips.Second, "-map", "0:v", "-map", "0:a", "-map", "0:s", "-map", "0:s", "-c", "copy", text);
        var pieces = new[] { Clip(await ReadAsync(withPictures), 2, 4), Clip(await ReadAsync(text), 2, 4) };

        foreach (var isExact in new[] { false, true })
        {
            var (_, output) = await RunAsync(new Montage(pieces), new MontageSettings { Container = Container.Mkv, IsExact = isExact });
            var info = await ReadAsync(output);
            var track = Assert.Single(info.Tracks, t => t.Kind == TrackKind.Subtitle);
            var lines = (await new SubtitleExtractor(clips.Tools).ExtractAsync(info, track, null, Token)).Lines;
            Assert.Equal(["Вторая", "Вторая"], lines.Select(l => l.PlainText));
        }

        // Время в единицах 1/90000 с.
        static byte[] Segment(byte kind, byte[] data) => [(byte)'P', (byte)'G', 0, 2, 191, 32, 0, 0, 0, 0, kind, 0, (byte)data.Length, .. data];
    }

    [Theory]
    [InlineData("First", 4.5, 6.5, 100, Container.Mp4)]
    [InlineData("First", 4.5, 6.5, 100, Container.Mkv)]
    [InlineData("First", 0, 1.2, 0, Container.Mp4)]
    [InlineData("First", 6, 8, 150, Container.Mp4)]
    [InlineData("Hevc", 2.1, 4, 60, Container.Mp4)]
    [InlineData("Hevc", 2.1, 4, 60, Container.Mkv)]
    [InlineData("Dense", 0.5, 2, 10, Container.Mp4)]
    [InlineData("Dense", 0.5, 2, 10, Container.Mkv)]
    [InlineData("Dense4", 0.5, 2, 10, Container.Mp4)]
    [InlineData("Dense4", 3.3, 4, 80, Container.Mkv)]
    public async Task Copies_a_piece_from_the_key_frame(string name, double start, double end, int firstFrame, Container container)
    {
        var media = await ReadAsync((string)typeof(NumberedClips).GetProperty(name)!.GetValue(clips)!);
        var rate = media.Tracks[0].FrameRate!.Value;
        var montage = new Montage([Clip(media, start, end)]);

        var (_, output) = await RunAsync(montage, new MontageSettings { Container = container });

        var frames = clips.Frames(output);
        var count = (int)Math.Round((end * rate) - firstFrame);
        // Кадры хранятся не по порядку показа, поэтому в конце может быть пара лишних.
        Assert.InRange(frames.Length, count, count + 4);
        AssertFrames(Enumerable.Range(firstFrame, count), frames[..count]);
        Assert.Equal(frames.Length / rate, clips.Length(output, "a:0"), 0.12);
    }

    [Theory]
    [InlineData(Container.Mp4)]
    [InlineData(Container.Mkv)]
    public async Task Joins_pieces_of_different_files_without_losses(Container container)
    {
        var first = await ReadAsync(clips.First);
        var second = await ReadAsync(clips.Second);
        var montage = new Montage([Clip(first, 2, 4), Clip(second, 4, 6), Clip(first, 6, 8)]);

        var (result, output) = await RunAsync(montage, new MontageSettings { Container = container });

        Assert.False(result.IsSourceDamaged, result.Log);
        Assert.False(result.IsShorterThanSource);
        int[] expected = [.. Enumerable.Range(50, 50), .. Enumerable.Range(120, 50), .. Enumerable.Range(150, 50)];
        AssertFrames(expected, clips.Frames(output));

        // Субтитры второго куска: «Вторая» шла с 3-й по 5-ю секунду.
        var info = await ReadAsync(output);
        var lines = (await new SubtitleExtractor(clips.Tools).ExtractAsync(info, info.Tracks.Single(t => t.Kind == TrackKind.Subtitle), null, Token)).Lines;
        Assert.Equal(["Вторая", "Вторая", "Третья"], lines.Select(l => l.PlainText));
        Assert.Equal(1, lines[0].Start.TotalSeconds, 0.1);
        Assert.Equal(2, lines[0].End.TotalSeconds, 0.1);
        Assert.Equal(2, lines[1].Start.TotalSeconds, 0.1);
        Assert.Equal(3, lines[1].End.TotalSeconds, 0.1);
        Assert.Equal(4, lines[2].Start.TotalSeconds, 0.1);
    }

    [Theory]
    [InlineData(Container.Mp4)]
    [InlineData(Container.Mkv)]
    [InlineData(Container.WebM)]
    public async Task Exact_mode_takes_exactly_the_chosen_frames(Container container)
    {
        var first = await ReadAsync(clips.First);
        var montage = new Montage([Clip(first, 1.04, 2.2), Clip(await ReadAsync(clips.Second), 3.4, 4), Clip(first, 7, 8)]);

        var (result, output) = await RunAsync(montage, new MontageSettings { Container = container, IsExact = true, Quality = 14 });

        AssertFrames([.. Enumerable.Range(26, 29), .. Enumerable.Range(105, 15), .. Enumerable.Range(175, 25)], clips.Frames(output), container == Container.WebM ? 2 : 1);
        Assert.Equal(2.76, clips.Length(output, "a:0"), 0.05);
        Assert.False(result.IsShorterThanSource);
    }

    [Fact]
    public async Task Joins_different_files_in_the_format_of_the_first()
    {
        var montage = new Montage([Clip(await ReadAsync(clips.First), 1, 2), Clip(await ReadAsync(clips.Hevc), 2, 3), Clip(await ReadAsync(clips.Silent), 1, 2)]);

        var (_, output) = await RunAsync(montage, new MontageSettings());

        var info = await ReadAsync(output);
        Assert.Equal((320, 240, 25.0), (info.Tracks[0].Width!.Value, info.Tracks[0].Height!.Value, info.Tracks[0].FrameRate!.Value));
        Assert.Equal(75, clips.Frames(output).Length);
        Assert.Equal(3, clips.Length(output, "a:0"), 0.05);
    }

    [Fact]
    public async Task Transitions_overlap_pieces()
    {
        var first = await ReadAsync(clips.First);
        var montage = new Montage(
        [
            Clip(first, 0, 2) with { Transition = TransitionKind.Fade, TransitionLength = S(0.4) },
            Clip(first, 4, 6) with { Transition = TransitionKind.WipeLeft, TransitionLength = S(5) },
            Clip(first, 6, 7),
        ])
        {
            FadeIn = S(0.4), FadeOut = S(0.2),
        };
        // Второй переход длиннее, чем можно: он сокращён до половины третьего куска.
        Assert.Equal(S(4.1), montage.Length);

        var (_, output) = await RunAsync(montage, new MontageSettings());

        var frames = clips.Frames(output);
        Assert.Equal(103, frames.Length, 1.0);
        Assert.Equal(0, frames[0], 2.0);
        AssertFrames(Enumerable.Range(10, 30), frames[10..40]);
        // Середина перехода от кадров 40–49 к кадрам 100–109.
        Assert.InRange(frames[45], 60, 95);
        AssertFrames(Enumerable.Range(110, 28), frames[50..78]);
        Assert.Equal(0, frames[^1], 40.0);
        Assert.Equal(4.1, clips.Length(output, "a:0"), 0.06);
    }

    [Fact]
    public async Task All_transitions_work()
    {
        var media = await ReadAsync(clips.Dense4);
        var kinds = Enum.GetValues<TransitionKind>();
        var montage = new Montage([.. kinds.Select(k => Clip(media, 1, 1.4) with { Transition = k, TransitionLength = S(0.2) })]);

        var (_, output) = await RunAsync(montage, new MontageSettings());

        Assert.Equal((kinds.Length * 10) - ((kinds.Length - 2) * 5), clips.Frames(output).Length, 2.0);
    }

    [Fact]
    public async Task All_effects_work()
    {
        var media = await ReadAsync(clips.Dense4);
        var montage = new Montage(
        [
            .. Enum.GetValues<PictureStyle>().Select(s => Clip(media, 1, 1.4) with { Effects = new ClipEffects { Style = s } }),
            Clip(media, 1, 1.4) with { Effects = new ClipEffects { Turn = 90, Mirror = true, Zoom = 150, Brightness = 30, Contrast = -20, Saturation = 40, Sharpness = 50, Denoise = 50, Volume = 0 } },
            Clip(media, 1, 1.4) with { Effects = new ClipEffects { Turn = 270, Volume = 200, Caption = new MontageCaption("Привет: 'мир', [100%]; {a}\\N\nвторая") } },
            Clip(media, 1, 1.4) with { Effects = new ClipEffects { Turn = 180 } },
        ])
        {
            Watermark = new Watermark(clips.Logo), EvenLoudness = true,
        };

        foreach (var fit in Enum.GetValues<FrameFit>())
        {
            var (result, output) = await RunAsync(montage with { Fit = fit }, new MontageSettings());
            Assert.Equal(montage.Clips.Count * 10, clips.Frames(output).Length);
            Assert.DoesNotContain("Parsed_", result.Log);
            Assert.False(result.IsSourceDamaged, result.Log);
        }
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Changes_speed_of_picture_and_sound(double speed)
    {
        var montage = new Montage([Clip(await ReadAsync(clips.First), 2, 4) with { Speed = speed }]);

        var (_, output) = await RunAsync(montage, new MontageSettings { Quality = 14 });

        var frames = clips.Frames(output);
        Assert.Equal((int)Math.Round(50 / speed), frames.Length, 1.0);
        AssertFrames(Enumerable.Range(0, frames.Length).Select(i => 50 + (int)(i * speed)), frames, 2);
        Assert.Equal(2 / speed, clips.Length(output, "a:0"), 0.06);
    }

    /// <summary>Просмотр должен показать то же, что окажется в файле.</summary>
    [Fact]
    public async Task Preview_shows_the_same_frames()
    {
        var montage = new Montage(
        [
            Clip(await ReadAsync(clips.First), 1, 2),
            Clip(await ReadAsync(clips.Second), 3, 4) with { Transition = TransitionKind.Fade, TransitionLength = S(0.4) },
            Clip(await ReadAsync(clips.First), 6, 7),
        ]);
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(160, 120);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), S(0.5));

        Assert.Equal(37, await FrameAsync(), 1.5);
        Assert.Equal((160, 120), (player.Frame!.Width, player.Frame.Height));

        foreach (var (position, frame) in ((double, int)[])[(0.96, 49), (1, 95), (1.5, 107), (2.04, 161), (2.56, 174)])
        {
            player.Seek(S(position));
            Assert.Equal(frame, await FrameAsync(), 1.5);
        }

        // Через границы кусков видео идёт без остановки.
        player.Seek(S(0.8));
        player.Play();
        List<double> seen = [];
        while (player.IsPlaying)
        {
            if (player.Tick())
            {
                seen.Add(Number(player.Frame!));
            }

            await Task.Delay(5, Token);
        }

        // На загруженной машине часть кадров пропускается, в том числе последние: важно,
        // что показ не встал на стыке и дошёл до конца ролика. Поэтому нижняя граница низкая:
        // на медленном сборочном компьютере успевает пройти всего несколько кадров.
        Assert.InRange(seen.Count, 1, 47);
        // Стык первых двух кусков – кадр 95: показ должен уйти дальше него. До самого конца
        // ролика дело может не дойти: на загруженной машине показ обрывается раньше.
        Assert.True(seen[^1] > 100, $"Показ оборвался на кадре {seen[^1]:0}");
        Assert.False(player.IsPlaying);

        async Task<double> FrameAsync()
        {
            while (player.IsBusy)
            {
                player.Tick();
                await Task.Delay(5, Token);
            }

            return Number(player.Frame!);
        }

        // Из яркости экрана обратно в номер кадра.
        static double Number(VideoFrame frame) => frame.Pixels[0] * 219 / 255.0;
    }

    [Fact]
    public async Task Previews_show_every_transition_and_style()
    {
        var first = Clip(await ReadAsync(clips.First), 0, 4);
        var upright = Clip(await ReadAsync(clips.Silent), 0, 3);
        var montage = new Montage([first with { Speed = 2 }, upright]) { Fit = FrameFit.Blur };
        var format = MontageFormat.Of(montage, new MontageSettings());
        var previews = new MontagePreviews(clips.Tools);

        var transitions = await previews.TransitionsAsync(montage, format, 0, Token);
        Assert.NotNull(transitions);
        Assert.Equal(MontagePreviews.Rate, transitions.Frames.Count);
        Assert.Equal(Enum.GetValues<TransitionKind>().Length, transitions.Count);
        var middle = Tiles(transitions, 6);
        // Кадры ровные, без рисунка, поэтому сдвиг, накрытие и шторка в одну сторону на них неотличимы.
        Assert.InRange(middle.Select(Convert.ToHexString).Distinct().Count(), middle.Count - 3, middle.Count);

        var styled = montage with { Clips = [first with { Effects = new ClipEffects { Brightness = 40, Caption = new MontageCaption("Нет") } }] };
        var styles = await previews.StylesAsync(styled, format, 0, S(2), Token);
        Assert.NotNull(styles);
        Assert.Single(styles.Frames);
        Assert.Equal(Enum.GetValues<PictureStyle>().Length, styles.Count);
        // Кадр номер 50 плюс яркость: миниатюра учитывает остальные эффекты куска.
        var plain = await previews.StylesAsync(new Montage([first]), format, 0, S(2), Token);
        Assert.True(Middle(Tiles(styles, 0)[0]) > Middle(Tiles(plain!, 0)[0]) + 20);

        static int Middle(byte[] tile) => tile[((MontagePreviews.Height / 2 * MontagePreviews.Width) + (MontagePreviews.Width / 2)) * 4];
        static List<byte[]> Tiles(PreviewSheet sheet, int frame) => [.. sheet.Frames[frame].Chunk(MontagePreviews.Width * MontagePreviews.Height * 4)];
    }

    /// <summary>В сравнении левая половина такая же, как без эффектов, а правая – как с ними.</summary>
    [Fact]
    public async Task Comparison_keeps_the_left_half_untouched()
    {
        var clip = Clip(await ReadAsync(clips.First), 2, 4);
        var changed = clip with { Effects = new ClipEffects { Brightness = 50, Zoom = 150 } };
        var plain = await GrabAsync(clip, false);
        var after = await GrabAsync(changed, false);
        var both = await GrabAsync(changed, true);

        Assert.Equal(Level(plain, 0.25), Level(both, 0.25), 2.0);
        Assert.Equal(Level(after, 0.75), Level(both, 0.75), 2.0);
        Assert.True(Level(both, 0.75) > Level(both, 0.25) + 20);

        async Task<VideoFrame> GrabAsync(MontageClip piece, bool isCompared)
        {
            using var player = new MediaPlayer(clips.Tools, () => null);
            var montage = new Montage([piece]);
            player.SetViewSize(320, 240);
            player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), S(1), isCompared);
            while (player.IsBusy)
            {
                player.Tick();
                await Task.Delay(5, Token);
            }

            return Assert.IsType<VideoFrame>(player.Frame);
        }

        static double Level(VideoFrame frame, double x) => frame.Pixels[((frame.Height / 2 * frame.Width) + (int)(frame.Width * x)) * 4];
    }

    [Fact]
    public async Task Cancelling_leaves_no_files()
    {
        var folder = clips.NewFolder();
        var montage = new Montage([Clip(await ReadAsync(clips.First), 0, 8), Clip(await ReadAsync(clips.Second), 0, 8)]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var progress = new Seen(p =>
        {
            if (p.Fraction > 0.4)
            {
                stop.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MediaConverter(clips.Tools)
            .RunAsync(Planner.Plan(montage, new MontageSettings { IsExact = true }).ToJob(Path.Combine(folder, "a.mp4")), progress, null, stop.Token));

        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    private async Task<(ConversionResult Result, string Output)> RunAsync(Montage montage, MontageSettings settings)
    {
        var plan = Planner.Plan(montage, settings);
        Assert.Equal(Planner.WhyExact(montage, settings) == ExactReason.None, plan.IsMontageCopied);
        var folder = clips.NewFolder();
        var output = Path.Combine(folder, "Ролик" + settings.Container switch { Container.Mkv => ".mkv", Container.WebM => ".webm", _ => ".mp4" });
        List<double> fractions = [];
        ConversionResult result;
        try
        {
            result = await new MediaConverter(clips.Tools).RunAsync(plan.ToJob(output), new Seen(p => fractions.Add(p.Fraction!.Value)), null, Token);
        }
        catch (ConversionException e)
        {
            throw new InvalidOperationException(e.Log, e);
        }

        // Доли готовности идут по возрастанию. На загруженной машине две строки ffmpeg
        // приходят с соседних шагов в обратном порядке — один маленький шаг назад допускаем.
        for (var i = 1; i < fractions.Count; i++)
        {
            Assert.True(
                fractions[i] >= fractions[i - 1] - 0.02,
                $"Доля готовности уменьшилась: {fractions[i - 1]:0.###} → {fractions[i]:0.###}");
        }
        Assert.Equal(1, fractions[^1], 0.1);
        Assert.Equal([output], Directory.GetFiles(folder));
        return (result, output);
    }

    private static void AssertFrames(IEnumerable<int> expected, int[] actual, int tolerance = 1)
    {
        var wanted = expected.ToArray();
        Assert.True(
            wanted.Length == actual.Length && wanted.Zip(actual).All(p => Math.Abs(p.First - p.Second) <= tolerance),
            $"Ждали: {string.Join(' ', wanted)}\nЕсть:  {string.Join(' ', actual)}");
    }

    private Task<MediaInfo> ReadAsync(string file) => new MediaReader(clips.Tools).ReadAsync(file, Token);
    private static MontageClip Clip(MediaInfo media, double start, double end) => new(media, S(start), S(end));
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private sealed class Seen(Action<ConversionProgress> report) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value) => report(value);
    }
}
