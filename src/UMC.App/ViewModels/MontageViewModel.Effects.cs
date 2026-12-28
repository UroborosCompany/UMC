// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Вкладки «Эффекты» и «Весь ролик».</summary>
public sealed partial class MontageViewModel
{
    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff"];

    /// <summary>Картинка: увеличение, яркость, контраст и другое.</summary>
    public IReadOnlyList<Knob> PictureKnobs { get; private set; } = [];

    public Knob Volume { get; private set; } = null!;
    public Picker Speed { get; private set; } = null!;
    public Picker Transition { get; private set; } = null!;
    public Knob TransitionLength { get; private set; } = null!;
    public Picker Turn { get; private set; } = null!;
    public Picker Style { get; private set; } = null!;
    public Picker CaptionPlaces { get; private set; } = null!;
    public Picker CaptionColor { get; private set; } = null!;
    public Knob CaptionSize { get; private set; } = null!;
    public Picker CaptionFont { get; private set; } = null!;
    public Knob FadeIn { get; private set; } = null!;
    public Knob FadeOut { get; private set; } = null!;
    public Picker Fit { get; private set; } = null!;
    public Picker WatermarkPlace { get; private set; } = null!;
    public Knob WatermarkSize { get; private set; } = null!;
    public Knob WatermarkOpacity { get; private set; } = null!;

    /// <summary>В ролике есть стык, и он сохраняется одним файлом.</summary>
    public bool CanChangeTransition => !IsSeparate && HasSeveralClips && Item is null && _montage.Clips[Joint + 1].Gap == TimeSpan.Zero;

    public bool HasTransition => CanChangeTransition && _montage.Clips[Joint].Transition != TransitionKind.Cut;

    public string TransitionHint => Item is not null ? Strings.MontageLayerTransition
        : CanChangeTransition ? Strings.MontageTransitionHint
        : HasSeveralClips && !IsSeparate ? Strings.MontageTransitionGap
        : HasSeveralClips ? Strings.MontageTransitionSeparate
        : Strings.MontageTransitionNone;

    public string JointTitle => CanChangeTransition ? Texts.Fill(Strings.MontageJointTitle, Joint + 1, Joint + 2) : Strings.MontageJoint;

    public bool IsSpeedChanged => Clip is { } clip && clip.Speed != 1;
    public string SpeedHint => Clip is { } clip ? Texts.Fill(Strings.MontageSpeedHint, Texts.Clock(clip.Length), Texts.Clock(clip.End - clip.Start)) : "";
    public bool HasSeveralClips => _montage.Clips.Count > 1;
    public bool HasCaption => CaptionNow is not null;
    public bool HasWatermark => _montage.Watermark is not null;
    public string WatermarkName => _montage.Watermark is { } mark ? Path.GetFileName(mark.Path) : Strings.MontageNoWatermark;

    public bool IsMirrored
    {
        get => Clip?.Effects.Mirror == true;
        set => Change(e => e with { Mirror = value });
    }

    public bool IsLoudnessEven
    {
        get => _montage.EvenLoudness;
        set => Edit(m => m with { EvenLoudness = value }, Selected);
    }

    public string CaptionText
    {
        get => CaptionNow?.Text ?? "";
        set
        {
            if (Item is { Text: { } own } item)
            {
                if (value != own.Text)
                {
                    EditItem(item.Id, m => m.Replace(item with { Text = own with { Text = value } }), item.Id, key: nameof(CaptionText));
                }

                return;
            }

            // Место, размер и цвет запоминаются, даже если текст ненадолго стёрли.
            if (value != CaptionText)
            {
                Change(e => e with { Caption = value.Trim().Length == 0 ? null : Caption(value) }, nameof(CaptionText));
            }
        }
    }

