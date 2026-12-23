// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Дорожка в середине конвертера: что было, что сделать, что получится.</summary>
public sealed partial class TrackViewModel : ObservableObject
{
    private readonly FileViewModel _file;
    private readonly MediaTrack _track;
    private bool _isIncluded = true;
    private TrackAction _action;

    public TrackViewModel(FileViewModel file, MediaTrack track)
    {
        _file = file;
        _track = track;
        var codec = Texts.Codec(track.Codec);
        Name = track.Kind switch
        {
            TrackKind.Video => Texts.Join(Strings.KindVideo, codec),
            TrackKind.Audio => Texts.Join(Strings.KindAudio, Texts.Language(track.Language)),
            _ => Texts.Join(Strings.KindSubtitles, Texts.Language(track.Language)),
        };
        Details = Texts.Details(track);

        var auto = new Choice(TrackAction.Auto, Strings.Auto);
        Choice[] others = track.Kind == TrackKind.Subtitle
            ? [new(TrackAction.Burn, Strings.SubtitlesBurn), new(TrackAction.SideFile, Strings.SideFile)]
            : [new(TrackAction.Copy, Strings.CopyTrack), new(TrackAction.Encode, Strings.EncodeTrack)];
        Action = new Picker([auto, .. others], TrackAction.Auto, value =>
        {
            _action = (TrackAction)value!;
            _file.OnTracksChanged();
        });
    }

    public MediaTrack Source => _track;
    public int Index => _track.Index;
    public string Name { get; }
    public string Details { get; }
    public string TakeText => Texts.Fill(Strings.TakeTrack, Name);
    public bool IsAudio => _track.Kind == TrackKind.Audio;
    public bool IsSubtitle => _track.Kind == TrackKind.Subtitle;

    public Picker Action { get; }

