// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Playback;
using Xunit;

namespace UMC.Tests;

public class PlaybackTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Shows_the_exact_frame_after_a_seek()
    {
        using var player = new MediaPlayer(samples.RequireTools(), () => null);
        player.Open(await MakeAsync());
        await TickAsync(player, () => player.Frame is not null);
        Assert.Equal((320, 180), (player.Frame!.Width, player.Frame.Height));

        // Яркость кадра растёт от 0 до 250 за 5 секунд.
        foreach (var second in new[] { 3.0, 1.0, 4.4, 0.0 })
        {
            var was = player.Frame;
            player.Seek(TimeSpan.FromSeconds(second));
            Assert.Equal(second, player.Position.TotalSeconds, 3);
            await TickAsync(player, () => player.Frame != was);
            Assert.InRange(Brightness(player), (second * 50) - 4, (second * 50) + 4);
            Assert.False(player.IsPlaying);
        }

        // Конец файла: показываем последний кадр.
        player.Seek(TimeSpan.FromHours(1));
        Assert.Equal(player.Duration, player.Position);
        await TickAsync(player, () => !player.IsBusy);
        Assert.InRange(Brightness(player), 235, 255);

        // Ползунок тянут: по пути хватает любых кадров, в конце нужен точный.
        for (var i = 1; i <= 20; i++)
        {
            player.Seek(TimeSpan.FromSeconds(i / 10.0));
            player.Tick();
        }

        await TickAsync(player, () => !player.IsBusy);
        Assert.InRange(Brightness(player), 96, 104);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(0.5)]
    public async Task Plays_in_step_with_the_sound(double speed)
    {
        var time = new ManualTime();
        FakeSound? sound = null;
        using var player = new MediaPlayer(samples.RequireTools(), () => sound = new FakeSound(time), time);
        player.Open(await MakeAsync());
        player.Speed = speed;
        player.Seek(TimeSpan.FromSeconds(1));
        player.Play();
        await PlayAsync(() => player.Position > TimeSpan.FromSeconds(1.2));

        var from = player.Position;
        var start = time.Now;
        await PlayAsync(() => time.Now - start >= TimeSpan.FromSeconds(1));
        Assert.Equal(speed, (player.Position - from).TotalSeconds, 0.1);
        Assert.Equal(1 + (sound!.Played.TotalSeconds * speed), player.Position.TotalSeconds, 0.12);

        player.Pause();
        var stopped = player.Position;
        time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.Equal(stopped, player.Position);
        player.Play();
        Assert.Equal(stopped, player.Position);
        await PlayAsync(() => player.Position > stopped);
        Assert.InRange((player.Position - stopped).TotalSeconds, 0, 0.1);

        // Время стоит, пока ffmpeg не отдаст кадр и звук для этого места: занятый компьютер на результат не влияет.
        async Task PlayAsync(Func<bool> until)
        {
            while (!until())
            {
                time.Advance(TimeSpan.FromMilliseconds(20));
                await TickAsync(player, () => player.Frame is not null && sound!.HasReserve && FrameLag() < 10);
                Assert.True(FrameLag() > -5, $"Кадр обогнал время на {-FrameLag() / 50} с.");
            }
        }

        // Одна секунда видео – 50 единиц яркости.
        double FrameLag() => (player.Position.TotalSeconds * 50) - Brightness(player);
    }

    [Fact]
    public async Task Stops_at_the_end_and_starts_again()
    {
        using var player = new MediaPlayer(samples.RequireTools(), () => null);
        player.Open(await MakeAsync());
        player.Seek(TimeSpan.FromSeconds(4.5));
        player.Play();
        await TickAsync(player, () => !player.IsPlaying);
        Assert.Equal(player.Duration, player.Position);
        Assert.InRange(Brightness(player), 235, 255);

        player.Play();
        Assert.Equal(TimeSpan.Zero, player.Position);
        await TickAsync(player, () => player.Position > TimeSpan.FromSeconds(0.3));
    }

    [Fact]
    public async Task Goes_on_after_letting_the_file_go()
    {
        using var player = new MediaPlayer(samples.RequireTools(), () => null);
        player.SetViewSize(160, 90);
        player.Open(await MakeAsync());
        player.Seek(TimeSpan.FromSeconds(2));
        await TickAsync(player, () => !player.IsBusy);
        Assert.True(player.HoldsFile);

        player.Release();
        Assert.False(player.HoldsFile);
        Assert.Equal((160, 2), (player.Frame!.Width, player.Position.TotalSeconds));

        // Окно растянули: кадр нужен крупнее.
        player.SetViewSize(320, 180);
        await TickAsync(player, () => player.Frame.Width == 320);
        Assert.InRange(Brightness(player), 96, 104);

        player.Release();
        player.Play();
        await TickAsync(player, () => player.Position > TimeSpan.FromSeconds(2.3));
        Assert.InRange(Brightness(player), 105, 140);
    }

    [Fact]
    public async Task Goes_on_without_a_lost_sound_device()
    {
        FakeSound? sound = null;
        using var player = new MediaPlayer(samples.RequireTools(), () => sound = new FakeSound(TimeProvider.System));
        player.Open(await MakeAsync());
        player.Play();
        await TickAsync(player, () => player.Position > TimeSpan.FromSeconds(0.5));
        sound!.IsBroken = true;
        await TickAsync(player, () => player.Position > TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task Fits_the_frame_into_the_view()
    {
        using var player = new MediaPlayer(samples.RequireTools(), () => null);
        player.SetViewSize(160, 400);
        var media = await new MediaReader(samples.RequireTools()).ReadAsync(samples.Phone, Token);
        player.Open(media);
        await TickAsync(player, () => player.Frame is not null);
        Assert.Equal((160, 284), (player.Frame!.Width, player.Frame.Height));

        player.SetViewSize(1000, 100);
        await TickAsync(player, () => player.Frame.Height == 100);

        // Точки шире, чем выше: 720×576 на экране занимает 16:9.
        player.SetViewSize(2000, 2000);
        var wide = media with { Tracks = [media.Tracks[0] with { Width = 720, Height = 576, PixelRatio = 64 / 45.0 }] };
        player.Open(wide);
        await TickAsync(player, () => player.Frame is not null);
        Assert.Equal((1024, 576), (player.Frame!.Width, player.Frame.Height));

        player.Release();
        Assert.NotNull(player.Frame);
        Assert.False(player.IsBusy);
    }

    [Fact]
    public async Task Reads_the_waveform()
    {
        var tools = samples.RequireTools();
        var media = await MakeAsync();
        var wave = new Waveform(media.Duration!.Value);
        await new WaveformReader(tools).ReadAsync(media, media.Tracks[1], wave, Token);

        // Звук есть только со 2-й по 3-ю секунду.
        Assert.InRange(wave.Count, 4.9 * Waveform.PeaksPerSecond, 5.2 * Waveform.PeaksPerSecond);
        Assert.True(wave.Between(0, 1.9).High < 0.02);
        Assert.InRange(wave.Between(2.1, 2.9).High, 0.4, 0.6);
        Assert.InRange(wave.Between(2.1, 2.9).Low, 0.4, 0.6);
        Assert.True(wave.Between(3.1, 4.9).High < 0.02);
        Assert.Equal((0, 0), wave.Between(100, 101));
        Assert.InRange(wave.Loudness, 0.4, 0.6);
    }

    [Fact]
    public async Task Still_turns_a_picture_into_a_short_video()
    {
        // «Стоп-кадр» в монтаже — это обычный ролик из одной картинки.
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        var picture = Path.Combine(folder, "кадр.png");
        await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            ["-v", "error", "-f", "lavfi", "-i", "color=c=red:s=64x48", "-frames:v", "1", "file:" + picture],
            _ => { },
            Token);
        var video = Path.Combine(folder, "стоп-кадр.mp4");
        Assert.True(await new StillMaker(tools).MakeAsync(picture, video, 2, 25, Token));

        var media = await new MediaReader(tools).ReadAsync(video, Token);
        Assert.Equal(2, media.Duration!.Value.TotalSeconds, 1);
        Assert.Equal(64, media.Tracks[0].Width);
        Assert.Equal(48, media.Tracks[0].Height);
    }

    [Fact]
    public async Task Waveform_keeps_the_channels_apart()
    {
        // Слева синус, справа тишина: уровень звука должен показать это по-разному.
        var tools = samples.RequireTools();
        var path = Path.Combine(samples.NewFolder(), "Стерео.mka");
        await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            ["-v", "error", "-f", "lavfi", "-i", "aevalsrc=0.5*sin(2*PI*440*t)|0:s=48000:d=2", "-c:a", "aac", "file:" + path],
            _ => { },
            Token);
        var media = await new MediaReader(tools).ReadAsync(path, Token);
        var wave = new Waveform(media.Duration!.Value);
        await new WaveformReader(tools).ReadAsync(media, media.Tracks[0], wave, Token);

        Assert.True(wave.IsStereo);
        Assert.InRange(wave.Between(0.5, 1.5, 1).High, 0.4, 0.6);
        Assert.True(wave.Between(0.5, 1.5, 2).High < 0.05);
        // Без канала берётся громче из двух.
        Assert.InRange(wave.Between(0.5, 1.5).High, 0.4, 0.6);
    }

    [Fact]
    public async Task Waveform_has_no_gaps_and_survives_a_bang()
    {
        // Две минуты тихого разговора и один взрыв на полную громкость.
        var tools = samples.RequireTools();
        var path = Path.Combine(samples.NewFolder(), "Разговор.mka");
        await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            ["-v", "error", "-f", "lavfi", "-i", "aevalsrc=if(between(t\\,60\\,61)\\,1\\,0.1)*sin(2*PI*440*t):s=48000:d=120", "-c:a", "aac", "file:" + path],
            _ => { },
            Token);
        var media = await new MediaReader(tools).ReadAsync(path, Token);
        var wave = new Waveform(media.Duration!.Value);
        await new WaveformReader(tools).ReadAsync(media, media.Tracks[0], wave, Token);

        Assert.All(Enumerable.Range(0, 11_990), i => Assert.True(wave.Between(i / 100.0, (i + 1) / 100.0).High > 0.05, $"{i / 100.0} с"));
        Assert.InRange(wave.Between(60.1, 60.9).High, 0.9, 1);
        Assert.InRange(wave.Loudness, 0.05, 0.15);
    }

    private static double Brightness(MediaPlayer player) => player.Frame!.Pixels.Where((_, i) => i % 4 == 1).Average(p => p);

    private static async Task TickAsync(MediaPlayer player, Func<bool> until)
    {
        var limit = Stopwatch.StartNew();
        while (!until())
        {
            Assert.True(limit.Elapsed < TimeSpan.FromSeconds(30), $"Не дождались: {player.Position}, играет {player.IsPlaying}.");
            player.Tick();
            await Task.Delay(10, Token);
        }

        player.Tick();
    }

    /// <summary>Пять секунд: серый кадр светлеет, звук есть только в середине.</summary>
    private async Task<MediaInfo> MakeAsync()
    {
        var path = Path.Combine(samples.NewFolder(), "Яркость, 100%.mkv");
        var result = await ExternalProcess.RunAsync(
            samples.RequireTools().Ffmpeg,
            [
                "-v", "error", "-f", "lavfi", "-i", "nullsrc=s=320x180:r=25:d=5,format=gbrp,geq=r=T*50:g=T*50:b=T*50",
                "-f", "lavfi", "-i", "aevalsrc=0.5*sin(2*PI*440*t)*between(t\\,2\\,3):s=48000:d=5",
                "-c:v", "libx264", "-preset", "ultrafast", "-crf", "10", "-g", "50", "-pix_fmt", "yuv444p", "-c:a", "flac", "file:" + path,
            ],
            _ => { },
            Token);
        Assert.True(result.ExitCode == 0, result.Log);
        return await new MediaReader(samples.RequireTools()).ReadAsync(path, Token);
    }

    /// <summary>Устройство, которое играет с правильной скоростью, но беззвучно. Время, как в Windows, идёт ступеньками.</summary>
    private sealed class FakeSound(TimeProvider time) : IAudioOutput
    {
        private readonly Lock _lock = new();
        private long _written;
        private long _started;
        private TimeSpan _before;
        private bool _isOn;

        public bool IsBroken { get; set; }

        /// <summary>Звука хватит ещё на 100 мс.</summary>
        public bool HasReserve => _written - (Played.TotalSeconds * IAudioOutput.BytesPerSecond) > IAudioOutput.BytesPerSecond / 10;

        public TimeSpan Played
        {
            get
            {
                lock (_lock)
                {
                    var time = TimeSpan.FromMilliseconds(Math.Floor(Elapsed.TotalMilliseconds / 10) * 10);
                    var written = TimeSpan.FromSeconds((double)_written / IAudioOutput.BytesPerSecond);
                    return time < written ? time : written;
                }
            }
        }

        public bool TryWrite(ReadOnlySpan<byte> samples)
        {
            if (IsBroken)
            {
                throw new IOException();
            }

            var played = Played;
            lock (_lock)
            {
                if (_written - (played.TotalSeconds * IAudioOutput.BytesPerSecond) > IAudioOutput.ChunkSize * 5)
                {
                    return false;
                }

                _written += samples.Length;
                return true;
            }
        }

        private TimeSpan Elapsed => _isOn ? _before + time.GetElapsedTime(_started) : _before;

        public void Pause()
        {
            _before = Elapsed;
            _isOn = false;
        }

        public void Resume()
        {
            _before = Elapsed;
            _started = time.GetTimestamp();
            _isOn = true;
        }

        public void Dispose() => Pause();
    }

    /// <summary>Часы, которые идут, только когда их двигают.</summary>
    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Now { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;

        public void Advance(TimeSpan by) => Now += by;
    }
}
