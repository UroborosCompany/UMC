// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Text;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using UMC.Core.Subtitles;

namespace UMC.Core.Conversion;

/// <summary>Сборка ролика из кусков: каждый кусок делается отдельно, затем они склеиваются без нового сжатия картинки.</summary>
public sealed partial class MediaConverter
{
    // Какую часть хода занимают сами куски. Остаток – склейка.
    private const double CutShare = 0.55;
    private const double EncodeShare = 0.97;
    private const double MixShare = 0.06;

    private async Task<ConversionResult> AssembleAsync(
        ConversionJob job,
        Montage montage,
        string output,
        IProgress<ConversionProgress>? progress,
        bool fellBack,
        PauseSwitch? pause,
        CancellationToken cancellationToken)
    {
        // Временные файлы лежат рядом с результатом, как и при обычном преобразовании.
        var prefix = Path.Combine(Path.GetDirectoryName(output)!, $"UMC-{Guid.NewGuid().ToString("N")[..8]}");
        var temporary = prefix + ".part";
        List<string> files = [temporary];
        var log = new StringBuilder();
        pause ??= new PauseSwitch();

        string NewFile(string name)
        {
            var path = $"{prefix}.{name}";
            _files.Add(path);
            files.Add(path);
            return path;
        }

        async Task<TimeSpan> RunAsync(IEnumerable<string> arguments, TimeSpan expected, Action<ConversionProgress> report)
        {
            var parser = new ProgressParser(expected);
            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                arguments,
                line =>
                {
                    if (parser.Add(line) is { } state)
                    {
                        report(state);
                    }
                },
                cancellationToken,
                pause).ConfigureAwait(false);
            if (result.Log.Length > 0)
            {
                log.AppendLine(result.Log);
            }

            if (result.ExitCode != 0)
            {
                throw new ConversionException(ErrorFromLog(result.Log), result.Log);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return parser.Position;
        }

        try
        {
            _files.Add(temporary);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            TimeSpan position;
            if (job.IsMontageCopied)
            {
                montage = await SnapAsync(montage, cancellationToken).ConfigureAwait(false);
                position = await CopyPiecesAsync().ConfigureAwait(false);
            }
            else
            {
                position = await EncodePiecesAsync().ConfigureAwait(false);
            }

            var published = Publish(temporary, output, job.Overwrite);
            return new ConversionResult(
                published,
                new FileInfo(published).Length,
                IsShorter(position, montage.Length),
                IsSourceDamaged(log.ToString()),
                fellBack,
                log.ToString());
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
            await _files.RemoveAsync(files).ConfigureAwait(false);
        }

        async Task<TimeSpan> CopyPiecesAsync()
        {
            var reader = new KeyframeReader(tools);
            // Одному куску склейка не нужна: он сразу пишется в готовый файл.
            if (montage.Clips.Count == 1)
            {
                var end = await reader.EndAsync(montage.Clips[0].Source, montage.Clips[0].End, cancellationToken).ConfigureAwait(false);
                var texts = await WriteSubtitlesAsync([TimeSpan.Zero]).ConfigureAwait(false);
                return await RunAsync(MontageCommand.CopyPiece(job, montage.Clips[0], end, temporary, texts), montage.Length, p => Report(p, 0, 1, TimeSpan.Zero)).ConfigureAwait(false);
            }

            List<(string Path, TimeSpan Length)> pieces = [];
            List<TimeSpan> starts = [];
            var done = TimeSpan.Zero;
            for (var i = 0; i < montage.Clips.Count; i++)
            {
                var clip = montage.Clips[i];
                var path = NewFile($"{i}.piece");
                var before = done;
                var end = await reader.EndAsync(clip.Source, clip.End, cancellationToken).ConfigureAwait(false);
                await RunAsync(MontageCommand.CopyPiece(job, clip, end, path, []), clip.Length, p => Report(p, 0, CutShare, before)).ConfigureAwait(false);
                var length = await PieceLengthAsync(path, clip, cancellationToken).ConfigureAwait(false);
                pieces.Add((path, length));
                starts.Add(done);
                done += length;
            }

            return await JoinAsync(pieces, await WriteSubtitlesAsync(starts).ConfigureAwait(false), CutShare).ConfigureAwait(false);
        }

        async Task<TimeSpan> EncodePiecesAsync()
        {
            var plan = job.Tracks.OfType<EncodeVideo>().Single();
            var rate = job.Source.Tracks.Single(t => t.Index == plan.SourceIndex).FrameRate ?? 25;
            List<(string Path, TimeSpan Length)> pieces = [];
            var done = TimeSpan.Zero;
            long frames = 0, size = 0;
            var share = montage.IsLayered ? EncodeShare - MixShare : EncodeShare;
            foreach (var part in MontageGraph.Split(montage, rate))
            {
                var path = NewFile($"{pieces.Count}.piece");
                var length = TimeSpan.FromSeconds(part.Frames / rate);
                var (before, framesBefore, sizeBefore) = (done, frames, size);
                await RunAsync(
                    MontageCommand.EncodePiece(job, montage, part, rate, path),
                    length,
                    p => Report(p with { Frame = framesBefore + p.Frame, Size = sizeBefore + p.Size }, 0, share, before)).ConfigureAwait(false);
                pieces.Add((path, length));
                done += length;
                frames += part.Frames;
                size += new FileInfo(path).Length;
            }

            var starts = Enumerable.Range(0, montage.Clips.Count).Select(montage.StartOf).ToList();
            var sounds = montage.IsLayered ? await MixAsync().ConfigureAwait(false) : [];
            return await JoinAsync(pieces, await WriteSubtitlesAsync(starts).ConfigureAwait(false), EncodeShare, sounds).ConfigureAwait(false);
        }

        // Сводит звук всех дорожек: по файлу на каждую звуковую дорожку результата.
        async Task<IReadOnlyList<string>> MixAsync()
        {
            List<string> sounds = [];
            var tracks = MontageCommand.Sounds(job).Select(s => (s.Layout, Pieces: SoundMix.Pieces(montage, s.Main))).ToList();
            var steps = tracks.Sum(t => t.Pieces.Count <= SoundMix.Most ? 1 : 1 + t.Pieces.Chunk(SoundMix.Most).Count());
            var step = 0;
            foreach (var (layout, pieces) in tracks)
            {
                var ready = NewFile($"{sounds.Count}.sound");
                if (pieces.Count <= SoundMix.Most)
                {
                    await RunMixAsync(MontageCommand.MixSound(montage, pieces, montage.Length, layout, ready, montage.Duck)).ConfigureAwait(false);
                }
                else
                {
                    List<string> parts = [];
                    foreach (var some in pieces.Chunk(SoundMix.Most))
                    {
                        parts.Add(NewFile($"{sounds.Count}-{parts.Count}.sound"));
                        await RunMixAsync(MontageCommand.MixSound(null, some, montage.Length, layout, parts[^1], montage.Duck)).ConfigureAwait(false);
                    }

                    await RunMixAsync(MontageCommand.JoinSounds(montage, parts, ready)).ConfigureAwait(false);
                }

                sounds.Add(ready);
            }

            return sounds;

            Task<TimeSpan> RunMixAsync(IReadOnlyList<string> arguments)
            {
                var from = EncodeShare - MixShare + (MixShare * step++ / steps);
                return RunAsync(arguments, montage.Length, p => Report(p, from, MixShare / steps, TimeSpan.Zero));
            }
        }

        async Task<TimeSpan> JoinAsync(List<(string Path, TimeSpan Length)> pieces, IReadOnlyList<MontageText> texts, double share, IReadOnlyList<string>? sounds = null)
        {
            var list = NewFile("list");
            await File.WriteAllTextAsync(list, MontageCommand.List(pieces), cancellationToken).ConfigureAwait(false);
            return await RunAsync(MontageCommand.Join(job, montage, list, temporary, texts, sounds ?? []), montage.Length, p => Report(p, share, 1 - share, TimeSpan.Zero))
                .ConfigureAwait(false);
        }

        void Report(ConversionProgress state, double from, double share, TimeSpan before)
        {
            var position = before + state.Position;
            var total = montage.Length;
            var left = total > position ? total - position : TimeSpan.Zero;
            progress?.Report(state with
            {
                Position = position < total ? position : total,
                Fraction = total > TimeSpan.Zero ? Math.Min(1, from + (share * Math.Min(1, position / total))) : null,
                Remaining = state.Speed is { } speed ? left / speed : null,
                FellBackToCpu = fellBack,
            });
        }

        async Task<IReadOnlyList<MontageText>> WriteSubtitlesAsync(IReadOnlyList<TimeSpan> starts)
        {
            List<MontageText> texts = [];
            var kept = MontagePlanner.KeptSubtitles(montage, job.IsMontageCopied);
            foreach (var track in job.Source.Tracks.Where(t => t.IsTextSubtitle && job.Tracks.Any(p => p.SourceIndex == t.Index)))
            {
                var number = job.Source.Tracks.Where(t => t.Kind == TrackKind.Subtitle).TakeWhile(t => t != track).Count();
                var content = await GatherAsync(montage, kept[number], track.Codec == "ass" ? SubtitleKind.Ass : SubtitleKind.SubRip, starts, cancellationToken)
                    .ConfigureAwait(false);
                if (content is not null)
                {
                    var path = NewFile($"{track.Index}.text");
                    await File.WriteAllTextAsync(path, content.ToText(""), cancellationToken).ConfigureAwait(false);
                    texts.Add(new MontageText(track, path));
                }
            }

            return texts;
        }
    }