    public TrackChoice Choice => new(_isIncluded, _action);

    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (SetProperty(ref _isIncluded, value))
            {
                _file.OnTracksChanged();
            }
        }
    }

    /// <summary>Эту дорожку плеер включит сама.</summary>
    [ObservableProperty]
    public partial bool IsDefault { get; set; }

    [ObservableProperty]
    public partial bool IsDropped { get; private set; }

    [ObservableProperty]
    public partial Tone Tone { get; private set; }

    [ObservableProperty]
    public partial string Result { get; private set; } = "";

    [ObservableProperty]
    public partial string? Note { get; private set; }

    [ObservableProperty]
    public partial Tone NoteTone { get; private set; }

    /// <summary>Убрать просьбу «Копировать», если из-за неё файл не сделать.</summary>
    public void ForgetCopy()
    {
        if (_action == TrackAction.Copy)
        {
            _action = TrackAction.Auto;
        }
    }

    public void Update(PlannedTrack plan, ConversionSettings settings, int? videoKbps)
    {
        IsDropped = plan.Decision == TrackDecision.Drop;
        Tone = plan.Decision switch
        {
            TrackDecision.Copy => Tone.Good,
            TrackDecision.Drop => Tone.None,
            TrackDecision.Impossible => Tone.Bad,
            _ => Tone.Warn,
        };
        (Result, Note) = Describe(plan, settings.Container, videoKbps);
        NoteTone = plan.Decision != TrackDecision.Drop && plan.Note is PlanNote.FewPlayers or PlanNote.StylesLost or PlanNote.HdrToSdr
            ? Tone.Warn
            : Tone.Dim;

        // Дорожку, которую брать не будут, настраивать незачем.
        var unused = IsDropped && (!_isIncluded || _track.Kind == TrackKind.Video);
        var locked = settings.Mode == ConversionMode.Lossless;
        Action.IsEnabled = !unused && !locked;
        Action.Find(TrackAction.Auto).Text = unused ? Strings.DoNotTake
            : locked ? LockedLabel(plan)
            : _action == TrackAction.Auto ? AutoLabel(plan)
            : Strings.Auto;
        Action.Show(unused || locked ? TrackAction.Auto : _action);
    }

    private static string AutoLabel(PlannedTrack plan) => plan.Decision switch
    {
        TrackDecision.Copy => Strings.AutoCopy,
        TrackDecision.Encode when plan.Plan is EncodeSubtitle { Codec: SubtitleCodec.MovText } => Strings.AutoText,
        TrackDecision.Encode => Texts.Fill(Strings.AutoEncode, NewCodec(plan.Plan!)),
        TrackDecision.Burn => Strings.AutoBurn,
        TrackDecision.SideFile => Strings.AutoSide,
        TrackDecision.Impossible => Strings.CopyTrack,
        _ => Strings.AutoRemove,
    };

    private static string LockedLabel(PlannedTrack plan) => plan.Decision switch
    {
        TrackDecision.Copy => Strings.LockedCopy,
        TrackDecision.Encode when plan.Plan is EncodeSubtitle { Codec: SubtitleCodec.MovText } => Strings.LockedText,
        TrackDecision.Encode => Texts.Fill(Strings.LockedEncode, NewCodec(plan.Plan!)),
        TrackDecision.SideFile => Strings.LockedSide,
        TrackDecision.Impossible => Strings.CopyTrack,
        _ => Strings.DoNotTake,
    };

    private static string NewCodec(TrackPlan plan) => plan switch
    {
        EncodeVideo video => Texts.Name(video.Codec),
        EncodeAudio audio => Texts.Name(audio.Codec),
        EncodeSubtitle subtitle => subtitle.Codec switch
        {
            SubtitleCodec.MovText => Strings.TextFormat,
            SubtitleCodec.WebVtt => "WebVTT",
            _ => subtitle.Codec.ToString().ToUpperInvariant(),
        },
        _ => "",
    };

    private (string Result, string? Note) Describe(PlannedTrack plan, Container container, int? videoKbps)
    {
        var codec = Texts.Codec(_track.Codec);
        switch (plan.Decision)
        {
            case TrackDecision.Impossible:
                var wrong = plan.Note == PlanNote.CodecNotAllowed ? _file.WantedCodec : codec;
                return (Strings.DoesNotFit, Texts.Fill(Strings.CodecNotIn, wrong, Texts.Name(container)));

            case TrackDecision.Drop:
                return (Strings.WillNotEnter, plan.Note switch
                {
                    PlanNote.OnlyOneBurned => Strings.OnlyOneBurned,
                    PlanNote.ImageSubtitles => Strings.ImageSubtitles,
                    PlanNote.OnlyOneAudio => Strings.OnlyOneAudio,
                    _ => null,
                });

            case TrackDecision.Copy:
                return ($"{codec} {(IsAudio ? Texts.Channels(_track.Channels) : "")}".Trim(),
                    plan.Note == PlanNote.FewPlayers ? Strings.FewPlayers : Strings.Unchanged);

            case TrackDecision.Burn:
                return (Strings.InPicture, Strings.AlwaysVisible);

            case TrackDecision.SideFile:
                return (Strings.SideFile, plan.Note == PlanNote.StylesLost ? Strings.StylesLost : ".srt");
        }

        switch (plan.Plan)
        {
            case EncodeVideo video:
                var (width, height) = (video.Size?.Width ?? _track.Width, video.Size?.Height ?? _track.Height);
                return (
                    Texts.Join(NewCodec(video), width is null ? null : Texts.Resolution(width.Value, height!.Value)),
                    plan.Note == PlanNote.HdrToSdr
                        ? Strings.HdrToSdr
                        : Texts.Join("≈ " + Texts.Rate(videoKbps ?? 0), Texts.Name(video.Device)));

            case EncodeAudio audio:
                return ($"{NewCodec(audio)} {Texts.Channels(audio.Channels ?? _track.Channels)}",
                    audio.Codec == AudioCodec.Flac ? Strings.Lossless : Texts.Rate(audio.Kbps));

            default:
                return (NewCodec(plan.Plan!), plan.Note != PlanNote.StylesLost ? Strings.TextKept
                    : container == Container.WebM ? Strings.StylesSimplified
                    : Strings.StylesLost);
        }
    }
}
