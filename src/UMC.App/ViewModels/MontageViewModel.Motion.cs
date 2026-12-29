// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Montages;
using Ease = UMC.Core.Montages.MotionEase;

namespace UMC.App.ViewModels;

/// <summary>Что открыто в части «Движение».</summary>
public enum MotionPage
{
    /// <summary>Куда и как едет кусок.</summary>
    Place,

    /// <summary>Вырезание зелёного или синего фона.</summary>
    Key,
}

/// <summary>Часть «Движение»: точки во времени, поворот и вырезание фона.</summary>
public sealed partial class MontageViewModel
{
    /// <summary>Сдвиг, размер, поворот и плотность с точками.</summary>
    public IReadOnlyList<MotionRow> MotionRows { get; private set; } = [];

    public Picker MotionTab { get; private set; } = null!;
    public Picker MotionEase { get; private set; } = null!;
    public Picker KeyColour { get; private set; } = null!;
    public Picker Mask { get; private set; } = null!;
    public Picker Blend { get; private set; } = null!;
    public Knob KeyTolerance { get; private set; } = null!;
    public Knob KeySoftness { get; private set; } = null!;
    public Knob KeySpill { get; private set; } = null!;

    public bool IsMotionPlace => MotionTab.Value is MotionPage.Place;
    public bool IsMotionKey => MotionTab.Value is MotionPage.Key;

    /// <summary>Движение есть только у видео.</summary>
    public bool IsMotionSeen => Clip is not null && MontagePlanner.Accepts(Clip.Source);

    /// <summary>Фон вырезается у видео на дополнительной дорожке: под ним видно нижнюю.</summary>
    public bool IsKeySeen => Item is { Clip: not null } item && _montage.LayerOf(item.Id)?.Kind == LayerKind.Video;

    /// <summary>У куска есть хотя бы одна точка движения.</summary>
    public bool HasMotionKeys => CurrentMotion.HasKeys;

    /// <summary>Форма и наложение – у куска на дорожке: под ним видно нижнюю.</summary>
    public ItemShape ShapeNow
    {
        get => FrameNow.Shape;
        set
        {
            if (IsKeySeen && FrameNow.Shape != value)
            {
                ChangeFrame(f => f with { Shape = value });
            }
        }
    }

    public BlendMode BlendNow
    {
        get => FrameNow.Blend;
        set
        {
            if (IsKeySeen && FrameNow.Blend != value)
            {
                ChangeFrame(f => f with { Blend = value });
            }
        }
    }

    /// <summary>Фон вырезается, настройки видны.</summary>
    public bool IsCutBackground
    {
        get => CurrentKey.IsOn;
        set
        {
            if (IsKeySeen && CurrentKey.IsOn != value)
            {
                ChangeKey(k => k with { IsOn = value }, nameof(IsCutBackground));
                ShowMotionNow();
            }
        }
    }

    /// <summary>Форма куска и то, как он ложится на нижнюю дорожку.</summary>
    private void ChangeFrame(Func<ItemFrame, ItemFrame> change) => ChangeItem(i => i with { Frame = change(i.Frame) }, nameof(FrameNow));

    private Motion CurrentMotion => Item is { } item ? item.Motion : Clip?.Effects.Motion ?? Motion.None;

    private void SetShape(ItemShape shape) => ChangeFrame(f => f with { Shape = shape });

    private void SetBlend(BlendMode blend) => ChangeFrame(f => f with { Blend = blend });

    /// <summary>Название наложения.</summary>
    private static string BlendName(BlendMode blend) => blend switch
    {
        BlendMode.Multiply => Strings.MontageBlendMultiply,
        BlendMode.Screen => Strings.MontageBlendScreen,
        BlendMode.Overlay => Strings.MontageBlendOverlay,
        BlendMode.SoftLight => Strings.MontageBlendSoft,
        BlendMode.Difference => Strings.MontageBlendDifference,
        _ => Strings.MontageBlendNormal,
    };

    private ChromaKey CurrentKey => Item?.Key ?? ChromaKey.Off;

    private ItemFrame FrameNow => Item?.Frame ?? ItemFrame.Full;

    /// <summary>С какого места ролика начинается кусок: от него считаются точки.</summary>
    private double MotionFrom => Item is { } item ? item.At.TotalSeconds : HasClips ? _montage.StartOf(Selected).TotalSeconds : 0;

    /// <summary>Сколько секунд куска прошло к указателю. Точки ставятся с шагом, чтобы не плодить соседние.</summary>
    private double MotionNow => Math.Max(0, Math.Round((Player.Position - MotionFrom) / MotionTrack.Step) * MotionTrack.Step);

