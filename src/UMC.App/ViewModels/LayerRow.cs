// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Controls;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Заголовок дорожки в расширенном режиме.</summary>
/// <param name="id">Номер дорожки; 0 – главная.</param>
public sealed partial class LayerRow(MontageViewModel owner, int id, LayerKind kind) : ObservableObject
{
    public MontageViewModel Owner { get; } = owner;
    public int Id { get; } = id;
    public LayerKind Kind { get; } = kind;
    public bool IsMain => Id == 0;
    public bool IsExtra => !IsMain;
    public bool HasPicture => Kind != LayerKind.Audio;
    public bool HasSound => Kind != LayerKind.Text;

    /// <summary>Сюда можно добавить файлы.</summary>
    public bool TakesFiles => Kind != LayerKind.Text;

    public double Height => Kind switch { LayerKind.Text => 30, LayerKind.Video => 62, _ => 40 };

    /// <summary>Место среди дорожек сверху.</summary>
    public double Top { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>Значок дорожки как в Kdenlive: V1, V2 – картинка и текст, A1, A2 – звук.</summary>
    [ObservableProperty]
    public partial string Badge { get; set; } = "";

    /// <summary>Значок относится к картинке, а не к звуку.</summary>
    public bool IsPictureRow => Kind != LayerKind.Audio;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Eye), nameof(Sound), nameof(Lock), nameof(IsOff))]
    public partial TrackState State { get; set; }

    /// <summary>Дорожка сейчас ничего не даёт ролику.</summary>
    public bool IsOff => Kind switch { LayerKind.Audio => State.IsMuted, LayerKind.Text => State.IsHidden, _ => State.IsHidden && State.IsMuted };

    public IconKind Eye => State.IsHidden ? IconKind.EyeOff : IconKind.Eye;
    public IconKind Sound => State.IsMuted ? IconKind.VolumeOff : IconKind.Volume;
    public IconKind Lock => State.IsLocked ? IconKind.Lock : IconKind.Unlock;
}
