// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

public enum EffectsPart
{
    Transition,
    Picture,
    Color,
    Motion,
    Sound,
    Caption,
    Speed,
}

/// <summary>Как эффекты видны до сохранения: миниатюры, показ перехода в плеере, сравнение «до и после».</summary>
public sealed partial class MontageViewModel
{
    // Сколько секунд показать до перехода и после него.
    private const double Around = 0.8;

    private MontagePreviews _previews = null!;
    private EffectTiles _transitionTiles = null!;
    private EffectTiles _styleTiles = null!;
    private double? _playUntil;

    // Переход открыт потому, что щёлкнули по стыку кусков, а не просто по вкладке.
    private bool _isJointOpened;

    /// <summary>Что открыто на вкладке «Эффекты».</summary>
    public Picker Part { get; private set; } = null!;

    public bool IsTransitionPart => Part.Value is EffectsPart.Transition;
    public bool IsPicturePart => Part.Value is EffectsPart.Picture;
    public bool IsColorPart => Part.Value is EffectsPart.Color;

    /// <summary>Открыта часть, которая меняет вид кадра: у неё есть «до и после».</summary>
    public bool IsLookPart => IsPicturePart || IsColorPart;
    public bool IsMotionPart => Part.Value is EffectsPart.Motion;
    public bool IsCaptionPart => Part.Value is EffectsPart.Caption;
    public bool IsSoundPart => Part.Value is EffectsPart.Sound;
    public bool IsSpeedPart => Part.Value is EffectsPart.Speed;

    /// <summary>В открытой части есть что сбрасывать.</summary>
    public bool IsPartChanged => Part.Find(Part.Value!).IsMarked;

