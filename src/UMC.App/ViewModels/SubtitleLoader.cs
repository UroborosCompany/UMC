// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using SubtitleFile = UMC.Core.Subtitles.SubtitleFile;

namespace UMC.App.ViewModels;

/// <summary>Читает субтитры из файлов и из видео, а об ошибках и вопросах говорит в диалогах.</summary>
public sealed class SubtitleLoader(AppServices app)
{
    /// <summary>Читает файл и при необходимости спрашивает частоту кадров.</summary>
    /// <returns>null, если файл не прочитан; об ошибке уже сказано.</returns>
    public async Task<SubtitleFile?> ReadFileAsync(string path, TextEncoding? encoding)
    {
        try
        {
            var file = await Task.Run(() => SubtitleFiles.Read(path, encoding));
            if (file.NeedsFrameRate)
            {
                if (await AskRateAsync(file.FormatName) is not { } rate)
                {
                    return null;
                }

                file = await Task.Run(() => SubtitleFiles.Read(path, encoding, rate));
            }

            if (file.UnreadLines > 0)
            {
                app.Show(Texts.Fill(Strings.SubUnread, file.UnreadLines));
            }

            return file;
        }
        catch (Exception e) when (e is SubtitleException or IOException or UnauthorizedAccessException)
        {
            await TellAsync(Texts.Fill(Strings.SubOpenError, Path.GetFileName(path)), Texts.Error(e));
            return null;
        }
    }

    /// <summary>Спрашивает частоту кадров.</summary>
    /// <returns>null, если пользователь передумал.</returns>
    public async Task<double?> AskRateAsync(string format)
    {
        var rates = new Picker(BatchViewModel.Rates(), SubtitleContent.DefaultFrameRate);
        var answer = await app.AskAsync(new DialogViewModel(Strings.RateTitle) { Message = Texts.Fill(Strings.RateText, format), Options = rates }
            .With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true));
        return answer == "ok" ? (double?)rates.Value : null;
    }

    /// <summary>Достаёт из видео текстовую дорожку. Чтение длинного файла можно остановить.</summary>
    /// <returns>null, если пользователь остановил чтение.</returns>
    public async Task<SubtitleContent?> ExtractAsync(MediaInfo media, MediaTrack track)
    {
        using var cancellation = new CancellationTokenSource();
        var file = Path.GetFileName(media.Path);
        var dialog = new DialogViewModel(Strings.Extracting) { Message = file }.With("cancel", Strings.Cancel);
        var progress = new Progress<double>(p => dialog.Message = Texts.Fill(Strings.ExtractProgress, file, Texts.Percent(p)));
        var extraction = new SubtitleExtractor(app.Tools).ExtractAsync(media, track, progress, cancellation.Token);

        // Короткое видео читается мгновенно, окно только мелькнуло бы.
        if (await Task.WhenAny(extraction, Task.Delay(400)) != extraction)
        {
            _ = extraction.ContinueWith(_ => dialog.Finish("done"), TaskScheduler.FromCurrentSynchronizationContext());
            if (await app.AskAsync(dialog) != "done")
            {
                await cancellation.CancelAsync();
            }
        }

        try
        {
            return await extraction;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public Task TellAsync(string title, string text) =>
        app.AskAsync(new DialogViewModel(title) { Message = text }.With("ok", Strings.Close, isPrimary: true));

    public static string TrackName(MediaInfo media, MediaTrack track) =>
        Texts.Language(track.Language) is { } language ? Texts.Capital(language)
        : track.Title ?? Texts.Fill(Strings.TrackNumber, media.Tracks.Where(t => t.Kind == track.Kind).TakeWhile(t => t != track).Count() + 1);

    public static string Describe(MediaTrack track)
    {
        var codec = track.Codec == "subrip" ? SubtitleKind.SubRip.Name : Texts.Codec(track.Codec);
        return Texts.Join(
            track.IsTextSubtitle ? codec : Texts.Fill(Strings.ExtractPictures, codec),
            track.LineCount is { } count ? $"{Texts.Number(count)} {Texts.Form(Strings.LinesForms, count)}" : null,
            Texts.Language(track.Language) is null ? null : track.Title,
            track.IsForced ? Strings.TrackForced : null,
            track.IsDefault ? Strings.TrackDefault : null);
    }
}
