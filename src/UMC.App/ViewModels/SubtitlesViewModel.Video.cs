// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Связь с видео: извлечь дорожку в редактор и добавить субтитры в видео.</summary>
public sealed partial class SubtitlesViewModel
{
    /// <summary>Видео, к которому относятся субтитры; null, если оно неизвестно.</summary>
    public string? VideoPath { get; private set; }

    /// <summary>Видео открыл сам пользователь, поэтому оно останется и с другими субтитрами.</summary>
    private bool _isVideoChosen;

    private bool CanEmbed => _document.Content.Lines.Count > 0;

    /// <summary>Открывает в редакторе дорожку видео.</summary>
    public async Task OpenTrackAsync(MediaInfo media, MediaTrack track)
    {
        var file = Path.GetFileName(media.Path);
        if (!track.IsTextSubtitle)
        {
            await TellAsync(Texts.Fill(Strings.ExtractError, file), Texts.Error(new SubtitleException(SubtitleError.Pictures)));
            return;
        }

        if (!await KeepChangesAsync())
        {
            return;
        }

        SubtitleContent? content;
        try
        {
            content = await ExtractAsync(media, track);
        }
        catch (Exception e) when (e is SubtitleException or ConversionException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            await TellAsync(
                Texts.Fill(Strings.ExtractError, file),
                e is ConversionException conversion ? Texts.Error(conversion.Error) : Texts.Error(e));
            return;
        }

        if (content is null)
        {
            return;
        }

        // Имя вида «Фильм.eng.srt» плееры понимают. С единственной дорожкой хватит имени видео.
        var name = Path.GetFileNameWithoutExtension(media.Path);
        if (track.Language is { } language && media.Tracks.Count(t => t.Kind == TrackKind.Subtitle) > 1)
        {
            name += "." + language;
        }

        Load(new Document(content, content, name, null, null, null)
        {
            Folder = Path.GetDirectoryName(media.Path),
            Language = track.Language,
        });
        ShowVideo(media);
        Say(Texts.Fill(Strings.Extracted, TrackName(media, track), file));
    }

    /// <summary>Открывает видео в плеере. Субтитры остаются прежними.</summary>
    public async Task OpenVideoAsync(string path)
    {
        if (await ReadVideoAsync(path, acceptsSound: true) is { } media)
        {
            await OpenVideoAsync(media);
        }
    }

    private async Task OpenVideoAsync(MediaInfo media)
    {
        _isVideoChosen = true;
        ShowVideo(await _app.Reader.WithDurationAsync(media));
        if (_document == _saved && !HasFileOrLines)
        {
            _document = _saved = NewDocument();
            RefreshState();
        }

        Say(Texts.Fill(Strings.SubVideoOpened, Path.GetFileName(media.Path)));
    }

    /// <summary>Готовит плеер к видео, которое лежит рядом с субтитрами.</summary>
    private async void UseVideo(string? path)
    {
        if (path is not null && path == Player.Media?.Path)
        {
            SeekToSelected();
            return;
        }

        VideoPath = path;
        Player.Open(null);
        _ = Wave.ReadAsync();
        if (path is null)
        {
            SeekToSelected();
            return;
        }

        try
        {
            var media = await _app.Reader.WithDurationAsync(await _app.Reader.ReadAsync(path));
            if (VideoPath == path)
            {
                ShowVideo(media);
            }
        }
        catch (Exception e) when (e is MediaReadException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            // Субтитры уже открыты, править их можно и без видео.
            if (VideoPath == path)
            {
                Say(Texts.Fill(Strings.SubVideoFailed, Path.GetFileName(path)));
            }
        }
    }

    private void ShowVideo(MediaInfo media)
    {
        VideoPath = media.Path;
        if (Player.Media?.Path != media.Path)
        {
            Player.Open(media);
            _ = Wave.ReadAsync();
        }

        SeekToSelected();
    }

    [RelayCommand]
    private async Task OpenVideo()
    {
        if (await PickVideoAsync(acceptsSound: true) is { } media)
        {
            await OpenVideoAsync(media);
        }
    }

    [RelayCommand]
    private async Task Extract()
    {
        var media = await ReadVideoAsync(VideoPath) ?? await PickVideoAsync();
        while (media is not null)
        {
            var tracks = media.Tracks.Where(t => t.Kind == TrackKind.Subtitle).ToList();
            var options = tracks.Count == 0 ? null : new Picker(
                tracks.Select(t => new Choice(t, TrackName(media, t)) { Note = Describe(t), IsEnabled = t.IsTextSubtitle }),
                tracks.Find(t => t is { IsTextSubtitle: true, IsDefault: true }) ?? tracks.Find(t => t.IsTextSubtitle));
            var dialog = new DialogViewModel(Strings.ExtractTitle)
            {
                Message = Path.GetFileName(media.Path) + (options is null ? $"\n{Strings.ExtractNone}" : ""),
                Options = options,
            }.With("other", Strings.OtherVideo).With("cancel", Strings.Cancel);
            if (tracks.Exists(t => t.IsTextSubtitle))
            {
                dialog.With("ok", Strings.ExtractOk, isPrimary: true);
            }

            switch (await _app.AskAsync(dialog))
            {
                case "ok":
                    await OpenTrackAsync(media, (MediaTrack)options!.Value!);
                    return;
                case "other":
                    media = await PickVideoAsync() ?? media;
                    break;
                default:
                    return;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanEmbed))]
    private async Task Embed()
    {
        var media = await ReadVideoAsync(VideoPath) ?? await PickVideoAsync();
        // До конца проверки видеокарт выбирать не из чего.
        await _app.Checked;
        while (media is not null)
        {
            var document = _document;
            var body = new EmbedViewModel(_app, media, document.Content, document.FileName, document.Language);
            var answer = await _app.AskAsync(new DialogViewModel(Strings.EmbedTitle)
            {
                Message = Path.GetFileName(media.Path),
                Options = body.Way,
                Body = body,
            }.With("other", Strings.OtherVideo).With("cancel", Strings.Cancel).With("ok", Strings.EmbedOk, isPrimary: true));
            switch (answer)
            {
                case "ok":
                    ShowVideo(media);
                    await EnqueueAsync(body.Plan());
                    return;
                case "other":
                    media = await PickVideoAsync() ?? media;
                    break;
                default:
                    return;
            }
        }
    }

