// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.App.Services;
using UMC.Core;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Длинные пути, занятые и повреждённые файлы.</summary>
public class EdgeCaseTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Works_in_a_very_deep_folder()
    {
        var tools = samples.RequireTools();
        var folder = samples.NewFolder();
        while (folder.Length < 330)
        {
            folder = Directory.CreateDirectory(Path.Combine(folder, "Очень длинное имя папки с фильмами")).FullName;
        }

        var source = Path.Combine(folder, "Фильм.mkv");
        File.Copy(samples.Subtitled, source);
        var reader = new MediaReader(tools);
        var media = await reader.ReadAsync(source, Token);
        Assert.NotNull(await new FrameGrabber(tools).GrabAsync(media, TimeSpan.FromSeconds(1), 100, Token));

        // Вшивание и отдельный файл субтитров: FFmpeg открывает исходник ещё и через фильтр.
        var subtitles = Path.Combine(folder, "Готово.ru.srt");
        var result = await new MediaConverter(tools).RunAsync(
            new ConversionJob
            {
                Source = media,
                OutputPath = Path.Combine(folder, "Готово.mp4"),
                Container = Container.Mp4,
                Tracks =
                [
                    new EncodeVideo(0, VideoCodec.H264, new RateControl.Quality(28), EncodingSpeed.Fast) { BurnedSubtitle = 1 },
                ],
                SubtitleFiles = [new UMC.Core.Conversion.SubtitleFile(1, subtitles)],
            },
            cancellationToken: Token);

        Assert.False(result.IsShorterThanSource);
        Assert.Equal("h264", (await reader.ReadAsync(result.OutputPath, Token)).Tracks[0].Codec);
        Assert.Equal("ПРИВЕТ, МИР", SubtitleFiles.Read(subtitles).Content.Lines[0].Text);
        SubtitleFiles.Write(subtitles, "1\n00:00:00,000 --> 00:00:01,000\nНовый текст\n", TextEncoding.Utf8);
        Assert.Equal("Новый текст", SubtitleFiles.Read(subtitles).Content.Lines[0].Text);
        Assert.Equal(3, Directory.GetFileSystemEntries(folder).Length);
    }

    [Fact]
    public async Task Longest_name_still_fits()
    {
        var folder = samples.NewFolder();
        var source = Path.Combine(folder, new string('a', 251) + ".mkv");
        File.Copy(samples.Series, source);
        var output = new OutputNames([source]).Take(OutputNames.Wanted(source, null, "mkv"), replace: false, _ => []);

        Assert.True((await RemuxAsync(source, output)).Size > 0);
        Assert.True(Path.GetFileName(output).Length < 240);
    }

    [Fact]
    public async Task Finished_work_is_kept_when_the_name_is_taken()
    {
        var folder = samples.NewFolder();
        var output = Path.Combine(folder, "Кино.mkv");
        var result = await RemuxAsync(samples.Series, output, onProgress: () => File.WriteAllText(output, "чужой"));

        Assert.Equal(Path.Combine(folder, "Кино (2).mkv"), result.OutputPath);
        Assert.Equal("чужой", await File.ReadAllTextAsync(output, Token));

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Windows не даёт заменить файл, который открыт в плеере.
        using var player = new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.Read);
        result = await RemuxAsync(samples.Series, output, overwrite: true);
        Assert.Equal(Path.Combine(folder, "Кино (3).mkv"), result.OutputPath);
    }

    [Fact]
    public async Task Damage_inside_the_source_is_reported()
    {
        var folder = samples.NewFolder();
        var broken = Path.Combine(folder, "царапина.mkv");
        var bytes = await File.ReadAllBytesAsync(samples.Series, Token);
        bytes.AsSpan(bytes.Length / 2, 100_000).Clear();
        await File.WriteAllBytesAsync(broken, bytes, Token);

        Assert.True((await RemuxAsync(broken, Path.Combine(folder, "a.mkv"))).IsSourceDamaged);
        Assert.False((await RemuxAsync(samples.Series, Path.Combine(folder, "b.mkv"))).IsSourceDamaged);
    }

    [Theory]
    [InlineData("[matroska,webm @ 0x1] [error] Invalid EBML number", true)]
    [InlineData("x\n[error] Error while decoding", true)]
    [InlineData("[libdav1d @ 0x1] [error] Error parsing OBU data", true)]
    [InlineData("x265 [error]: unable to set thread affinity for NUMA node mask", false)]
    [InlineData("[h264_nvenc @ 0x1] [error] Lookahead is not supported", false)]
    [InlineData("[vost#0:0/libx265 @ 0x1] [warning] Discarding stream metadata", false)]
    public void Only_source_errors_count_as_damage(string log, bool isDamaged) =>
        Assert.Equal(isDamaged, MediaConverter.IsSourceDamaged(log));

    [Theory]
    [InlineData("пустой.mp4", 0)]
    [InlineData("нули.mkv", 100_000)]
    public async Task File_without_media_is_rejected(string name, int size)
    {
        var tools = samples.RequireTools();
        var path = Path.Combine(samples.NewFolder(), name);
        await File.WriteAllBytesAsync(path, new byte[size], Token);
        await Assert.ThrowsAsync<MediaReadException>(() => new MediaReader(tools).ReadAsync(path, Token));
        Assert.ThrowsAny<SubtitleException>(() => SubtitleFiles.Read(path));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070), true, false)]
    [InlineData(28, true, false)]
    [InlineData(unchecked((int)0x80070020), false, true)]
    [InlineData(5, false, false)]
    public void Reason_of_a_failed_write_is_known(int code, bool isFull, bool isBusy)
    {
        var error = new IOException("", code);
        Assert.Equal((isFull, isBusy), (FileErrors.IsDiskFull(error), FileErrors.IsBusy(error)));
    }

    private async Task<ConversionResult> RemuxAsync(string source, string output, bool overwrite = false, Action? onProgress = null)
    {
        var tools = samples.RequireTools();
        var job = new ConversionJob
        {
            Source = await new MediaReader(tools).ReadAsync(source, Token),
            OutputPath = output,
            Container = Container.Mkv,
            Tracks = [new CopyTrack(0)],
            Overwrite = overwrite,
        };
        return await new MediaConverter(tools).RunAsync(job, new Handler(onProgress), cancellationToken: Token);
    }

    private sealed class Handler(Action? run) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value) => run?.Invoke();
    }
}
