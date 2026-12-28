// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Отделение звука: кусок молчит, звук едет своей дорожкой и его можно двигать отдельно.</summary>
public sealed class SoundSplitTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MediaInfo Media(string path) => new()
    {
        Path = path,
        Format = "MP4",
        Size = 2048,
        Duration = TimeSpan.FromSeconds(30),
        Tracks =
        [
            new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "H.264" },
            new MediaTrack { Index = 1, Kind = TrackKind.Audio, Codec = "AAC" },
        ],
    };

    private static MontageClip Clip(string path, double from, double to, ClipEffects? effects = null) =>
        new(Media(path), TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to)) { Effects = effects ?? ClipEffects.None };

    private static IReadOnlyList<SoundPiece> Pieces(Montage montage) =>
        SoundMix.Pieces(montage, c => MontagePlanner.Chosen(c, MontageAudio.Main).FirstOrDefault());

    [Fact]
    public void Detached_sound_leaves_the_clip_silent_and_plays_from_its_own_track()
    {
        var montage = new Montage([Clip("ролик.mp4", 0, 4)]);

        // До отделения звук идёт от самого куска.
        var before = Assert.Single(Pieces(montage));
        Assert.Equal(0, before.At);
        Assert.Equal(1, before.Volume);

        var split = montage.SplitSound(0);
        Assert.NotNull(split);
        var (after, item, layer) = split.Value;

        Assert.True(after.Clips[0].IsSoundDetached);
        Assert.Equal([0], after.DetachedSounds);
        var track = Assert.Single(after.Layers);
        Assert.Equal(layer, track.Id);
        Assert.Equal(LayerKind.Audio, track.Kind);
        var placed = Assert.Single(track.Items);
        Assert.Equal(item, placed.Id);
        Assert.Equal(TimeSpan.Zero, placed.At);
        Assert.Equal("ролик.mp4", placed.Clip!.Source.Path);
        Assert.False(placed.Clip.IsSoundDetached);

        // Звук остался один и тот же, но теперь с дорожки.
        var piece = Assert.Single(Pieces(after));
        Assert.Equal(0, piece.At);
        Assert.Equal(1, piece.Volume);
        Assert.Equal(4, piece.Length);

        // Ролик изменился: без перекодирования отделённый звук не собрать.
        Assert.True(after.IsLayered);
        Assert.True(after.HasEffects);
    }

    [Fact]
    public void Clip_is_silent_even_with_its_effects_turned_off()
    {
        var montage = new Montage([Clip("ролик.mp4", 0, 4, new ClipEffects { Volume = 80 })]);
        var (after, _, _) = montage.SplitSound(0)!.Value;

        // Громкость куска сохранилась, но он молчит: звук идёт с дорожки.
        Assert.Equal(80, after.Clips[0].Effects.Volume);
        Assert.Equal(0, after.Clips[0].Applied.Volume);
        Assert.Equal(0.8, Assert.Single(Pieces(after)).Volume);

        // Выключение эффектов у куска не возвращает ему звук: он по-прежнему с дорожки.
        var off = after with { Clips = [after.Clips[0] with { IsEffectsOff = true }] };
        Assert.Equal(0, off.Clips[0].Applied.Volume);
        Assert.Equal(0.8, Assert.Single(Pieces(off)).Volume);
    }

    [Fact]
    public void Sound_keeps_its_place_when_the_clip_does_not_start_at_zero()
    {
        var montage = new Montage([Clip("первый.mp4", 0, 3), Clip("второй.mp4", 0, 2) with { Gap = TimeSpan.FromSeconds(1.5) }]);
        var at = montage.StartOf(1);
        Assert.Equal(TimeSpan.FromSeconds(4.5), at);

        var (after, _, _) = montage.SplitSound(1)!.Value;

        Assert.Equal(at, Assert.Single(after.Layers[0].Items).At);
        Assert.Equal([0d, 4.5], Pieces(after).Select(p => p.At).ToArray());
        Assert.Equal([false, true], after.Clips.Select(c => c.IsSoundDetached).ToArray());
    }

    [Fact]
    public void Clip_without_sound_or_already_detached_gives_nothing()
    {
        var silent = new Montage([new MontageClip(
            new MediaInfo { Path = "без звука.mp4", Format = "MP4", Size = 1, Tracks = [new MediaTrack { Index = 0, Kind = TrackKind.Video, Codec = "H.264" }] },
            TimeSpan.Zero, TimeSpan.FromSeconds(3))]);

        Assert.Null(silent.SplitSound(0));
        Assert.Null(silent.SplitSound(5));

        var montage = new Montage([Clip("ролик.mp4", 0, 4)]);
        var once = montage.SplitSound(0)!.Value.Montage;

        // Второй раз то же самое не отделяется: дорожка не плодится.
        Assert.Null(once.SplitSound(0));
        Assert.Single(once.Layers);
    }

    [Fact]
    public void Sound_goes_back_to_the_clip()
    {
        var montage = new Montage([Clip("ролик.mp4", 0, 4)]);
        var (split, item, _) = montage.SplitSound(0)!.Value;

        var joined = split.JoinSound(0, item);
        Assert.False(joined.Clips[0].IsSoundDetached);
        Assert.Empty(joined.Layers);
        Assert.Equal(1, Assert.Single(Pieces(joined)).Volume);

        // Совсем без номера куска тоже находит, что вернуть.
        var found = split.JoinSound(0);
        Assert.False(found.Clips[0].IsSoundDetached);
        Assert.Empty(found.Layers);

        // Возвращать нечего – ролик не меняется.
        Assert.Equal(joined, joined.JoinSound(0));
    }

    [Fact]
    public async Task Detached_sound_survives_saving_and_opening()
    {
        var folder = Directory.CreateTempSubdirectory("UMC звук ").FullName;
        var path = Path.Combine(folder, "проект.umc");
        var media = Path.Combine(folder, "ролик.mp4");
        try
        {
            await File.WriteAllTextAsync(media, "", Token);
            var clip = new MontageClip(Media(media), TimeSpan.Zero, TimeSpan.FromSeconds(4));
            var (split, _, _) = new Montage([clip]).SplitSound(0)!.Value;
            await ProjectFile.SaveAsync(new MontageProject(split, new MontageSettings()), path, Token);

            var (project, _) = await ProjectFile.LoadAsync(path, Read, null, Token);
            var opened = project.Montage;

            Assert.True(opened.Clips[0].IsSoundDetached);
            var track = Assert.Single(opened.Layers);
            Assert.Equal(LayerKind.Audio, track.Kind);
            Assert.Equal("звук: ролик.mp4", track.Name);
            Assert.Equal(TimeSpan.Zero, Assert.Single(track.Items).At);
            Assert.Equal(1, Assert.Single(Pieces(opened)).Volume);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Detached_sound_is_heard_in_the_finished_file()
    {
        var media = await new MediaReader(clips.Tools).ReadAsync(clips.First, Token);
        var plain = new Montage([new MontageClip(media, TimeSpan.Zero, TimeSpan.FromSeconds(2))]);
        var split = plain.SplitSound(0)!.Value.Montage;

        // Ролик тот же, но звук теперь едет своей дорожкой: в готовом файле он не пропал.
        var (was, now) = (await Rms(await RenderAsync(plain)), await Rms(await RenderAsync(split)));
        Assert.True(was > -40, $"В исходном ролике нет звука: {was:0.0} дБ");
        Assert.True(Math.Abs(was - now) < 1.5, $"Отделённый звук стал другим: было {was:0.0}, стало {now:0.0} дБ");

        // Вернули звук на место – в файле снова то же, что было.
        var back = await Rms(await RenderAsync(split.JoinSound(0)));
        Assert.True(Math.Abs(was - back) < 1.5, $"После возврата звука стало {back:0.0} дБ вместо {was:0.0}");
    }

    private async Task<string> RenderAsync(Montage montage)
    {
        var output = Path.Combine(clips.NewFolder(), "Ролик.mp4");
        try
        {
            await new MediaConverter(clips.Tools).RunAsync(new MontagePlanner(EncoderSupport.CpuOnly).Plan(montage, new MontageSettings()).ToJob(output), null, null, Token);
        }
        catch (ConversionException e)
        {
            throw new InvalidOperationException(e.Log, e);
        }

        return output;
    }

    /// <summary>Средний уровень звука готового файла в децибелах.</summary>
    private static async Task<double> Rms(string file)
    {
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
            ["-v", "error", "-i", file, "-map", "0:a:0", "-af",
             "aresample=48000,asetnsamples=4800,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level:file=-",
             "-f", "null", "-"])
        {
            RedirectStandardOutput = true,
        })!;
        var text = await process.StandardOutput.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        var levels = text.Split('\n').Where(l => l.StartsWith("lavfi.astats", StringComparison.Ordinal))
            .Select(l => double.TryParse(l.Split('=')[^1].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
            .Where(v => double.IsFinite(v)).ToList();
        return levels.Count == 0 ? -100 : levels.Average();
    }

    private static Task<IReadOnlyList<MediaInfo?>> Read(IReadOnlyList<string> paths) =>
        Task.FromResult<IReadOnlyList<MediaInfo?>>([.. paths.Select(p => (MediaInfo?)Media(p))]);
}