    private void CreateEffects()
    {
        Speed = new Picker(
            new[] { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4 }.Select(v => new Choice(v, v.ToString("0.##", CultureInfo.CurrentCulture) + "×")),
            1.0,
            v => EditClip(c => c with { Speed = (double)v! }));
        Volume = new Knob(Strings.SubVolume, 0, 200, 5, Percent, v => Change(e => e with { Volume = (int)v }, nameof(Volume)));
        Transition = new Picker(
            Enum.GetValues<TransitionKind>().Select((k, i) => new TileChoice(k, NameOf(k), i, RestOf(k))),
            TransitionKind.Cut,
            v =>
            {
                EditJoint(c => c with { Transition = (TransitionKind)v! }, BeforeJoint);
                PlayJoint();
            });
        TransitionLength = new Knob(Strings.MontageLength, 0.2, 5, 0.1, Seconds, v =>
            EditJoint(c => c with { TransitionLength = TimeSpan.FromSeconds(v) }, InsideJoint, nameof(TransitionLength)));

        PictureKnobs =
        [
            new(Strings.MontageZoom, 100, 300, 5, Percent, v => Change(e => e with { Zoom = (int)v }, "Zoom")),
            new(Strings.MontageBrightness, -100, 100, 1, Signed, v => Change(e => e with { Brightness = (int)v }, "Brightness")),
            new(Strings.MontageContrast, -100, 100, 1, Signed, v => Change(e => e with { Contrast = (int)v }, "Contrast")),
            new(Strings.MontageSaturation, -100, 100, 1, Signed, v => Change(e => e with { Saturation = (int)v }, "Saturation")),
            new(Strings.MontageSharpness, 0, 100, 1, Whole, v => Change(e => e with { Sharpness = (int)v }, "Sharpness")),
            new(Strings.MontageDenoise, 0, 100, 1, Whole, v => Change(e => e with { Denoise = (int)v }, "Denoise")),
        ];
        Turn = new Picker(
            [new(0, Strings.MontageTurnNone), new(90, Strings.MontageTurnRight), new(180, Strings.MontageTurnOver), new(270, Strings.MontageTurnLeft)],
            0,
            v => Change(e => e with { Turn = (int)v! }));
        Style = new Picker(
            [
                new TileChoice(PictureStyle.None, Strings.MontageStyleNone, 0), new TileChoice(PictureStyle.BlackAndWhite, Strings.MontageStyleGray, 1),
                new TileChoice(PictureStyle.Sepia, Strings.MontageStyleSepia, 2), new TileChoice(PictureStyle.Warm, Strings.MontageStyleWarm, 3),
                new TileChoice(PictureStyle.Cold, Strings.MontageStyleCold, 4), new TileChoice(PictureStyle.Vivid, Strings.MontageStyleVivid, 5),
                new TileChoice(PictureStyle.Film, Strings.MontageStyleFilm, 6), new TileChoice(PictureStyle.Vignette, Strings.MontageStyleVignette, 7),
                new TileChoice(PictureStyle.Noir, Strings.MontageStyleNoir, 8), new TileChoice(PictureStyle.TealOrange, Strings.MontageStyleTeal, 9),
                new TileChoice(PictureStyle.Faded, Strings.MontageStyleFaded, 10), new TileChoice(PictureStyle.Sunset, Strings.MontageStyleSunset, 11),
                new TileChoice(PictureStyle.Night, Strings.MontageStyleNight, 12), new TileChoice(PictureStyle.Grain, Strings.MontageStyleGrain, 13),
                new TileChoice(PictureStyle.OldMovie, Strings.MontageStyleOld, 14), new TileChoice(PictureStyle.Blur, Strings.MontageStyleBlur, 15),
                new TileChoice(PictureStyle.Mosaic, Strings.MontageStyleMosaic, 16), new TileChoice(PictureStyle.ColorShift, Strings.MontageStyleShift, 17),
                new TileChoice(PictureStyle.Negative, Strings.MontageStyleNegative, 18), new TileChoice(PictureStyle.Neon, Strings.MontageStyleNeon, 19),
                new TileChoice(PictureStyle.Cinema, Strings.MontageStyleCinema, 20), new TileChoice(PictureStyle.Bleach, Strings.MontageStyleBleach, 21),
                new TileChoice(PictureStyle.Pastel, Strings.MontageStylePastel, 22), new TileChoice(PictureStyle.Matte, Strings.MontageStyleMatte, 23),
                new TileChoice(PictureStyle.Punch, Strings.MontageStylePunch, 24), new TileChoice(PictureStyle.Dream, Strings.MontageStyleDream, 25),
                new TileChoice(PictureStyle.Comic, Strings.MontageStyleComic, 26), new TileChoice(PictureStyle.Sketch, Strings.MontageStyleSketch, 27),
                new TileChoice(PictureStyle.FalseColor, Strings.MontageStyleFalseColor, 28), new TileChoice(PictureStyle.NightVision, Strings.MontageStyleNightVision, 29),
                new TileChoice(PictureStyle.Summer, Strings.MontageStyleSummer, 30), new TileChoice(PictureStyle.Ocean, Strings.MontageStyleOcean, 31),
            ],
            PictureStyle.None,
            v => Change(e => e with { Style = (PictureStyle)v! }));

        CaptionPlaces = new Picker(Places(), CaptionPlace.Bottom, _ => ChangeCaption());
        CaptionColor = new Picker(
            [
                new("FFFFFF", Strings.MontageWhite), new("FFE14D", Strings.MontageYellow), new("FF6B5E", Strings.MontageRed),
                new("6FE3A1", Strings.MontageGreen), new("7FC4FF", Strings.MontageBlue), new("000000", Strings.MontageBlack),
            ],
            "FFFFFF",
            _ => ChangeCaption());
        CaptionSize = new Knob(Strings.MontageSize, 2, 20, 1, Percent, _ => ChangeCaption(nameof(CaptionSize)));
        CaptionSize.Show(6);
        CaptionFont = new Picker(
            new[] { "Arial", "Segoe UI", "Verdana", "Trebuchet MS", "Georgia", "Times New Roman", "Impact", "Comic Sans MS", "Courier New" }.Select(f => new Choice(f, f)),
            "Arial",
            _ => ChangeCaption());

        FadeIn = new Knob(Strings.MontageFadeIn, 0, 5, 0.1, Fade, v => Edit(m => m with { FadeIn = TimeSpan.FromSeconds(v) }, Selected, key: nameof(FadeIn)));
        FadeOut = new Knob(Strings.MontageFadeOut, 0, 5, 0.1, Fade, v => Edit(m => m with { FadeOut = TimeSpan.FromSeconds(v) }, Selected, key: nameof(FadeOut)));
        Fit = new Picker(
            [new(FrameFit.Bars, Strings.MontageFitBars), new(FrameFit.Fill, Strings.MontageFitFill), new(FrameFit.Blur, Strings.MontageFitBlur)],
            FrameFit.Bars,
            v => Edit(m => m with { Fit = (FrameFit)v! }, Selected));
        WatermarkPlace = new Picker(Places(), CaptionPlace.TopRight, v => ChangeWatermark(w => w with { Place = (CaptionPlace)v! }));
        WatermarkSize = new Knob(Strings.MontageSize, 3, 100, 1, Percent, v => ChangeWatermark(w => w with { Size = (int)v }, nameof(WatermarkSize)));
        WatermarkOpacity = new Knob(Strings.MontageOpacity, 5, 100, 5, Percent, v => ChangeWatermark(w => w with { Opacity = (int)v }, nameof(WatermarkOpacity)));

        static string Percent(double value) => $"{value:0} %";
        static string Whole(double value) => value.ToString("0", CultureInfo.CurrentCulture);
        static string Signed(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture);
        static string Seconds(double value) => Texts.Fill(Strings.Seconds, value.ToString("0.0", CultureInfo.CurrentCulture));
        static string Fade(double value) => value == 0 ? Strings.MontageFadeNone : Seconds(value);
        static Choice[] Places() =>
        [
            new(CaptionPlace.Bottom, Strings.MontageBottom), new(CaptionPlace.Center, Strings.MontageCenter), new(CaptionPlace.Top, Strings.MontageTop),
            new(CaptionPlace.BottomLeft, Strings.MontageBottomLeft), new(CaptionPlace.BottomRight, Strings.MontageBottomRight),
            new(CaptionPlace.TopLeft, Strings.MontageTopLeft), new(CaptionPlace.TopRight, Strings.MontageTopRight),
        ];
    }

