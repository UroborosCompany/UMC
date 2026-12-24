// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>
/// Лёгкие копии тяжёлых видео: 720p, по ним плеер показывает монтаж без рывков. Готовый файл всегда делается из исходных видео.
/// </summary>
/// <param name="folder">Где их хранить.</param>
public sealed class LightCopies(FfmpegTools tools, string folder)
{
    private const int Lines = 720;

    // Столько копий хранится между запусками, лишние удаляются начиная со старых.
    private const long MostBytes = 10L * 1024 * 1024 * 1024;

    private readonly ConcurrentDictionary<string, MediaInfo> _ready = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Больше Full HD: такое видео не успевает распаковываться, если к нему добавить эффекты или второй слой.</summary>
    public static bool IsHeavy(MediaInfo media) =>
        media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video) is { Width: { } width, Height: { } height } && (long)width * height > 1920 * 1200;

    /// <summary>Готовая копия; null, если её ещё нет.</summary>
    public MediaInfo? Find(MediaInfo media)
    {
        if (!IsHeavy(media))
        {
            return null;
        }

        if (_ready.TryGetValue(media.Path, out var known))
        {
            return known;
        }

        try
        {
            var path = PathFor(media);
            if (!File.Exists(path))
            {
                return null;
            }

            // По времени изменения видно, какими копиями давно не пользовались.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return _ready[media.Path] = Describe(media, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Тот же ролик, где вместо тяжёлых видео стоят готовые копии. Звук берётся из исходных файлов.</summary>
    public Montage Apply(Montage montage) => !montage.Sources.Any(IsHeavy) ? montage : montage with
    {
        Clips = [.. montage.Clips.Select(Light)],
        Layers = [.. montage.Layers.Select(l => l.Kind != LayerKind.Video ? l : l with { Items = [.. l.Items.Select(i => i with { Clip = Light(i.Clip!) })] })],
    };

    /// <summary>Делает копию.</summary>
    /// <param name="progress">Доля от 0 до 1.</param>
    /// <returns>false, если не получилось: тогда плеер показывает исходное видео.</returns>
    public async Task<bool> MakeAsync(MediaInfo media, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (Find(media) is not null)
        {
            return true;
        }

        string? temporary = null;
        try
        {
            Directory.CreateDirectory(folder);
            var path = PathFor(media);
            temporary = $"{path}.{Guid.NewGuid().ToString("N")[..8]}.part";
            // Видеокарта распаковывает быстрее, но умеет не всё и не с каждым драйвером: тогда хватит и процессора.
            if (!await RunAsync("-hwaccel", "auto").ConfigureAwait(false) && !await RunAsync().ConfigureAwait(false))
            {
                return false;
            }

            File.Move(temporary, path, overwrite: true);
            return Find(media) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            TryDelete(temporary);
        }

        async Task<bool> RunAsync(params string[] decoder)
        {
            var parser = new ProgressParser(media.Duration ?? TimeSpan.Zero);
            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                Arguments(media, temporary, decoder),
                line =>
                {
                    if (parser.Add(line)?.Fraction is { } share)
                    {
                        progress?.Report(share);
                    }
                },
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result.ExitCode == 0;
        }
    }

    /// <summary>Удаляет брошенные недоделанные копии и старые, если все вместе занимают слишком много.</summary>
    public void Clean(long most = MostBytes)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            long size = 0;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                var isBroken = file.Extension == ".part" && file.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-6);
                size += file.Extension == ".mp4" ? file.Length : 0;
                if (isBroken || (file.Extension == ".mp4" && size > most))
                {
                    TryDelete(file.FullName);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Уберём в следующий раз.
        }
    }

    private static void TryDelete(string? path)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Файл занят: его уберёт следующая уборка.
        }
    }

    private static IReadOnlyList<string> Arguments(MediaInfo media, string path, string[] decoder)
    {
        var video = media.Tracks.First(t => t.Kind == TrackKind.Video);
        var size = SizeOf(video);
        List<string> filters = [];
        if (video.IsInterlaced)
        {
            filters.Add("bwdif=mode=send_frame:deint=interlaced");
        }

        filters.Add($"fps={MontageGraph.RateText(MontageGraph.ExactRate(Math.Clamp(video.FrameRate ?? 25, 1, 120)))}:start_time=0");
        filters.Add($"scale={MontageGraph.Number(size.Width)}:{MontageGraph.Number(size.Height)}:flags=bilinear");
        // HDR переводим уже маленький кадр: так намного быстрее.
        filters.Add(video.IsHdr ? FfmpegCommand.HdrToSdr : "format=yuv420p");
        return
        [
            "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-nostats", "-progress", "pipe:1", .. decoder,
            "-i", FfmpegTools.FileUrl(media.Path), "-map", $"0:{MontageGraph.Number(video.Index)}", "-vf", string.Join(',', filters),
            // Ключевые кадры часто, а кадров B нет: по такому файлу быстро переходить с места на место.
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "22", "-g", "12", "-bf", "0", "-an", "-map_metadata", "-1", "-f", "mp4", FfmpegTools.FileUrl(path),
        ];
    }

    private static FrameSize SizeOf(MediaTrack video)
    {
        var (width, height) = (video.Width!.Value * video.PixelRatio, (double)video.Height!.Value);
        var scale = Math.Min(1, Lines / Math.Min(width, height));
        return new FrameSize(MontageFormat.Even(width * scale), MontageFormat.Even(height * scale));
    }

    private static MediaInfo Describe(MediaInfo media, string path)
    {
        var video = media.Tracks.First(t => t.Kind == TrackKind.Video);
        var size = SizeOf(video);
        return media with
        {
            Path = path,
            Tracks =
            [
                video with
                {
                    Index = 0, Codec = "h264", Width = size.Width, Height = size.Height, PixelRatio = 1, IsInterlaced = false, IsHdr = false, Turn = 0,
                    // Матрица цвета в копии та же, что и в исходном видео, если это не HDR.
                    ColorSpace = video.IsHdr || (video.ColorSpace is null && video.Height >= 720) ? "bt709" : video.ColorSpace,
                },
            ],
        };
    }

    private MontageClip Light(MontageClip clip) => Find(clip.Source) is { } copy ? clip with { Source = copy } : clip;

    /// <summary>Имя зависит от самого файла: если видео заменили, копия делается заново.</summary>
    private string PathFor(MediaInfo media)
    {
        var key = $"1|{media.Path}|{media.Size}|{File.GetLastWriteTimeUtc(media.Path).Ticks}";
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24].ToLowerInvariant() + ".mp4");
    }
}
