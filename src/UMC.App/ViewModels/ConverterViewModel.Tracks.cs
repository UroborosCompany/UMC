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

/// <summary>Дорожки из других файлов: добавить, заменить, переименовать, сдвинуть.</summary>
public sealed partial class ConverterViewModel
{
    private static readonly string[] AudioExtensions =
    [
        ".mka", ".aac", ".ac3", ".eac3", ".m4a", ".mp3", ".flac", ".dts", ".dtshd", ".thd", ".opus", ".ogg", ".oga", ".wav", ".wma",
        ".mp2", ".aif", ".aiff", ".ape", ".wv", ".tta",
    ];

    // Эти субтитры состоят из картинок: редактор их не откроет, а в MKV они поместятся как есть.
    private static readonly string[] PictureExtensions = [".sup", ".idx", ".mks"];

    // «Вернуть» возвращает все дорожки файла, поэтому после следующей правки прежняя кнопка не нужна.
    private Action? _hideUndo;

    [RelayCommand]
    private Task AddAudio() => PickTrackAsync(TrackKind.Audio, null);

    [RelayCommand]
    private Task AddSubtitles() => PickTrackAsync(TrackKind.Subtitle, null);

    [RelayCommand]
    private Task ReplaceTrack(TrackViewModel track) => PickTrackAsync(track.Source.Kind, track);

    [RelayCommand]
    private void RemoveTrack(TrackViewModel track)
    {
        var file = Selected!;
        var undo = file.Remember();
        file.Remove(track);
        ShowUndo(Texts.Fill(Strings.TrackRemoved, track.Source.ForeignName), undo);
    }

    /// <summary>Язык, название и сдвиг дорожки.</summary>
    [RelayCommand]
    private async Task EditTrack(TrackViewModel track)
    {
        var file = Selected!;
        var body = new TrackEditViewModel(track.Source);
        var answer = await _app.AskAsync(new DialogViewModel(track.Name) { Message = track.Source.ForeignName, Body = body }
            .With("cancel", Strings.Cancel).With("ok", Strings.Apply, isPrimary: true, body.Check));
        if (answer != "ok" || !file.Tracks.Contains(track))
        {
            return;
        }

        _hideUndo?.Invoke();
        var delay = body.Delay ?? TimeSpan.Zero;
        file.Change(track, track.Source with
        {
            Language = (string?)body.Language.Value,
            Title = string.IsNullOrWhiteSpace(body.Title) ? null : body.Title.Trim(),
            IsRenamed = true,
            Delay = delay,
            Added = track.Text is { } text ? Prepare(text, track.Source.ForeignName!, delay) : null,
        });
    }