    /// <summary>Ставит такой же переход на все стыки.</summary>
    [RelayCommand]
    private void TransitionEverywhere()
    {
        if (CanChangeTransition)
        {
            var clip = _montage.Clips[Joint];
            EditMain(m => m with { Clips = [.. m.Clips.Select(c => c with { Transition = clip.Transition, TransitionLength = clip.TransitionLength })] }, Selected);
            _app.Show(Strings.MontageDoneEverywhere);
        }
    }

    /// <summary>Повторяет открытую часть эффектов выбранного куска у всех остальных.</summary>
    [RelayCommand]
    private void EffectsEverywhere()
    {
        if (Clip is { } clip)
        {
            if (Item is { } item)
            {
                EditItem(item.Id, m => m.LayerOf(item.Id)!.Items.Aggregate(m, (now, i) => now.Replace(now.Find(i.Id)! with { Clip = CopyAll(clip, i.Clip!) })), item.Id);
            }
            else
            {
                EditMain(m => m with { Clips = [.. m.Clips.Select(c => CopyAll(clip, c))] }, Selected);
            }

            _app.Show(Strings.MontageDoneEverywhere);
        }
    }

    /// <summary>Повторяет открытую часть эффектов у другого куска вместе со стопкой.</summary>
    private MontageClip CopyAll(MontageClip from, MontageClip to)
    {
        var copy = CopyPart(from, to);
        return copy.WithEffects(to.Effects, copy.Effects);
    }