    private void CreateMotion()
    {
        MotionTab = new Picker(
            [new(MotionPage.Place, Strings.MontageMotionPlace), new(MotionPage.Key, Strings.MontageMotionKey)],
            MotionPage.Place,
            _ => ShowMotionPages());
        MotionEase = new Picker(
            [new(Ease.Smooth, Strings.MontageEaseSmooth), new(Ease.Even, Strings.MontageEaseEven), new(Ease.Hold, Strings.MontageEaseHold)],
            Ease.Smooth,
            v => EditMotion(m => m with { Ease = (Ease)v! }, nameof(MotionEase)));
        MotionRows =
        [
            Row(MotionKind.Across, Strings.MontageFromLeft, -100, 100, 1, MotionSigned),
            Row(MotionKind.Down, Strings.MontageFromTop, -100, 100, 1, MotionSigned),
            Row(MotionKind.Size, Strings.MontageSize, 5, 300, 1, MotionPercent),
            Row(MotionKind.Rotate, Strings.MontageRotate, -180, 180, 1, MotionDegrees),
            Row(MotionKind.Density, Strings.MontageSolid, 0, 100, 1, MotionPercent),
        ];
        KeyColour = new Picker(
            [new("00B140", Strings.MontageKeyGreen), new("0047BB", Strings.MontageKeyBlue), new("00FF00", Strings.MontageKeyBright)],
            "00B140",
            v => ChangeKey(k => k with { Color = (string)v! }, nameof(KeyColour)));
        KeyTolerance = new Knob(Strings.MontageKeyTolerance, 0, 100, 1, MotionPercent, v => ChangeKey(k => k with { Tolerance = (int)v }, nameof(KeyTolerance)));
        KeySoftness = new Knob(Strings.MontageKeySoftness, 0, 100, 1, MotionPercent, v => ChangeKey(k => k with { Softness = (int)v }, nameof(KeySoftness)));
        KeySpill = new Knob(Strings.MontageKeySpill, 0, 100, 1, MotionPercent, v => ChangeKey(k => k with { Spill = (int)v }, nameof(KeySpill)));
        Mask = new Picker(
            [new(ItemShape.Whole, Strings.MontageShapeWhole), new(ItemShape.Rounded, Strings.MontageShapeRounded), new(ItemShape.Circle, Strings.MontageShapeCircle)],
            ItemShape.Whole,
            v => SetShape(Equals(v, ItemShape.Rounded) ? ItemShape.Rounded : Equals(v, ItemShape.Circle) ? ItemShape.Circle : ItemShape.Whole));
        Blend = new Picker(
            [.. Enum.GetValues<BlendMode>().Select(m => (Choice)new Choice(m, BlendName(m)))],
            BlendMode.Normal,
            v => SetBlend(v is BlendMode mode ? mode : BlendMode.Normal));
        ShowMotionPages();

        MotionRow Row(MotionKind kind, string label, double from, double to, double step, Func<double, string> format)
        {
            var row = new MotionRow(kind, label, from, to, step, format, ChangeRow)
            {
                Toggle = ToggleKey,
                GoPrevious = r => GoKey(r, -1),
                GoNext = r => GoKey(r, 1),
            };
            return row;
        }
    }

    private void ShowMotionPages()
    {
        OnPropertyChanged(nameof(IsMotionPlace));
        OnPropertyChanged(nameof(IsMotionKey));
    }

    /// <summary>Показывает точки выбранного куска: что стоит в них и есть ли точка под указателем.</summary>
    private void ShowMotion(MontageClip clip)
    {
        var motion = Item is { } item ? item.Motion : clip.Effects.Motion;
        var time = MotionNow;
        foreach (var row in MotionRows)
        {
            var track = Track(motion, row.Kind);
            row.IsEnabled = !clip.IsEffectsOff;
            row.IsKeyed = track.IsMoved;
            row.IsAtKey = track.Has(time);
            row.HasPrevious = track.Previous(time) is not null;
            row.HasNext = track.Next(time) is not null;
            row.Show(track.IsMoved ? track.At(time, motion.Ease) : Base(row.Kind, track));
        }

        MotionEase.Show(motion.Ease);
        MotionEase.IsEnabled = !clip.IsEffectsOff;
        var key = Item?.Key ?? ChromaKey.Off;
        KeyColour.Show(key.Color);
        KeyColour.IsEnabled = IsKeySeen;
        KeyTolerance.Show(key.Tolerance);
        KeySoftness.Show(key.Softness);
        KeySpill.Show(key.Spill);
        foreach (var knob in (Knob[])[KeyTolerance, KeySoftness, KeySpill])
        {
            knob.IsEnabled = IsKeySeen && key.IsOn;
        }

        OnPropertyChanged(nameof(IsCutBackground));
        OnPropertyChanged(nameof(HasMotionKeys));
        OnPropertyChanged(nameof(IsKeySeen));
    }

    /// <summary>
    /// Строки движения в списке эффектов больше не показываются: раздел «Движение» убран.
    /// Сами точки движения остаются в ролике и работают при показе и выводе.
    /// </summary>
    private void ShowMotionNow()
    {
    }

