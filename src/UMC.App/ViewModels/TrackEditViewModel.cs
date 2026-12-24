// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Диалог со свойствами дорожки.</summary>
public sealed partial class TrackEditViewModel : ObservableObject
{
    public TrackEditViewModel(MediaTrack track)
    {
        Language = Texts.LanguagePicker(track.Language);
        Title = track.Title ?? "";
        HasDelay = track.IsForeign;
        DelayText = track.Delay.TotalSeconds.ToString("0.###", CultureInfo.CurrentCulture);
    }

    public Picker Language { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>Сдвинуть можно только дорожку из другого файла: своя с видео уже совпадает.</summary>
    public bool HasDelay { get; }

    [ObservableProperty]
    public partial string DelayText { get; set; }

    /// <summary>null, если введено не время.</summary>
    public TimeSpan? Delay
    {
        get
        {
            var text = DelayText.Trim();
            return text is ['-' or '−', ..] ? -Texts.ParseTime(text[1..]) : Texts.ParseTime(text.TrimStart('+'));
        }
    }

    public string? Check() => Delay is null ? Strings.DelayBad : null;
}