    [RelayCommand]
    private void ResetEffects() => EditClip(c =>
    {
        // Сброс — только открытая часть: стопка догоняет изменения, остальные эффекты остаются.
        var reset = CopyPart(c with { Speed = 1, Effects = ClipEffects.None }, c);
        return reset.WithEffects(c.Effects, reset.Effects);
    });

    [RelayCommand]
    private async Task PickWatermark()
    {
        if (await _app.PickFilesAsync(Strings.MontageWatermark, Strings.MontagePictures, PictureExtensions, several: false) is { Count: > 0 } paths)
        {
            UseWatermark(paths[0]);
        }
    }

    [RelayCommand]
    private void RemoveWatermark() => Edit(m => m with { Watermark = null }, Selected);

    public void UseWatermark(string path) =>
        Edit(m => m with { Watermark = m.Watermark is { } old ? old with { Path = path } : new Watermark(path) }, Selected);

    // Кадр, по которому переход узнаётся и без движения: раньше экран ещё чёрный или белый.
    private static int RestOf(TransitionKind kind) => MontagePreviews.Rate * (kind is TransitionKind.FadeBlack or TransitionKind.FadeWhite ? 9 : 6) / 16;

    private static string NameOf(TransitionKind kind) => kind switch
    {
        TransitionKind.Cut => Strings.TransitionCut,
        TransitionKind.Fade => Strings.TransitionFade,
        TransitionKind.FadeBlack => Strings.TransitionBlack,
        TransitionKind.FadeWhite => Strings.TransitionWhite,
        TransitionKind.Dissolve => Strings.TransitionDissolve,
        TransitionKind.WipeLeft => Strings.TransitionWipeLeft,
        TransitionKind.WipeRight => Strings.TransitionWipeRight,
        TransitionKind.SlideLeft => Strings.TransitionSlideLeft,
        TransitionKind.SlideRight => Strings.TransitionSlideRight,
        TransitionKind.SlideUp => Strings.TransitionSlideUp,
        TransitionKind.CircleOpen => Strings.TransitionCircleOpen,
        TransitionKind.CircleClose => Strings.TransitionCircleClose,
        TransitionKind.Zoom => Strings.TransitionZoom,
        TransitionKind.Pixelize => Strings.TransitionPixelize,
        TransitionKind.Radial => Strings.TransitionRadial,
        TransitionKind.WipeUp => Strings.TransitionWipeUp,
        TransitionKind.WipeDown => Strings.TransitionWipeDown,
        TransitionKind.SlideDown => Strings.TransitionSlideDown,
        TransitionKind.SmoothLeft => Strings.TransitionSmoothLeft,
        TransitionKind.SmoothRight => Strings.TransitionSmoothRight,
        TransitionKind.Diagonal => Strings.TransitionDiagonal,
        TransitionKind.DoorsOpen => Strings.TransitionDoorsOpen,
        TransitionKind.DoorsClose => Strings.TransitionDoorsClose,
        TransitionKind.Frame => Strings.TransitionFrame,
        TransitionKind.Distance => Strings.TransitionDistance,
        TransitionKind.Gray => Strings.TransitionGray,
        TransitionKind.Squeeze => Strings.TransitionSqueeze,
        TransitionKind.Wind => Strings.TransitionWind,
        TransitionKind.Cover => Strings.TransitionCover,
        TransitionKind.Reveal => Strings.TransitionReveal,
        TransitionKind.Slices => Strings.TransitionSlices,
        TransitionKind.SmoothUp => Strings.TransitionSmoothUp,
        TransitionKind.SmoothDown => Strings.TransitionSmoothDown,
        TransitionKind.DoorsWideOpen => Strings.TransitionDoorsWideOpen,
        TransitionKind.DoorsWideClose => Strings.TransitionDoorsWideClose,
        TransitionKind.DiagonalTopRight => Strings.TransitionDiagonalTopRight,
        TransitionKind.DiagonalBottomLeft => Strings.TransitionDiagonalBottomLeft,
        TransitionKind.DiagonalBottomRight => Strings.TransitionDiagonalBottomRight,
        TransitionKind.SliceRight => Strings.TransitionSliceRight,
        TransitionKind.SliceUp => Strings.TransitionSliceUp,
        TransitionKind.SliceDown => Strings.TransitionSliceDown,
        TransitionKind.WipeTopLeft => Strings.TransitionWipeTopLeft,
        TransitionKind.WipeTopRight => Strings.TransitionWipeTopRight,
        TransitionKind.WipeBottomLeft => Strings.TransitionWipeBottomLeft,
        TransitionKind.WipeBottomRight => Strings.TransitionWipeBottomRight,
        TransitionKind.FadeFast => Strings.TransitionFadeFast,
        TransitionKind.FadeSlow => Strings.TransitionFadeSlow,
        _ => Strings.TransitionBlur,
    };

