// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Conversion;

/// <summary>Выполняет задание. Готовый файл появляется под своим именем только целиком.</summary>
public sealed partial class MediaConverter(FfmpegTools tools)
{
    /// <exception cref="ConversionException">Файл не сделан; временные файлы убраны.</exception>
    /// <exception cref="OperationCanceledException">Отменено; временные файлы убраны.</exception>
    public async Task<ConversionResult> RunAsync(
        ConversionJob job,
        IProgress<ConversionProgress>? progress = null,
        PauseSwitch? pause = null,
        CancellationToken cancellationToken = default)
    {
        var output = Path.GetFullPath(job.OutputPath);
        CheckPaths(job, output);

        try
        {
            return await ConvertAsync(job, output, progress, fellBack: false, pause, cancellationToken).ConfigureAwait(false);
        }
        catch (ConversionException e) when (job.FallBackToCpu
            && e.Error is (ConversionError.EncoderFailed or ConversionError.Unknown)
            && job.Tracks.Any(t => t is EncodeVideo { Device: not VideoDevice.Cpu }))
        {
            var software = job with
            {
                Tracks = [.. job.Tracks.Select(t => t is EncodeVideo video ? video with { Device = VideoDevice.Cpu } : t)],
            };
            var result = await ConvertAsync(software, output, progress, fellBack: true, pause, cancellationToken).ConfigureAwait(false);
            return result with { Log = e.Log + Environment.NewLine + result.Log };
        }
    }