    private async Task PickTrackAsync(TrackKind kind, TrackViewModel? instead)
    {
        var isAudio = kind == TrackKind.Audio;
        var folder = await _app.Storage!.TryGetFolderFromPathAsync(Path.GetDirectoryName(Selected!.Media.Path)!);
        var extensions = isAudio
            ? AudioExtensions.Concat(VideoExtensions)
            : SubtitleKind.Extensions.Concat(PictureExtensions).Order().Concat(VideoExtensions).Distinct();
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = isAudio ? Strings.ChooseAudio : Strings.ChooseSubtitles,
            SuggestedStartLocation = folder,
            FileTypeFilter =
            [
                new FilePickerFileType(isAudio ? Strings.FilterAudio : Strings.FilterSubtitles) { Patterns = [.. extensions.Select(e => "*" + e)] },
                new FilePickerFileType(Strings.FilterAll) { Patterns = ["*"] },
            ],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await InsertTrackAsync(path, kind, instead);
        }
    }

    /// <summary>Берёт дорожку из другого файла и добавляет её к выбранному.</summary>
    /// <param name="instead">Какую дорожку она заменит; null – никакую.</param>
    public async Task InsertTrackAsync(string path, TrackKind kind, TrackViewModel? instead = null)
    {
        var file = Selected!;
        if (await ReadTrackAsync(path, kind) is not var (track, text) || !Files.Contains(file))
        {
            return;
        }

        if (instead is not null)
        {
            // Язык заменённой дорожки обычно подходит и новой.
            track = track with { Language = track.Language ?? instead.Source.Language };
        }

        var undo = file.Remember();
        file.Insert(track, text, instead);
        ShowUndo(Texts.Fill(instead is null ? Strings.TrackAdded : Strings.TrackReplaced, Path.GetFileName(path)), undo);
    }

    /// <returns>Дорожка и текст субтитров; null, если её нет, она не читается или пользователь передумал.</returns>
    private async Task<(MediaTrack Track, SubtitleContent? Text)?> ReadTrackAsync(string path, TrackKind kind)
    {
        // Субтитры с DVD лежат в двух файлах, и читать нужно тот, где записано время.
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".sub" && Path.ChangeExtension(path, ".idx") is var index && File.Exists(index))
        {
            (path, extension) = (index, ".idx");
        }

        var name = Path.GetFileName(path);
        if (kind == TrackKind.Subtitle && !MediaExtensions.Contains(extension) && !PictureExtensions.Contains(extension))
        {
            return await _loader.ReadFileAsync(path, null) is { } subtitles ? Text(subtitles.Content, subtitles.Content.DetectLanguage(), null) : null;
        }

        MediaInfo media;
        try
        {
            media = await _app.Reader.ReadAsync(path);
        }
        catch (Exception e) when (e is MediaReadException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            await _loader.TellAsync(
                Texts.Fill(Strings.SubOpenError, name),
                e is MediaReadException ? Texts.Error(ConversionError.InputDamaged) : Texts.Error(e));
            return null;
        }

        var tracks = media.Tracks.Where(t => t.Kind == kind).ToList();
        if (tracks.Count == 0)
        {
            await _loader.TellAsync(
                Texts.Fill(Strings.SubOpenError, name),
                kind == TrackKind.Audio ? Strings.NoAudioIn : Strings.NoSubtitlesIn);
            return null;
        }

        var track = tracks[0];
        if (tracks.Count > 1)
        {
            var options = new Picker(
                tracks.Select(t => new Choice(t, SubtitleLoader.TrackName(media, t))
                {
                    Note = kind == TrackKind.Audio ? Texts.Details(t) : Texts.Join(Texts.Codec(t.Codec), t.Title),
                }),
                tracks.Find(t => t.IsDefault) ?? track);
            var answer = await _app.AskAsync(new DialogViewModel(Strings.ChooseTrack) { Message = name, Options = options }
                .With("cancel", Strings.Cancel).With("ok", Strings.Choose, isPrimary: true));
            if (answer != "ok")
            {
                return null;
            }

            track = (MediaTrack)options.Value!;
        }

        if (!track.IsTextSubtitle)
        {
            return (track with { External = new ExternalTrack(path, track.Index), IsDefault = false }, null);
        }

        try
        {
            return await _loader.ExtractAsync(media, track) is { } content ? Text(content, track.Language ?? content.DetectLanguage(), track.Title) : null;
        }
        catch (Exception e) when (e is SubtitleException or ConversionException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            await _loader.TellAsync(
                Texts.Fill(Strings.ExtractError, name),
                e is ConversionException conversion ? Texts.Error(conversion.Error) : Texts.Error(e));
            return null;
        }

        (MediaTrack, SubtitleContent?) Text(SubtitleContent content, string? language, string? title)
        {
            var added = Prepare(content, name, TimeSpan.Zero);
            return (new MediaTrack { Index = 0, Kind = kind, Codec = added.Codec, Language = language, Title = title, Added = added }, content);
        }
    }

    private void ShowUndo(string text, Action undo)
    {
        _hideUndo?.Invoke();
        _hideUndo = _app.Show(text, Strings.Undo, undo);
    }

    private static AddedSubtitle Prepare(SubtitleContent content, string name, TimeSpan delay)
    {
        // Строки, которые после сдвига закончились бы раньше начала видео, не нужны.
        var kept = content with { Lines = [.. content.Lines.Where(l => l.End + delay > TimeSpan.Zero)] };
        return SubtitleEmbedding.Prepare(kept.Shift(delay), name, keepStyles: true);
    }
}