    /// <param name="position">Куда поставить указатель, чтобы переход был виден.</param>
    private void EditJoint(Func<MontageClip, MontageClip> change, Func<Montage, double> position, string? key = null)
    {
        if (CanChangeTransition)
        {
            var joint = Joint;
            EditMain(m => m.With(joint, change(m.Clips[joint])), Selected, position, key is null ? null : $"{key} {joint}");
        }
    }

    private void EditClip(Func<MontageClip, MontageClip> change, string? key = null)
    {
        if (Clip is not { } clip)
        {
            return;
        }

        if (Item is { } item)
        {
            var place = Player.Position - item.At.TotalSeconds;
            EditItem(
                item.Id,
                m => m.Replace(item with { Clip = change(clip) }),
                item.Id,
                m => place < 0 || place > item.Length.TotalSeconds ? Player.Position : (item.At + (place * clip.Speed / m.Find(item.Id)!.Clip!.Speed * TimeSpan.FromSeconds(1))).TotalSeconds,
                key is null ? null : $"{key} i{item.Id}");
            return;
        }

        var index = Selected;
        var time = At(Player.Position) is var (shown, at) && shown == index ? at : (TimeSpan?)null;
        EditMain(
            m => m.With(index, change(clip)),
            index,
            // Кусок меняет длину, а на экране остаётся тот же кадр.
            m => time is { } t ? (m.StartOf(index) + ((t - clip.Start) / m.Clips[index].Speed)).TotalSeconds : Player.Position,
            key is null ? null : $"{key} {index}");
    }

