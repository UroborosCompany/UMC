// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Одно из девяти мест на экране.</summary>
public sealed record PlaceChoice(int Zone, string Name, bool IsCurrent, IRelayCommand Choose)
{
    public HorizontalAlignment Horizontal => (HorizontalAlignment)(new SubtitlePlace(Zone).Column + 1);

    public VerticalAlignment Vertical => new SubtitlePlace(Zone).Row switch
    {
        0 => VerticalAlignment.Bottom,
        1 => VerticalAlignment.Center,
        _ => VerticalAlignment.Top,
    };
}

/// <summary>Положение текста на картинке.</summary>
public sealed partial class SubtitlesViewModel
{
    // Порядок как на экране: сверху вниз.
    private static readonly int[] Zones = [7, 8, 9, 4, 5, 6, 1, 2, 3];

    /// <summary>Формат умеет хранить место текста.</summary>
    public bool HoldsPlace => _document.Content.Kind.HoldsZone;

    public bool CanPlace => HoldsPlace && HasLine;

    public string PlaceTip => HoldsPlace ? Strings.SubPlace : Texts.Fill(Strings.SubPlaceNone, _document.Content.Kind.Name);

    public string PlaceHint => _document.Content.Kind.HoldsPoint ? Strings.SubPlaceHint : Strings.SubPlaceZoneHint;

    public IReadOnlyList<PlaceChoice> Places
    {
        get
        {
            var place = SubtitlePlace.Of(Current?.Text ?? "");
            return
            [
                .. Zones.Select(zone => new PlaceChoice(
                    zone, Strings.ResourceManager.GetString($"Place{zone}", Strings.Culture)!, !place.IsPoint && place.Zone == zone,
                    new RelayCommand(() => Place(zone)))),
            ];
        }
    }

    /// <summary>Двигает текст, который сейчас на экране. Одно перетаскивание отменяется за один раз.</summary>
    public void MoveCaption(CaptionMove move)
    {
        if (move.IsFirst)
        {
            Player.Pause();
            StartDrag(_document.Content.Lines.TakeWhile(l => !IsInside(l, Player.Time)).Count());
        }

        if (Current is null)
        {
            return;
        }

        _lastStepTime = Environment.TickCount64;
        var place = _document.Content.Kind.HoldsPoint ? move.Point : new SubtitlePlace(move.Zone);
        Edit(_document.Content.WithPlace(SelectedIndex, place), step: $"drag {_drags}");
        Say(Strings.SubPlaceChanged);
    }

    /// <summary>Ставит все строки туда же, где выбранная.</summary>
    [RelayCommand(CanExecute = nameof(CanPlace))]
    private void SpreadPlace()
    {
        Edit(_document.Content.WithPlace(null, SubtitlePlace.Of(LineText)));
        Say(Strings.SubPlaceAllChanged);
    }

    private void Place(int zone)
    {
        if (CanPlace)
        {
            Edit(_document.Content.WithPlace(SelectedIndex, new SubtitlePlace(zone)));
            Say(Strings.SubPlaceChanged);
        }
    }

    partial void OnCaptionChanged(string value) => Player.Caption = value;

    private void RefreshCanvas()
    {
        var (width, height) = SubtitlePlace.CanvasOf(_document.Content);
        Player.CaptionCanvas = new Size(width, height);
    }
}
