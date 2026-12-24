// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Файл в списке слева.</summary>
public sealed partial class BinFile(MontageViewModel owner, MediaInfo media) : ObservableObject
{
    public MontageViewModel Owner { get; } = owner;
    public MediaInfo Media { get; } = media;
    public string Name { get; } = Path.GetFileName(media.Path);
    public bool HasVideo { get; } = MontagePlanner.Accepts(media);

    public string Info { get; } = Texts.Join(
        Texts.Clock(media.Duration ?? TimeSpan.Zero),
        media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video) is { Width: { } width, Height: { } height } ? $"{width}×{height}" : null);

    /// <summary>Стоит на дорожке.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanForget))]
    public partial bool IsUsed { get; set; }

    public bool CanForget => !IsUsed;

    [ObservableProperty]
    public partial Bitmap? Picture { get; set; }
}