    /// <summary>Пользователь подвинул ползунок: если у движения есть точки, значение запоминается в этом месте.</summary>
    private void ChangeRow(MotionRow row, double value)
    {
        var track = Track(CurrentMotion, row.Kind);
        if (track.IsMoved)
        {
            var at = MotionNow;
            EditMotion(m => With(m, row.Kind, t => t.With(at, value)), $"Motion{row.Kind} {at}");
        }
        else if (Item is { } item)
        {
            // У куска дорожки место и размер стоят в его настройках, точки – только поверх них.
            var frame = row.Kind switch
            {
                MotionKind.Across => item.Frame with { X = (int)value },
                MotionKind.Down => item.Frame with { Y = (int)value },
                MotionKind.Size => item.Frame with { Size = (int)value },
                MotionKind.Rotate => item.Frame with { Rotate = (int)value },
                _ => item.Frame with { Opacity = (int)value },
            };
            ChangeItem(i => i with { Frame = frame }, $"Motion{row.Kind}");
        }
        else
        {
            EditMotion(m => With(m, row.Kind, t => t with { Start = value }), $"Motion{row.Kind}");
        }

        ShowMotionNow();
    }

    /// <summary>Ромбик: поставить точку в этом месте или убрать её.</summary>
    private void ToggleKey(MotionRow row)
    {
        var at = MotionNow;
        var track = Track(CurrentMotion, row.Kind);
        var value = track.IsMoved ? track.At(at, CurrentMotion.Ease) : Base(row.Kind, track);
        EditMotion(m => With(m, row.Kind, t => t.Has(at) ? t.Without(at) : t.With(at, value)), $"MotionPoint{row.Kind} {at}");
        ShowMotionNow();
    }

    /// <summary>Перейти к соседней точке движения.</summary>
    private void GoKey(MotionRow row, int step)
    {
        var track = Track(CurrentMotion, row.Kind);
        if ((step > 0 ? track.Next(MotionNow) : track.Previous(MotionNow)) is { } at)
        {
            Player.Seek(MotionFrom + at);
            ShowMotionNow();
        }
    }

    /// <summary>Кусок в угол кадра, на половину и на весь кадр.</summary>
    [RelayCommand]
    private void PutInCorner() => PutPlace(40, 25, -25);

    [RelayCommand]
    private void PutHalf() => PutPlace(50, 0, 0);

    [RelayCommand]
    private void PutFull() => PutPlace(100, 0, 0);

    /// <summary>Убрать все точки: кусок опять стоит на месте.</summary>
    [RelayCommand]
    private void ResetMotion() => EditMotion(m => m.Cleared(), nameof(ResetMotion));

    private void PutPlace(int size, int x, int y)
    {
        if (Item is { } item)
        {
            ChangeItem(i => i with { Frame = i.Frame with { Size = size, X = x, Y = y } }, nameof(PutPlace));
        }
        else
        {
            EditMotion(m => m with { Size = m.Size with { Start = size }, X = m.X with { Start = x }, Y = m.Y with { Start = y } }, nameof(PutPlace));
        }

        ShowMotionNow();
    }

    private void EditMotion(Func<Motion, Motion> change, string key)
    {
        if (Item is { } item)
        {
            ChangeItem(i => i with { Motion = change(i.Motion) }, key);
        }
        else if (HasClips)
        {
            Change(e => e with { Motion = change(e.Motion) }, key);
        }

        OnPropertyChanged(nameof(HasMotionKeys));
    }

    private void ChangeKey(Func<ChromaKey, ChromaKey> change, string key)
    {
        if (Item is { } item)
        {
            ChangeItem(i => i with { Key = change(i.Key) }, key);
        }
    }

    /// <summary>Что стоит у движения до точек: у куска дорожки – его настройки, у куска главной – значение в начале.</summary>
    private double Base(MotionKind kind, MotionTrack track) => Item is null
        ? track.Start
        : kind switch
        {
            MotionKind.Across => FrameNow.X,
            MotionKind.Down => FrameNow.Y,
            MotionKind.Size => FrameNow.Size,
            MotionKind.Rotate => FrameNow.Rotate,
            _ => FrameNow.Opacity,
        };

    private static MotionTrack Track(Motion motion, MotionKind kind) => kind switch
    {
        MotionKind.Across => motion.X,
        MotionKind.Down => motion.Y,
        MotionKind.Size => motion.Size,
        MotionKind.Rotate => motion.Rotate,
        _ => motion.Opacity,
    };

    private static Motion With(Motion motion, MotionKind kind, Func<MotionTrack, MotionTrack> change) => kind switch
    {
        MotionKind.Across => motion with { X = change(motion.X) },
        MotionKind.Down => motion with { Y = change(motion.Y) },
        MotionKind.Size => motion with { Size = change(motion.Size) },
        MotionKind.Rotate => motion with { Rotate = change(motion.Rotate) },
        _ => motion with { Opacity = change(motion.Opacity) },
    };

    private static string MotionPercent(double value) => $"{value:0} %";
    private static string MotionSigned(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture) + " %";
    private static string MotionDegrees(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture) + "°";
}
