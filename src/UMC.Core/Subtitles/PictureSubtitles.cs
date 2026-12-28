// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Ocr;

namespace UMC.Core.Subtitles;

/// <summary>Что получилось из распознавания.</summary>
/// <param name="Content">Субтитры с исходным временем.</param>
/// <param name="Frames">Сколько картинок нашлось в дорожке.</param>
/// <param name="Empty">Сколько картинок не дали текста.</param>
public sealed record OcrResult(SubtitleContent Content, int Frames, int Empty)
{
    /// <summary>Доля картинок, которые распознались.</summary>
    public double Recognised => Frames == 0 ? 0 : (double)(Frames - Empty) / Frames;
}

/// <summary>Субтитры-картинки (Blu-ray, PGS): достаём дорожку, читаем картинки, собираем текст.</summary>
/// <remarks>
/// Распознавание идёт медленно и с ошибками, поэтому результат всегда открывается в редакторе,
/// а не сохраняется молча.
/// </remarks>
public sealed class PictureSubtitles(FfmpegTools tools, IOcrEngine engine)
{
    /// <summary>Разбирает дорожку в текст. Время строк остаётся тем, что было в файле.</summary>
    /// <exception cref="SubtitleException">Дорожка не из картинок.</exception>
    /// <exception cref="ConversionException">FFmpeg не смог прочитать файл.</exception>
    public async Task<OcrResult> RecogniseAsync(
        MediaInfo media,
        MediaTrack track,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!track.IsImageSubtitle)
        {
            throw new SubtitleException(track.IsTextSubtitle ? SubtitleError.Unknown : SubtitleError.Pictures);
        }

        var sup = Path.Combine(Path.GetTempPath(), $"umc-{Guid.NewGuid():N}.sup");
        try
        {
            await ExtractAsync(media, track, sup, progress, cancellationToken).ConfigureAwait(false);
            var length = media.Duration ?? TimeSpan.Zero;
            return await Task.Run(() => Recognise(sup, length, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(sup);
        }
    }

    /// <summary>Забирает дорожку из файла как есть: FFmpeg умеет отдать PGS потоком .sup.</summary>
    private async Task ExtractAsync(
        MediaInfo media,
        MediaTrack track,
        string sup,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(media.Path))
        {
            throw new ConversionException(ConversionError.InputNotFound);
        }

        var parser = new ProgressParser(media.Duration);
        var result = await ExternalProcess.RunAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1",
                "-i", FfmpegTools.FileUrl(media.Path),
                "-map", $"0:{track.Index}", "-c:s", "copy", "-f", "sup", FfmpegTools.FileUrl(sup),
            ],
            line =>
            {
                // Первая половина работы — вынуть картинки из файла.
                if (parser.Add(line)?.Fraction is { } fraction)
                {
                    progress?.Report(fraction / 2);
                }
            },
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new ConversionException(MediaConverter.ErrorFromLog(result.Log), result.Log);
        }
    }

    /// <summary>Читает картинки по порядку и складывает из них строки.</summary>
    private OcrResult Recognise(string sup, TimeSpan length, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var frames = new List<PictureFrame>();
        using (var stream = File.OpenRead(sup))
        {
            frames.AddRange(PgsReader.Read(stream, length));
        }

        var lines = new List<SubtitleLine>();
        var empty = 0;
        for (var i = 0; i < frames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = frames[i];
            var text = engine.ReadAsync(frame.Image, cancellationToken).GetAwaiter().GetResult();
            if (text.Length == 0)
            {
                empty++;
            }
            else
            {
                // Пустое время не бывает: строка должна успеть показаться.
                var end = frame.End > frame.Start ? frame.End : frame.Start + TimeSpan.FromSeconds(1);
                lines.Add(new SubtitleLine(frame.Start, end, text));
            }

            progress?.Report(0.5 + (0.5 * (i + 1) / frames.Count));
        }

        return new OcrResult(new SubtitleContent(SubtitleKind.SubRip, lines), frames.Count, empty);
    }
}
