// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Файл в списке конвертера вместе с планом на него.</summary>
public sealed partial class FileViewModel : ObservableObject
{
    private int? _defaultAudio;

    public FileViewModel(MediaInfo media, ConverterViewModel owner)
    {
        Media = media;
        Owner = owner;
        Name = Path.GetFileName(media.Path);
        Video = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);
        Duration = media.Duration ?? TimeSpan.Zero;
        Tracks =
        [
            .. media.Tracks
                .Where(t => t.Kind is TrackKind.Video or TrackKind.Audio or TrackKind.Subtitle)
                .Select(t => new TrackViewModel(this, t)),
        ];
        ShowDefault();
    }

    public ConverterViewModel Owner { get; }

    /// <summary>Файл вместе с дорожками, которые добавил пользователь.</summary>
    public MediaInfo Media { get; private set; }
    public MediaTrack? Video { get; }
    public string Name { get; }
    public TimeSpan Duration { get; }
    public string DurationText => Texts.Clock(Duration);
    public ObservableCollection<TrackViewModel> Tracks { get; }

    /// <summary>Настройки только для этого файла; null — общие.</summary>
    public ConversionSettings? Own { get; set; }

    /// <summary>Где остановили просмотр, в секундах.</summary>
    public double Position { get; set; }

    /// <summary>Дорожка, которую слышно в плеере: та, что включится сама, а без неё – первая из тех, что войдут в файл.</summary>
    public MediaTrack? Heard =>
        (Tracks.FirstOrDefault(t => t is { IsAudio: true, IsIncluded: true, IsDefault: true })
            ?? Tracks.FirstOrDefault(t => t is { IsAudio: true, IsIncluded: true }))?.Source;

    /// <summary>Уже в очереди с этими настройками.</summary>
    public bool IsQueued { get; set; }

    public ConversionPlan Plan { get; private set; } = null!;
    public ConversionEstimate Estimate { get; private set; } = null!;
    public string WantedCodec { get; private set; } = "";
    public bool WillEncodeVideo => Plan.Device is not null;

    [ObservableProperty]
    public partial Bitmap? Image { get; set; }

    [ObservableProperty]
    public partial string Info { get; private set; } = "";

    [ObservableProperty]
    public partial string Outcome { get; private set; } = "";

    [ObservableProperty]
    public partial IconKind OutcomeIcon { get; private set; }

    [ObservableProperty]
    public partial Tone OutcomeTone { get; private set; }

    public void Update(ConversionPlanner planner, ConversionEstimator estimator, ConversionSettings settings, int turn)
    {
        Plan = planner.Plan(Media, settings, Tracks.ToDictionary(t => t.Index, t => t.Choice), _defaultAudio, turn);
        Estimate = estimator.Estimate(Plan);
        WantedCodec = settings.VideoCodec is { } wanted ? Texts.Name(wanted) : "";

        Info = Texts.Join(
            Texts.FileKind(Media.Path),
            Video is { Width: { } width, Height: { } height } ? Texts.Resolution(width, height) : null,
            Texts.Size(Media.Size),
            Own is null ? null : Strings.OwnSettings);

        var length = Texts.Length(Estimate.Time);
        var encoded = Plan.Tracks.Select(t => t.Plan).OfType<EncodeVideo>().FirstOrDefault();
        var hasVideo = Plan.Tracks.Any(t => t is { Source.Kind: TrackKind.Video, Plan: not null });
        (OutcomeTone, OutcomeIcon, Outcome) =
            IsQueued ? (Tone.Good, IconKind.Check, Strings.InQueue)
            : !Plan.CanStart ? (Tone.Bad, IconKind.Stopped, Texts.Fill(Strings.NotFor, Texts.Name(settings.Container)))
            : encoded is not null
                ? (Tone.Warn, DeviceIcon(encoded.Device), Texts.Join(Texts.Name(encoded.Codec), Texts.Name(encoded.Device), length))
            : hasVideo ? (Tone.Good, IconKind.Bolt, Texts.Fill(Strings.NoEncodingIn, length))
            : (Tone.Good, IconKind.Audio, Texts.Fill(Strings.OnlyAudioIn, length));

        foreach (var track in Tracks)
        {
            // Пока дорожки возвращаются по одной, части из них в плане ещё нет.
            if (Plan.Tracks.FirstOrDefault(t => t.Source.Index == track.Index) is { } plan)
            {
                track.Update(plan, settings, Estimate.VideoKbps);
            }
        }
    }

    public static IconKind DeviceIcon(VideoDevice device) => device == VideoDevice.Cpu ? IconKind.Chip : IconKind.Card;

    public void OnTracksChanged() => Owner.OnTracksChanged(this);

    public void ChooseDefault(TrackViewModel? track)
    {
        _defaultAudio = track?.Index;
        ShowDefault();
        OnTracksChanged();
    }

    /// <summary>Добавляет дорожку из другого файла.</summary>
    /// <param name="text">Содержимое текстовых субтитров.</param>
    /// <param name="instead">Дорожка, вместо которой она нужна: останется в списке, но в файл не войдёт.</param>
    public TrackViewModel Insert(MediaTrack track, SubtitleContent? text, TrackViewModel? instead)
    {
        // Без замены дорожка встаёт после последней такой же: так она окажется на привычном месте.
        var after = instead ?? Tracks.LastOrDefault(t => t.Source.Kind == track.Kind) ?? Tracks.LastOrDefault();
        Media = Media.With(track, after?.Index);
        var added = new TrackViewModel(this, Media.Tracks.MaxBy(t => t.Index)!) { Text = text };
        Tracks.Insert(after is null ? 0 : Tracks.IndexOf(after) + 1, added);
        if (instead is not null)
        {
            instead.IsIncluded = false;
        }

        if (added.IsAudio && (instead is { IsDefault: true } || !Tracks.Any(t => t is { IsAudio: true, IsDefault: true })))
        {
            _defaultAudio = added.Index;
        }

        ShowDefault();
        OnTracksChanged();
        return added;
    }

    public void Remove(TrackViewModel track)
    {
        Media = Media.Without(track.Index);
        Tracks.Remove(track);
        if (_defaultAudio == track.Index)
        {
            _defaultAudio = null;
        }

        ShowDefault();
        OnTracksChanged();
    }

    public void Change(TrackViewModel track, MediaTrack source)
    {
        Media = Media.Change(source);
        track.Source = source;
        OnTracksChanged();
    }

    /// <summary>Состояние дорожек, чтобы вернуть его после отмены.</summary>
    public Action Remember()
    {
        var (media, chosen) = (Media, _defaultAudio);
        var tracks = Tracks.Select(t => (Track: t, t.Source, t.IsIncluded)).ToList();
        return () =>
        {
            (Media, _defaultAudio) = (media, chosen);
            Tracks.Clear();
            foreach (var (track, source, isIncluded) in tracks)
            {
                track.Source = source;
                Tracks.Add(track);
                track.IsIncluded = isIncluded;
            }

            ShowDefault();
            OnTracksChanged();
        };
    }

    private void ShowDefault()
    {
        var index = _defaultAudio ?? (Media.Tracks.FirstOrDefault(t => t is { Kind: TrackKind.Audio, IsDefault: true, IsForeign: false })
            ?? Media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio))?.Index;
        foreach (var track in Tracks)
        {
            track.IsDefault = track.Index == index;
        }
    }
}