    /// <summary>Сдвигает начало каждого куска назад, к ключевому кадру.</summary>
    private async Task<Montage> SnapAsync(Montage montage, CancellationToken cancellationToken)
    {
        var reader = new KeyframeReader(tools);
        List<MontageClip> clips = [];
        foreach (var clip in montage.Clips)
        {
            clips.Add(clip with { Start = await reader.BeforeAsync(clip.Source, clip.Start, cancellationToken).ConfigureAwait(false) });
        }

        return montage with { Clips = clips };
    }

    /// <summary>Настоящая длина скопированного куска: последние кадры идут не по порядку, и он бывает чуть длиннее заказанного.</summary>
    private async Task<TimeSpan> PieceLengthAsync(string path, MontageClip clip, CancellationToken cancellationToken)
    {
        double start = 0, end = 0;
        await ExternalProcess.RunAsync(
            tools.Ffprobe,
            [
                "-v", "error", "-select_streams", "v:0", "-read_intervals", $"{MontageGraph.Number(Math.Max(0, clip.Length.TotalSeconds - 2))}%",
                "-show_entries", "packet=pts_time:format=start_time", "-of", "default=nw=1", FfmpegTools.FileUrl(path),
            ],
            line =>
            {
                var parts = line.Split('=');
                if (parts.Length == 2 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    (start, end) = parts[0] == "start_time" ? (value, end) : (start, Math.Max(end, value));
                }
            },
            cancellationToken).ConfigureAwait(false);
        var length = end + (1 / (clip.Video.FrameRate ?? 25)) - start;
        return length > 0 ? TimeSpan.FromSeconds(length) : clip.Length;
    }