    private async Task EnqueueAsync(ConversionPlan plan)
    {
        var names = _app.NamesForQueue([plan.Source.Path]);
        var wanted = OutputNames.Wanted(plan.Source.Path, _app.Settings.OutputFolder, ContainerRules.Extension(plan.Container));
        var replace = _app.Settings.IfExists == ExistingFile.Replace;
        if (_app.Settings.IfExists == ExistingFile.Ask && names.WouldReplace(wanted))
        {
            var answer = await _app.AskAboutExistingAsync(Path.GetFileName(wanted), 1);
            if (answer is null or "skip")
            {
                return;
            }

            replace = answer == "replace";
        }

        var path = names.Take(wanted, replace, p => plan.SubtitleFilesFor(p).Select(s => s.Path));
        var item = _app.Queue.Add(plan, path, replace);
        _app.Show(Strings.EmbedQueued, Strings.OpenQueue, () =>
        {
            _queue.ShowAll(item);
            _app.GoTo(Section.Queue);
        });
        _queue.OfferImage(plan.Source, await _app.FrameAsync(plan.Source, (plan.Source.Duration ?? TimeSpan.Zero) * 0.38, 320));
    }

    /// <returns>null, если пользователь остановил чтение.</returns>
    private async Task<SubtitleContent?> ExtractAsync(MediaInfo media, MediaTrack track)
    {
        using var cancellation = new CancellationTokenSource();
        var file = Path.GetFileName(media.Path);
        var dialog = new DialogViewModel(Strings.Extracting) { Message = file }.With("cancel", Strings.Cancel);
        var progress = new Progress<double>(p => dialog.Message = Texts.Fill(Strings.ExtractProgress, file, Texts.Percent(p)));
        var extraction = new SubtitleExtractor(_app.Tools).ExtractAsync(media, track, progress, cancellation.Token);

        // Короткое видео читается мгновенно, окно только мелькнуло бы.
        if (await Task.WhenAny(extraction, Task.Delay(400)) != extraction)
        {
            _ = extraction.ContinueWith(_ => dialog.Finish("done"), TaskScheduler.FromCurrentSynchronizationContext());
            if (await _app.AskAsync(dialog) != "done")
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

    private async Task<MediaInfo?> PickVideoAsync(bool acceptsSound = false)
    {
        var folder = (VideoPath ?? _document.File) is { } near && Path.GetDirectoryName(near) is { } directory
            ? await _app.Storage!.TryGetFolderFromPathAsync(directory)
            : null;
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.ChooseVideo,
            SuggestedStartLocation = folder,
            FileTypeFilter =
            [
                new FilePickerFileType(Strings.KindVideo) { Patterns = [.. ConverterViewModel.VideoExtensions.Select(e => "*" + e)] },
                new FilePickerFileType(Strings.FilterAll) { Patterns = ["*"] },
            ],
        });
        return files.Count > 0 ? await ReadVideoAsync(files[0].TryGetLocalPath(), acceptsSound) : null;
    }

    /// <summary>Читает видео, а если не вышло, объясняет почему.</summary>
    /// <param name="acceptsSound">Подойдёт и файл без картинки, например подкаст.</param>
    private async Task<MediaInfo?> ReadVideoAsync(string? path, bool acceptsSound = false)
    {
        if (path is null)
        {
            return null;
        }

        var name = Path.GetFileName(path);
        try
        {
            var media = await _app.Reader.ReadAsync(path);
            if (media.Tracks.Any(t => t.Kind == TrackKind.Video || (acceptsSound && t.Kind == TrackKind.Audio)))
            {
                return media;
            }

            await TellAsync(Strings.ChooseVideo, Texts.Fill(Strings.NoVideoIn, name));
        }
        catch (Exception e) when (e is MediaReadException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            await TellAsync(
                Texts.Fill(Strings.SubOpenError, name),
                e is MediaReadException ? Texts.Error(ConversionError.InputDamaged) : Texts.Error(e));
        }

        return null;
    }

    /// <summary>Ищет рядом видео с тем же именем: к «Фильм.rus.srt» подойдёт «Фильм.mkv».</summary>
    private static string? FindVideo(string subtitles)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(subtitles))!;
        var stem = Path.GetFileNameWithoutExtension(subtitles);
        // «Фильм», «Фильм.rus», «Фильм.rus.forced».
        for (var attempt = 0; attempt < 3 && stem.Length > 0; attempt++)
        {
            var found = ConverterViewModel.VideoExtensions.Select(e => Path.Combine(folder, stem + e)).FirstOrDefault(File.Exists);
            if (found is not null)
            {
                return found;
            }

            if (!Path.HasExtension(stem))
            {
                break;
            }

            stem = Path.GetFileNameWithoutExtension(stem);
        }

        return null;
    }

    private static string TrackName(MediaInfo media, MediaTrack track) =>
        Texts.Language(track.Language) is { } language ? Texts.Capital(language)
        : track.Title ?? Texts.Fill(Strings.TrackNumber, media.Tracks.Where(t => t.Kind == TrackKind.Subtitle).TakeWhile(t => t != track).Count() + 1);

    private static string Describe(MediaTrack track)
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
