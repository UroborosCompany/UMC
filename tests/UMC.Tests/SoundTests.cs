// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Звук: частоты, очистка, громкость дорожек и приглушение музыки под речь.</summary>
public sealed class SoundTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Frequencies_and_cleanup_change_the_sound()
    {
        var (video, music) = (await Video(), await ReadAsync(Sine(100)));
        var (plain, thin) = (await RenderAsync(Music(video, music, new ClipEffects())), await RenderAsync(Music(video, music, new ClipEffects { EqLow = -12 })));

        // «Меньше гула» убирает низ: сотня герц стала тише примерно на 12 дБ.
        var (was, now) = (await Rms(plain), await Rms(thin));
        Assert.True(was - now > 8, $"Гул не убрался: было {was:0.0}, стало {now:0.0} дБ");

        // Шум и сглаживание попадают в граф теми же настройками.
        var graph = Graph(Music(video, music, new ClipEffects { AudioNoise = 40, IsAudioEvened = true, EqHigh = 3 }));
        Assert.Contains("afftdn=nr=40", graph);
        Assert.Contains("dynaudnorm", graph);
        Assert.Contains("equalizer=f=8000", graph);
        Assert.DoesNotContain("equalizer=f=100:", graph);

        // Простой режим сводит звук иначе: частоты должны попасть и туда.
        var (simple, thinned) = (await RenderAsync(new Montage([Clip(await ReadAsync(clips.First), 0, 2)])),
            await RenderAsync(new Montage([Clip(await ReadAsync(clips.First), 0, 2) with { Effects = new ClipEffects { EqLowMid = -12 } }])));
        var (before, after) = (await Rms(simple), await Rms(thinned));
        Assert.True(before - after > 3, $"В простом режиме частоты не подействовали: было {before:0.0}, стало {after:0.0} дБ");

        static Montage Music(MediaInfo video, MediaInfo sound, ClipEffects effects) => new([Clip(video, 0, 2)])
        {
            Layers = [new MontageLayer(1, LayerKind.Audio, "Музыка", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(sound, 0, 2) with { Effects = effects } }])],
        };
    }

    [Fact]
    public async Task Speech_makes_the_music_quieter()
    {
        var (speech, music) = (await ReadAsync(clips.First), await ReadAsync(Sine(100)));

        // Говорят на главной дорожке, музыка – на дорожке, которая становится тише.
        var quiet = await RenderAsync(Together(speech, music, ducked: true));
        var loud = await RenderAsync(Together(speech, music, ducked: false));

        // Смотрим только полосу музыки: голос в ней почти не слышен.
        var (alone, under) = (await Rms(loud, "bandpass=f=100:w=25,"), await Rms(quiet, "bandpass=f=100:w=25,"));
        Assert.True(alone - under > 6, $"Музыка не стала тише: без речи {alone:0.0}, под речь {under:0.0} дБ");

        static Montage Together(MediaInfo speech, MediaInfo music, bool ducked) => new([Clip(speech, 0, 2)])
        {
            Duck = 12,
            Layers =
            [
                new MontageLayer(1, LayerKind.Audio, "Музыка", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(music, 0, 2) }])
                {
                    State = new TrackState(IsDucked: ducked),
                },
            ],
        };
    }

    [Fact]
    public async Task Every_track_has_its_own_volume()
    {
        var (video, music) = (await Video(), await ReadAsync(Sine(100)));
        var (loud, quiet) = (await RenderAsync(Only(video, music, 0)), await RenderAsync(Only(video, music, -20)));

        var (was, now) = (await Rms(loud, "bandpass=f=100:w=25,"), await Rms(quiet, "bandpass=f=100:w=25,"));
        Assert.True(was - now > 15, $"Громкость дорожки не подействовала: было {was:0.0}, стало {now:0.0} дБ");

        static Montage Only(MediaInfo video, MediaInfo music, int gain) => new([Clip(video, 0, 2)])
        {
            Layers =
            [
                new MontageLayer(1, LayerKind.Audio, "Музыка", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(music, 0, 2) }])
                {
                    State = new TrackState(Gain: gain),
                },
            ],
        };
    }

    [Fact]
    public async Task Sound_settings_survive_saving()
    {
        var music = await ReadAsync(Sine(100));
        var montage = new Montage([Clip(await Video(), 0, 2)])
        {
            Duck = 18,
            Main = new TrackState(IsVoice: true, Gain: -3),
            Layers =
            [
                new MontageLayer(1, LayerKind.Audio, "Музыка", [new LayerItem(2, TimeSpan.Zero) { Clip = Clip(music, 0, 2) with { Effects = new ClipEffects { EqHigh = 4, AudioNoise = 35, IsAudioEvened = true } } }])
                {
                    State = new TrackState(Gain: -6, IsDucked: true),
                },
            ],
        };
        var path = Path.Combine(clips.NewFolder(), "Звук.umcp");
        await ProjectFile.SaveAsync(new MontageProject(montage, new MontageSettings()), path, Token);
        var (same, lost) = await ProjectFile.LoadAsync(path, files => Task.FromResult<IReadOnlyList<MediaInfo?>>([.. files.Select(_ => (MediaInfo?)music)]), cancellationToken: Token);

        Assert.Empty(lost);
        Assert.Equal(18, same.Montage.Duck);
        Assert.Equal(-3, same.Montage.Main.Gain);
        Assert.True(same.Montage.Main.IsVoice);
        var layer = same.Montage.Layers[0];
        Assert.Equal((-6, true, false), (layer.State.Gain, layer.State.IsDucked, layer.State.IsVoice));
        var effects = layer.Items[0].Clip!.Effects;
        Assert.Equal((4, 35, true), (effects.EqHigh, effects.AudioNoise, effects.IsAudioEvened));
    }

    [Fact]
    public void Microphones_are_read_from_ffmpeg()
    {
        // Так ffmpeg перечисляет устройства записи.
        const string listing = """
            [dshow @ 000001] "Микрофон (Realtek(R) Audio)" (audio)
            [dshow @ 000001]   Alternative name "@device_cm_{33D9A762-90C8-11D0-BD43-00A0C911CE86}\wave_{1234}"
            [dshow @ 000001] "Камера (USB2.0)" (video)
            """;
        Assert.Equal("Микрофон (Realtek(R) Audio)", Assert.Single(VoiceRecorder.Devices(listing)));
        Assert.Empty(VoiceRecorder.Devices("[dshow @ 000001] Could not enumerate audio devices."));

        var arguments = VoiceRecorder.Arguments("Микрофон (Realtek(R) Audio)", Path.Combine(clips.NewFolder(), "Запись.wav"), isWindows: true);
        Assert.Equal("dshow", arguments[arguments.ToList().IndexOf("-f") + 1]);
        Assert.Contains("audio=Микрофон (Realtek(R) Audio)", arguments);
        Assert.Contains("pcm_s16le", arguments);
        Assert.Equal("dshow", VoiceRecorder.ListArguments[VoiceRecorder.ListArguments.ToList().IndexOf("-f") + 1]);
    }

    /// <summary>Граф сведения звука: то, что попадёт в ffmpeg.</summary>
    private static string Graph(Montage montage) =>
        SoundMix.Build(SoundMix.Pieces(montage, c => MontagePlanner.Chosen(c, MontageAudio.Main).FirstOrDefault()), montage, 0, 1, "stereo", montage.Duck).Graph;

    /// <summary>Средний уровень звука в децибелах; полоса – что оставить от всего звука.</summary>
    private async Task<double> Rms(string file, string band = "")
    {
        using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg,
            ["-v", "error", "-i", file, "-map", "0:a:0", "-af",
             $"{band}aresample=48000,asetnsamples=4800,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level:file=-",
             "-f", "null", "-"])
        {
            RedirectStandardOutput = true,
        })!;
        var text = await process.StandardOutput.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        var values = text.Split('\n').Where(l => l.Contains("RMS_level=")).Select(l => l.Split('=')[1].Trim())
            .Select(v => v == "-inf" ? -120.0 : double.Parse(v, CultureInfo.InvariantCulture)).Where(v => v > -100).ToList();
        Assert.NotEmpty(values);
        return values.Average();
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

    /// <summary>Видео без звука: чтобы в ролике был только тот звук, который проверяем.</summary>
    private Task<MediaInfo> Video() => ReadAsync(clips.Silent);

    /// <summary>Ровный тон: 2 секунды.</summary>
    private string Sine(int hertz)
    {
        var file = Path.Combine(clips.NewFolder(), $"Тон {hertz}.wav");
        clips.Run("-f", "lavfi", "-i", $"sine={hertz}:r=48000:d=2", "-c:a", "pcm_s16le", file);
        return file;
    }

    private Task<MediaInfo> ReadAsync(string file) => new MediaReader(clips.Tools).ReadAsync(file, Token);
    private static MontageClip Clip(MediaInfo media, double start, double end) => new(media, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));
}
