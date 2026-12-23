// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Файл в списке конвертера вместе с планом на него.</summary>
public sealed partial class FileViewModel : ObservableObject
{
    private readonly Action<FileViewModel> _tracksChanged;
    private int? _defaultAudio;

    public FileViewModel(MediaInfo media, Action<FileViewModel> tracksChanged)
    {
        Media = media;
        _tracksChanged = tracksChanged;
        Name = Path.GetFileName(media.Path);
        Video = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);
        Duration = media.Duration ?? TimeSpan.Zero;
        Tracks =
        [
            .. media.Tracks
                .Where(t => t.Kind is TrackKind.Video or TrackKind.Audio or TrackKind.Subtitle)
                .Select(t => new TrackViewModel(this, t)),
        ];
        var audio = media.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        ShowDefault((audio.Find(t => t.IsDefault) ?? audio.FirstOrDefault())?.Index);
    }

    public MediaInfo Media { get; }
    public MediaTrack? Video { get; }
    public string Name { get; }
    public TimeSpan Duration { get; }
    public string DurationText => Texts.Clock(Duration);
    public IReadOnlyList<TrackViewModel> Tracks { get; }

    /// <summary>Настройки только для этого файла; null — общие.</summary>
    public ConversionSettings? Own { get; set; }

    /// <summary>Кадр для просмотра, от 0 до 1.</summary>
    public double Position { get; set; } = 0.38;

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
            track.Update(Plan.Tracks.First(t => t.Source.Index == track.Index), settings, Estimate.VideoKbps);
        }
    }

    public static IconKind DeviceIcon(VideoDevice device) => device == VideoDevice.Cpu ? IconKind.Chip : IconKind.Card;

    public void OnTracksChanged() => _tracksChanged(this);

    public void ChooseDefault(TrackViewModel track)
    {
        _defaultAudio = track.Index;
        ShowDefault(track.Index);
        OnTracksChanged();
    }

    private void ShowDefault(int? index)
    {
        foreach (var track in Tracks)
        {
            track.IsDefault = track.Index == index;
        }
    }
}