    private async Task<ConversionResult> ConvertAsync(
        ConversionJob job,
        string output,
        IProgress<ConversionProgress>? progress,
        bool fellBack,
        PauseSwitch? pause,
        CancellationToken cancellationToken)
    {
        // Пишем рядом с результатом: на том же диске переименование мгновенное.
        // Имя своё и короткое: вместе с добавкой длинное имя результата не поместилось бы в 255 знаков.
        var mark = $"UMC-{Guid.NewGuid().ToString("N")[..8]}";
        var prefix = Path.Combine(Path.GetDirectoryName(output)!, mark);
        var temporary = prefix + ".part";
        var subtitles = job.SubtitleFiles
            .Select((f, i) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f.Path))!, $"{mark}.s{i}.part")).ToList();
        var extra = new Dictionary<int, string>();
        var fonts = prefix + ".fonts";
        var expected = ExpectedDuration(job);
        var parser = new ProgressParser(expected);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            await PrepareAsync(job, extra, prefix, fonts, cancellationToken).ConfigureAwait(false);

            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                FfmpegCommand.Build(job, temporary, subtitles, extra),
                line =>
                {
                    if (parser.Add(line) is { } state)
                    {
                        progress?.Report(state with { FellBackToCpu = fellBack });
                    }
                },
                cancellationToken,
                pause ?? new PauseSwitch()).ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                throw new ConversionException(ErrorFromLog(result.Log), result.Log);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var published = Publish(temporary, output, job.Overwrite);
            for (var i = 0; i < subtitles.Count; i++)
            {
                Publish(subtitles[i], job.SubtitleFiles[i].Path, job.Overwrite);
            }

            return new ConversionResult(
                published,
                new FileInfo(published).Length,
                IsShorter(parser.Position, expected),
                IsSourceDamaged(result.Log),
                fellBack,
                result.Log);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new ConversionException(ConversionError.AccessDenied, e.Message, e);
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            throw new ConversionException(FileErrors.IsDiskFull(e) ? ConversionError.DiskFull : ConversionError.Unknown, e.Message, e);
        }
        finally
        {
            foreach (var path in subtitles.Prepend(temporary).Concat(extra.Values))
            {
                await DeleteAsync(path).ConfigureAwait(false);
            }

            if (Directory.Exists(fonts))
            {
                try
                {
                    Directory.Delete(fonts, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Пустая папка не мешает.
                }
            }
        }
    }

    /// <summary>Сохраняет во временные файлы то, что ffmpeg не может взять прямо из исходника.</summary>
    /// <param name="files">Сюда добавляются номер дорожки и путь.</param>
    private async Task PrepareAsync(
        ConversionJob job,
        Dictionary<int, string> files,
        string prefix,
        string fontsFolder,
        CancellationToken cancellationToken)
    {
        foreach (var track in job.Source.Tracks.Where(t => t.Added is not null))
        {
            files[track.Index] = $"{prefix}.{track.Index}{track.Added!.Extension}";
            await File.WriteAllTextAsync(files[track.Index], track.Added.Text, cancellationToken).ConfigureAwait(false);
        }

        foreach (var cover in FfmpegCommand.CoversToAttach(job))
        {
            files[cover.Index] = $"{prefix}.{cover.Index}.cover";
            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                [
                    "-nostdin", "-y", "-v", "error", "-i", FfmpegTools.FileUrl(job.Source.Path), "-map", $"0:{cover.Index}",
                    "-c", "copy", "-frames:v", "1", "-f", "image2pipe", FfmpegTools.FileUrl(files[cover.Index]),
                ],
                _ => { },
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new ConversionException(ErrorFromLog(result.Log), result.Log);
            }
        }

        var fonts = FfmpegCommand.FontsToBurn(job).ToList();
        if (fonts.Count == 0)
        {
            return;
        }

        // Имена из видео не используем: в них может оказаться чужой путь.
        Directory.CreateDirectory(fontsFolder);
        var paths = fonts.ToDictionary(f => f.Index, f => Path.Combine(fontsFolder, $"{f.Index}.font"));
        // Без единой дорожки ffmpeg в конце сообщает об ошибке, но вложения к этому времени уже сохранены.
        foreach (var file in fonts.GroupBy(f => f.External?.Path ?? job.Source.Path))
        {
            await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                [
                    "-nostdin", "-y", "-v", "error",
                    .. file.SelectMany(f => new[]
                    {
                        $"-dump_attachment:{f.External?.StreamIndex ?? f.Index}", FfmpegTools.FileUrl(paths[f.Index]),
                    }),
                    "-i", FfmpegTools.FileUrl(file.Key), "-t", "0", "-f", "null", "-",
                ],
                _ => { },
                cancellationToken).ConfigureAwait(false);
        }

        // Без шрифта буквы нарисуются обычным, поэтому неудача здесь работу не останавливает.
        foreach (var (index, path) in paths.Where(p => File.Exists(p.Value)))
        {
            files[index] = path;
        }
    }

    /// <summary>Жалуется ли ffmpeg на исходник: на его чтение или распаковку, а не на кодирование и запись.</summary>
    internal static bool IsSourceDamaged(string log) => SourceError().IsMatch(log);

    // У x265 свой журнал («x265 [error]: …»): такие строки не начинаются со скобки и сюда не попадают.
    [GeneratedRegex(@"^(?!\[(?:libx26|libsvt|libvpx|libopus|libmp3lame|libvorbis|libtheora|vob|out#|[vas]ost#|enc:|\w+_(?:nvenc|amf|qsv)))(?:\[[^\]]*\] )*\[error\]", RegexOptions.Multiline)]
    private static partial Regex SourceError();

    /// <summary>Определяет причину по сообщениям FFmpeg: кодом завершения он её не передаёт.</summary>
    public static ConversionError ErrorFromLog(string log)
    {
        (string Text, ConversionError Error)[] signs =
        [
            ("No space left on device", ConversionError.DiskFull),
            ("Permission denied", ConversionError.AccessDenied),
            ("Unknown encoder", ConversionError.EncoderFailed),
            ("Error while opening encoder", ConversionError.EncoderFailed),
            ("Could not find tag for codec", ConversionError.TrackNotSupported),
            ("are supported for WebM", ConversionError.TrackNotSupported),
            ("Subtitle encoding currently only possible", ConversionError.TrackNotSupported),
            ("not currently supported in container", ConversionError.TrackNotSupported),
            ("moov atom not found", ConversionError.InputDamaged),
            ("Invalid data found when processing input", ConversionError.InputDamaged),
        ];
        return signs.FirstOrDefault(s => log.Contains(s.Text, StringComparison.OrdinalIgnoreCase)).Error;
    }

    private static void CheckPaths(ConversionJob job, string output)
    {
        if (!job.Source.Files.All(File.Exists))
        {
            throw new ConversionException(ConversionError.InputNotFound);
        }

        if (job.Source.Files.Any(f => string.Equals(Path.GetFullPath(f), output, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ConversionException(ConversionError.OutputIsInput);
        }

        if (!job.Overwrite && job.SubtitleFiles.Select(f => f.Path).Prepend(output).Any(File.Exists))
        {
            throw new ConversionException(ConversionError.OutputExists);
        }
    }

    /// <returns>Под каким именем файл сохранён.</returns>
    private static string Publish(string temporary, string output, bool overwrite)
    {
        try
        {
            File.Move(temporary, output, overwrite);
            return output;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && File.Exists(output) && File.Exists(temporary))
        {
            // Старый файл открыт в плеере, или файл с таким именем появился, пока шла работа. Часы кодирования не выбрасываем.
            var stem = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output));
            var free = Enumerable.Range(2, int.MaxValue - 2).Select(n => $"{stem} ({n}){Path.GetExtension(output)}").First(p => !File.Exists(p));
            File.Move(temporary, free);
            return free;
        }
    }

    // Самая длинная из выбранных дорожек: если длинный звук убрали, результат законно короче исходника.
    private static TimeSpan? ExpectedDuration(ConversionJob job)
    {
        var chosen = job.Source.Tracks
            .Where(t => t.Kind is TrackKind.Video or TrackKind.Audio && job.Tracks.Any(p => p.SourceIndex == t.Index))
            .ToList();
        return chosen.Count > 0 && chosen.All(t => t.Duration is not null)
            ? chosen.Max(t => t.Duration)
            : job.Source.Duration;
    }

    private static bool IsShorter(TimeSpan actual, TimeSpan? expected)
    {
        if (expected is not { } total)
        {
            return false;
        }

        var tolerance = TimeSpan.FromSeconds(Math.Max(1, total.TotalSeconds * 0.02));
        return actual < total - tolerance;
    }

    private static async Task DeleteAsync(string path)
    {
        // Сразу после остановки ffmpeg файл может держать антивирус: обычно меньше 0,1 с, но на занятом компьютере и несколько секунд.
        var time = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (time.Elapsed > TimeSpan.FromSeconds(10))
                {
                    return;
                }

                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }
}