    /// <summary>Слева в плеере кадр без эффектов, справа с ними.</summary>
    public bool IsCompared
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            PreviewClip();
        }
    }

    /// <summary>У куска изменена сама картинка или цвет, есть что сравнивать.</summary>
    public bool CanCompare => Item is null && Clip is { } clip && IsLookChanged(clip);

    /// <summary>Сейчас на экране обе половины.</summary>
    [ObservableProperty]
    public partial bool IsCompareSeen { get; private set; }

    private bool IsComparing => IsCompared && Item is null && IsEffectsTab && (IsPicturePart || IsColorPart);

    /// <summary>Стык, которому принадлежит переход: после выбранного куска, а у последнего – перед ним.</summary>
    private int Joint => Math.Min(Selected, _montage.Clips.Count - 2);

    private static bool IsLookChanged(MontageClip clip) => clip.Effects with { Caption = null, Volume = 100 } != ClipEffects.None;

    /// <summary>Картинка изменена без цвета: у части «Картинка» своя точка.</summary>
    private static bool IsPictureChanged(MontageClip clip) => clip.Effects.WithoutColor().WithoutMotion() with { Caption = null, Volume = 100 } != ClipEffects.None;

    private void CreatePreviews()
    {
        _previews = new MontagePreviews(_app.Tools);
        _transitionTiles = new EffectTiles(Transition);
        _styleTiles = new EffectTiles(Style);
        Part = new Picker(
            [
                new(EffectsPart.Transition, Strings.MontageJoint), new(EffectsPart.Picture, Strings.MontagePicture),
                new(EffectsPart.Color, Strings.MontageColorPart), new(EffectsPart.Motion, Strings.MontageMotion),
                new(EffectsPart.Sound, Strings.MontageSound), new(EffectsPart.Caption, Strings.MontageCaption), new(EffectsPart.Speed, Strings.SubSpeed),
            ],
            EffectsPart.Transition,
            v =>
            {
                // Ушли из перехода в свой раздел: вкладка эффектов больше не «про стык».
                if (v is not EffectsPart.Transition)
                {
                    _isJointOpened = false;
                }

                ShowPart();
            });
        ShowPresets(null);
        Player.Moved += OnMoved;
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerViewModel.IsPlaying) && !Player.IsPlaying)
            {
                _playUntil = null;
                ShowTiles();
            }
        };
    }

    /// <summary>Показывает переход в плеере: немного до него, сам переход и немного после.</summary>
    [RelayCommand]
    private void WatchJoint()
    {
        if (!CanChangeTransition)
        {
            return;
        }

        Player.Seek(BeforeJoint(Shown));
        PlayJoint();
    }

    private double BeforeJoint(Montage montage) => Math.Max(0, montage.StartOf(Joint + 1).TotalSeconds - Around);

    private void PlayJoint()
    {
        if (!Player.IsPlaying)
        {
            Player.PlayCommand.Execute(null);
        }

        _playUntil = Math.Min(Shown.Length.TotalSeconds, (Shown.StartOf(Joint + 1) + Shown.Overlap(Joint)).TotalSeconds + Around);
    }

    private void OnMoved()
    {
        ShowMotionNow();
        if (_playUntil is { } end && (!Player.IsPlaying || Player.Position >= end))
        {
            var isShown = Player.IsPlaying;
            _playUntil = null;
            if (isShown)
            {
                // Остаёмся на самом переходе.
                Player.Pause();
                Player.Seek(InsideJoint(Shown));
            }
        }

        ShowCompare();
    }

    private double InsideJoint(Montage montage) => (montage.StartOf(Joint + 1) + (montage.Overlap(Joint) * 0.45)).TotalSeconds;

    private void ShowPart()
    {
        OnPropertyChanged(nameof(IsTransitionPart));
        OnPropertyChanged(nameof(IsPicturePart));
        OnPropertyChanged(nameof(IsColorPart));
        OnPropertyChanged(nameof(IsMotionPart));
        OnPropertyChanged(nameof(IsSoundPart));
        OnPropertyChanged(nameof(IsLookPart));
        OnPropertyChanged(nameof(IsCaptionPart));
        OnPropertyChanged(nameof(IsSpeedPart));
        OnPropertyChanged(nameof(IsPartChanged));
        ShowPanels();
        PreviewClip();
        ShowTiles();
    }

    /// <summary>Обновляет просмотр. Если настраивают сам кусок, указатель встаёт туда, где виден только он.</summary>
    private void PreviewClip() => Preview(IsEffectsTab && !IsTransitionPart && Clip is not null && !Player.IsPlaying ? InsideClip : null);

    private double InsideClip(Montage montage)
    {
        if (Item is { } item)
        {
            return Player.Position >= item.At.TotalSeconds && Player.Position < item.End.TotalSeconds ? Player.Position : (item.At + (item.Length * 0.38)).TotalSeconds;
        }

        var start = (montage.StartOf(Selected) + montage.Overlap(Selected - 1)).TotalSeconds;
        var end = (montage.StartOf(Selected) + montage.Clips[Selected].Length - montage.Overlap(Selected)).TotalSeconds;
        return Player.Position >= start && Player.Position < end ? Player.Position : start + ((end - start) * 0.38);
    }

    /// <summary>Переносит на кусок только то, что настраивают в открытой части.</summary>
    private MontageClip CopyPart(MontageClip from, MontageClip to) => Part.Value switch
    {
        // Картинка и цвет переносятся порознь: «Повторить везде» в части «Цвет» не трогает яркость и поворот.
        EffectsPart.Picture => to with { Effects = from.Effects.WithoutColor() with { Caption = to.Effects.Caption, Volume = to.Effects.Volume } },
        EffectsPart.Color => to with { Effects = to.Effects.WithColorOf(from.Effects) },
        EffectsPart.Motion => to with { Effects = to.Effects with { Motion = from.Effects.Motion } },
        // Звук переносится вместе с микшером: громкость и плавность – часть звука.
        EffectsPart.Sound => to with
        {
            Effects = to.Effects.WithSoundOf(from.Effects) with { Volume = from.Effects.Volume, SoundFadeIn = from.Effects.SoundFadeIn, SoundFadeOut = from.Effects.SoundFadeOut },
        },
        EffectsPart.Caption => to with { Effects = to.Effects with { Caption = from.Effects.Caption } },
        _ => to with { Speed = from.Speed, Effects = to.Effects with { Volume = from.Effects.Volume } },
    };

    private void ShowCompare() => IsCompareSeen = IsComparing && Shown.Clips.Count > 0 && IsLookChanged(Shown.Clips[At(Player.Position).Index]);

    /// <summary>Отмечает точкой те части, в которых у куска что-то изменено.</summary>
    private void MarkParts(MontageClip clip)
    {
        Part.Find(EffectsPart.Transition).IsMarked = HasTransition;
        Part.Find(EffectsPart.Picture).IsMarked = IsPictureChanged(clip);
        Part.Find(EffectsPart.Color).IsMarked = clip.Effects.IsColorChanged;
        Part.Find(EffectsPart.Motion).IsMarked = Item is { } item ? item.HasMotion || item.Key.IsOn || item.Frame.IsShaped : clip.Effects.IsMotionChanged;
        Part.Find(EffectsPart.Caption).IsMarked = HasCaption;
        Part.Find(EffectsPart.Sound).IsMarked = clip.Effects.Volume != 100 || clip.Effects.SoundFadeIn > TimeSpan.Zero
            || clip.Effects.SoundFadeOut > TimeSpan.Zero || clip.Effects.IsSoundChanged;
        Part.Find(EffectsPart.Speed).IsMarked = clip.Speed != 1;
    }

    /// <summary>Обновляет миниатюры, если они сейчас видны.</summary>
    private void ShowTiles()
    {
        if (!IsEffectsTab || !HasClips || Player.IsPlaying)
        {
            return;
        }

        var (montage, format) = (Shown, _shown.Format);
        // Переходы показываются и своей вкладкой, и прежним разделом внутри эффектов.
        if (IsTransitionPart && CanChangeTransition)
        {
            var joint = Joint;
            _ = _transitionTiles.ShowAsync(
                (Plain(montage.Clips[joint]), Plain(montage.Clips[joint + 1]), montage.Fit, format.Size),
                token => _previews.TransitionsAsync(montage, format, joint, token));
        }
        else if (IsPicturePart && Clip is { } clip && MontagePlanner.Accepts(clip.Source))
        {
            // Кадр под указателем, если он внутри выбранного куска.
            var time = clip.Start + ((clip.End - clip.Start) * 0.38);
            var selected = Selected;
            if (Item is { } item)
            {
                var place = Player.Position - item.At.TotalSeconds;
                time = place >= 0 && place < item.Length.TotalSeconds ? clip.Start + TimeSpan.FromSeconds(place * clip.Speed) : time;
                (montage, selected) = (montage with { Clips = [clip], Layers = [], Marks = [] }, 0);
            }
            else if (At(Player.Position) is var (index, at) && index == Selected)
            {
                time = at;
            }

            _ = _styleTiles.ShowAsync(
                (Plain(clip) with { Effects = clip.Effects with { Style = PictureStyle.None, Caption = null, Volume = 100 } }, time, montage.Fit, format.Size),
                token => _previews.StylesAsync(montage, format, selected, time, token));
        }

        // Сам переход и скорость на кадры не влияют.
        static MontageClip Plain(MontageClip clip) => clip with { Transition = TransitionKind.Cut, TransitionLength = TimeSpan.Zero, Speed = 1 };
    }
}