    // Правка настроек: изменённые группы попадают в стопку эффектов, набор для рендера собирается из неё.
    private void Change(Func<ClipEffects, ClipEffects> change, string? key = null) => EditClip(c => c.WithEffects(change(c.Effects)), key);

    private MontageCaption Caption(string text) =>
        new(text, (CaptionPlace)CaptionPlaces.Value!, (int)CaptionSize.Value, (string)CaptionColor.Value!)
        {
            Font = (string)CaptionFont.Value!, HasBox = _isCaptionBoxed, IsSmooth = _isCaptionSmooth,
        };

    private void ChangeCaption(string? key = null)
    {
        if (Item is { Text: { } own } item)
        {
            EditItem(item.Id, m => m.Replace(item with { Text = Caption(own.Text) }), item.Id, key: key is null ? null : $"{key} i{item.Id}");
        }
        else if (HasCaption)
        {
            Change(e => e with { Caption = Caption(e.Caption!.Text) }, key);
        }
    }

    private void ChangeWatermark(Func<Watermark, Watermark> change, string? key = null)
    {
        if (HasWatermark)
        {
            Edit(m => m with { Watermark = change(m.Watermark!) }, Selected, key: key);
        }
    }

    private void ShowEffects()
    {
        if (Clip is { } clip)
        {
            ShowEffects(clip);
        }

        if (CaptionNow is { } caption)
        {
            CaptionPlaces.Show(caption.Place);
            CaptionSize.Show(caption.Size);
            CaptionColor.Show(caption.Color);
            CaptionFont.Show(caption.Font);
            (_isCaptionBoxed, _isCaptionSmooth) = (caption.HasBox, caption.IsSmooth);
        }

        FadeIn.Show(_montage.FadeIn.TotalSeconds);
        FadeOut.Show(_montage.FadeOut.TotalSeconds);
        Fit.Show(_montage.Fit);
        if (_montage.Watermark is { } mark)
        {
            WatermarkPlace.Show(mark.Place);
            WatermarkSize.Show(mark.Size);
            WatermarkOpacity.Show(mark.Opacity);
        }

        foreach (var name in new[]
        {
            nameof(CanChangeTransition), nameof(HasTransition), nameof(TransitionHint), nameof(IsPartChanged), nameof(IsSpeedChanged), nameof(SpeedHint), nameof(HasSeveralClips), nameof(HasCaption),
            nameof(CaptionText), nameof(IsMirrored), nameof(IsLoudnessEven), nameof(HasWatermark), nameof(WatermarkName), nameof(CanSeparate),
            nameof(JointTitle), nameof(CanCompare), nameof(IsCaptionBoxed), nameof(IsCaptionSmooth),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void ShowEffects(MontageClip clip)
    {
        var effects = clip.Effects;
        Speed.Show(clip.Speed);
        Volume.Show(effects.Volume);
        var joint = CanChangeTransition ? _montage.Clips[Joint] : clip;
        Transition.Show(CanChangeTransition ? joint.Transition : TransitionKind.Cut);
        TransitionLength.Show(joint.TransitionLength.TotalSeconds);
        MarkParts(clip);
        int[] values = [effects.Zoom, effects.Brightness, effects.Contrast, effects.Saturation, effects.Sharpness, effects.Denoise];
        foreach (var (knob, value) in PictureKnobs.Zip(values))
        {
            knob.Show(value);
        }

        Turn.Show(effects.Turn);
        Style.Show(effects.Style);
        ShowColor(clip);
        ShowMotion(clip);
        ShowSound(clip);
    }
}