    /// <summary>Собирает субтитры со всех кусков в одну дорожку.</summary>
    /// <param name="number">Номер дорожки среди субтитров.</param>
    /// <returns>null, если в кусках нет ни одной строки.</returns>
    private async Task<SubtitleContent?> GatherAsync(
        Montage montage,
        int number,
        SubtitleKind kind,
        IReadOnlyList<TimeSpan> starts,
        CancellationToken cancellationToken)
    {
        // Строка могла начаться раньше куска.
        var early = TimeSpan.FromSeconds(20);
        SubtitleContent? all = null;
        var extractor = new SubtitleExtractor(tools);
        for (var i = 0; i < montage.Clips.Count; i++)
        {
            var clip = montage.Clips[i];
            if (clip.Subtitles.ElementAtOrDefault(number) is not { IsTextSubtitle: true } track)
            {
                continue;
            }

            var from = clip.Start > early ? clip.Start - early : TimeSpan.Zero;
            SubtitleContent content;
            try
            {
                content = (await extractor.ExtractAsync(clip.Source, track, null, cancellationToken, (from, clip.End - from)).ConfigureAwait(false)).ConvertTo(kind);
            }
            catch (SubtitleException)
            {
                // В этой части нет ни одной строки.
                continue;
            }

            var lines = content.Lines
                .Select(l => l with { Start = (l.Start + from - clip.Start) / clip.Speed, End = (l.End + from - clip.Start) / clip.Speed })
                .Where(l => l.End > TimeSpan.FromSeconds(0.05) && l.Start < clip.Length)
                .Select(l => l with
                {
                    Start = starts[i] + (l.Start > TimeSpan.Zero ? l.Start : TimeSpan.Zero),
                    End = starts[i] + (l.End < clip.Length ? l.End : clip.Length),
                });
            all = (all ?? content) with { Lines = [.. all?.Lines ?? [], .. lines] };
        }

        return all is { Lines.Count: > 0 } ? all : null;
    }
}
