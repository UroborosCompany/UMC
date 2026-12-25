// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using UMC.Core.Playback;
using Xunit;

namespace UMC.Tests;

/// <summary>Движение куска: точки во времени и вырезание зелёного фона.</summary>
public sealed class MotionTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private const int Width = 320;
    private const int Height = 240;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Points_change_the_value()
    {
        var plain = new MotionTrack { Start = 12 };
        Assert.False(plain.IsMoved);
        Assert.Equal(12, plain.At(3, MotionEase.Smooth));

        var track = plain.With(1, 0).With(2, 100);
        Assert.True(track.IsMoved);
        Assert.Equal(2, track.Points.Count);
        // До первой точки и после последней значение держится за ближнюю.
        Assert.Equal(0, track.At(0.2, MotionEase.Smooth));
        Assert.Equal(100, track.At(5, MotionEase.Smooth));
        // Между точками: равномерно, плавно и скачком.
        Assert.Equal(25, track.At(1.25, MotionEase.Even), 3);
        Assert.Equal(15.6, track.At(1.25, MotionEase.Smooth), 0.5);
        Assert.Equal(0, track.At(1.25, MotionEase.Hold));
        Assert.Equal(100, track.At(2.0, MotionEase.Hold));

        // Ближние точки и замена точки на том же месте.
        Assert.Equal(1, track.Previous(1.5));
        Assert.Equal(2, track.Next(1.5));
        Assert.Null(track.Previous(0.5));
        Assert.Null(track.Next(2.5));
        Assert.True(track.Has(1));
        Assert.False(track.Has(1.2));
        Assert.Equal([1.0, 1.5, 2.0], track.With(1.5, 50).Points.Select(p => p.At));
        Assert.Equal([2.0], track.Without(1).Points.Select(p => p.At));

        // Одинаковые точки – одинаковое движение, иначе правки не отличить от пустых.
        Assert.Equal(track, plain.With(1, 0).With(2, 100));
        Assert.NotEqual(track, track.With(2, 90));
        Assert.Equal(new ClipEffects { Motion = new Motion { X = track } }, new ClipEffects { Motion = new Motion { X = plain.With(1, 0).With(2, 100) } });
        Assert.True(new ClipEffects { Motion = new Motion { X = track } }.IsMotionChanged);
        Assert.False(ClipEffects.None.IsMotionChanged);
        Assert.False(new ClipEffects { Motion = new Motion { X = track } }.WithoutMotion().IsMotionChanged);
        Assert.True(new ClipEffects { Motion = new Motion { Size = new MotionTrack { Start = 40 } } }.IsMotionChanged);
    }

    [Fact]
    public void Moving_the_main_clip_makes_the_montage_layered()
    {
        var clip = new MontageClip(Fake("а"), TimeSpan.Zero, TimeSpan.FromSeconds(4));
        var montage = new Montage([clip]);
        Assert.False(montage.IsLayered);
        Assert.True((montage with { Clips = [clip with { Effects = new ClipEffects { Motion = Motion.None with { X = new MotionTrack().With(1, 20) } } }] }).IsLayered);
    }

    [Fact]
    public async Task Main_clip_slides_along_the_frame()
    {
        var first = await ReadAsync(clips.First);
        var motion = new Motion { Ease = MotionEase.Even, X = new MotionTrack().With(0, 0).With(2, 60) };
        var montage = new Montage([Clip(first, 4, 6) with { Effects = new ClipEffects { Motion = motion } }]);
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(Width, Height);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), TimeSpan.Zero);
        await FrameAsync(player);

        // Слева от картинки появляется чёрная полоса: кусок уехал вправо.
        var (early, late) = (await LevelAsync(0.2, 0.15), await LevelAsync(1.8, 0.15));
        Assert.True(early > 40, $"В начале кусок стоит на месте: {early}");
        Assert.True(late < 5, $"К концу картинка уехала вправо: {late}");
        Assert.True(await LevelAsync(1.8, 0.9) > 40, "Правый край кадра занят картинкой.");

        async Task<double> LevelAsync(double at, double x)
        {
            player.Seek(TimeSpan.FromSeconds(at));
            await FrameAsync(player);
            return player.Frame!.Pixels[(((int)(Height * 0.5) * Width) + (int)(Width * x)) * 4] * 219 / 255.0;
        }
    }

    [Fact]
    public async Task Layer_slides_by_points()
    {
        var first = await ReadAsync(clips.First);
        var motion = new Motion { Ease = MotionEase.Even, X = new MotionTrack().With(0, -30).With(1, 30) };
        var layer = new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(first, 4, 5), Frame = new ItemFrame(40), Motion = motion }]);
        var montage = new Montage([Clip(first, 0, 1)]) { Main = new TrackState(IsHidden: true), Layers = [layer] };
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(Width, Height);
        player.Open(montage, MontageFormat.Of(montage, new MontageSettings()), TimeSpan.Zero);
        await FrameAsync(player);

        // Кусок едет слева направо: в начале он у левого края, в конце – у правого.
        var (early, late) = (await LevelAsync(0.1, 0.06), await LevelAsync(0.9, 0.06));
        Assert.True(early > 60, $"В начале кусок у левого края: {early}");
        Assert.True(late < 10, $"К концу кусок уехал от левого края: {late}");
        Assert.True(await LevelAsync(0.9, 0.86) > 60, "К концу кусок дошёл до правой половины.");

        async Task<double> LevelAsync(double at, double x)
        {
            player.Seek(TimeSpan.FromSeconds(at));
            await FrameAsync(player);
            return player.Frame!.Pixels[(((int)(Height * 0.5) * Width) + (int)(Width * x)) * 4] * 219 / 255.0;
        }
    }

    [Fact]
    public async Task Green_background_is_cut_out()
    {
        var first = await ReadAsync(clips.First);
        var green = await ReadAsync(GreenScreen());
        var layer = new MontageLayer(1, LayerKind.Video, "", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(green, 0, 1) }]);
        using var player = new MediaPlayer(clips.Tools, () => null);
        player.SetViewSize(Width, Height);

        // Без вырезания зелёный закрывает главную дорожку целиком.
        player.Open(new Montage([Clip(first, 4, 5)]) { Layers = [layer] }, MontageFormat.Of(new Montage([Clip(first, 4, 5)]) { Layers = [layer] }, new MontageSettings()), TimeSpan.Zero);
        var (red, green2, blue) = await AtAsync(0.25, 0.5);
        Assert.True(green2 > 90 && red < 70 && blue < 70, $"Ждали зелёный: {red}, {green2}, {blue}");

        // С вырезанием на месте фона видно главную дорожку, а белый квадрат остаётся.
        var cut = new Montage([Clip(first, 4, 5)]) { Layers = [layer with { Items = [layer.Items[0] with { Key = new ChromaKey { IsOn = true } }] }] };
        player.Open(cut, MontageFormat.Of(cut, new MontageSettings()), TimeSpan.Zero);
        (red, green2, blue) = await AtAsync(0.25, 0.5);
        Assert.True(green2 - red < 25, $"Фон не вырезался: {red}, {green2}, {blue}");
        (red, green2, blue) = await AtAsync(0.75, 0.5);
        Assert.True(red > 180 && green2 > 180 && blue > 180, $"Квадрат пропал: {red}, {green2}, {blue}");

        async Task<(double Red, double Green, double Blue)> AtAsync(double x, double y)
        {
            await FrameAsync(player);
            var pixels = player.Frame!.Pixels;
            var start = ((int)(Height * y) * Width) + (int)(Width * x);
            return (pixels[start * 4 + 2] * 219 / 255.0, pixels[start * 4 + 1] * 219 / 255.0, pixels[start * 4] * 219 / 255.0);
        }
    }

    [Fact]
    public async Task Motion_and_background_survive_saving()
    {
        var first = await ReadAsync(clips.First);
        var motion = new Motion { Ease = MotionEase.Hold, X = new MotionTrack().With(0, 0).With(1, 40), Rotate = new MotionTrack().With(0.5, 30) };
        var key = new ChromaKey { IsOn = true, Color = "0047BB", Tolerance = 55, Softness = 12, Spill = 0 };
        var montage = new Montage([Clip(first, 0, 4) with { Effects = new ClipEffects { Motion = motion } }])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Video, "Видео 2",
                    [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(first, 1, 2), Frame = new ItemFrame(40, 10, -10, 80, 30), Motion = motion, Key = key }]),
            ],
        };
        var path = Path.Combine(clips.NewFolder(), "Движение.umcp");
        await ProjectFile.SaveAsync(new MontageProject(montage, new MontageSettings()), path, Token);
        var (same, lost) = await ProjectFile.LoadAsync(path, files => Task.FromResult<IReadOnlyList<MediaInfo?>>([.. files.Select(_ => (MediaInfo?)first)]), cancellationToken: Token);

        Assert.Empty(lost);
        Assert.Equal(motion, same.Montage.Clips[0].Effects.Motion);
        Assert.Equal(motion.X.Points, same.Montage.Clips[0].Effects.Motion.X.Points);
        var item = same.Montage.Layers[0].Items[0];
        Assert.Equal(30, item.Frame.Rotate);
        Assert.Equal(key, item.Key);
        Assert.Equal(motion, item.Motion);
    }

    [Fact]
    public async Task The_ready_file_moves_like_the_player()
    {
        var first = await ReadAsync(clips.First);
        var motion = new Motion { Ease = MotionEase.Even, X = new MotionTrack().With(0, 0).With(2, 60) };
        var montage = new Montage([Clip(first, 4, 6) with { Effects = new ClipEffects { Motion = motion } }]);
        var output = Path.Combine(clips.NewFolder(), "Движение.mp4");
        try
        {
            await new MediaConverter(clips.Tools).RunAsync(new MontagePlanner(EncoderSupport.CpuOnly).Plan(montage, new MontageSettings()).ToJob(output), null, null, Token);
        }
        catch (ConversionException e)
        {
            throw new InvalidOperationException(e.Log, e);
        }

        // В готовом файле кусок уехал вправо так же, как показывал плеер.
        Assert.True(await LevelAsync(0.2, 0.15) > 40, "В начале кусок стоит на месте.");
        Assert.True(await LevelAsync(1.8, 0.15) < 5, "К концу картинка уехала вправо.");
        Assert.True(await LevelAsync(1.8, 0.9) > 40, "Правый край кадра занят картинкой.");

        async Task<double> LevelAsync(double at, double x)
        {
            using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg,
                ["-v", "error", "-ss", at.ToString(CultureInfo.InvariantCulture), "-i", output, "-frames:v", "1",
                 "-vf", $"crop=8:8:{(int)(Width * x)}:{Height / 2},scale=1:1", "-f", "rawvideo", "-pix_fmt", "gray", "-"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            var errors = process.StandardError.ReadToEndAsync(Token);
            using var bytes = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(bytes, Token);
            await process.WaitForExitAsync(Token);
            Assert.Equal("", await errors);
            var pixels = bytes.ToArray();
            Assert.NotEmpty(pixels);
            return pixels[0] * 219 / 255.0;
        }
    }

    /// <summary>Видео «на зелёном фоне»: ровный зелёный и белый квадрат справа от середины.</summary>
    private string GreenScreen()
    {
        var file = Path.Combine(clips.NewFolder(), "Зелёный.mp4");
        using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg,
            ["-v", "error", "-y", "-f", "lavfi", "-i", $"color=c=0x00B140:s={Width}x{Height}:r=25:d=1",
             "-vf", "drawbox=x=200:y=80:w=80:h=80:color=white:t=fill", "-c:v", "libx264", "-preset", "veryfast", "-qp", "4", "-pix_fmt", "yuv420p", file])
        {
            RedirectStandardError = true,
        })!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal("", errors);
        return file;
    }

    private static async Task<double> FrameAsync(MediaPlayer player)
    {
        while (player.IsBusy)
        {
            player.Tick();
            await Task.Delay(5, Token);
        }

        var frame = player.Frame!;
        return frame.Pixels[((frame.Height / 2 * frame.Width) + (frame.Width / 2)) * 4] * 219 / 255.0;
    }

    private Task<MediaInfo> ReadAsync(string file) => new MediaReader(clips.Tools).ReadAsync(file, Token);
    private static MontageClip Clip(MediaInfo media, double start, double end) => new(media, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private static MediaInfo Fake(string name) => new()
    {
        Path = name, Format = "mp4", Size = 1000, Duration = TimeSpan.FromSeconds(1000),
        Tracks = [new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "h264", Width = Width, Height = Height, FrameRate = 25 }],
    };
}
