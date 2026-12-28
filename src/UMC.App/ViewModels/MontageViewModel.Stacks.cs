// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Стопки эффектов выбранного куска: «Эффекты видео» и «Эффекты звука».</summary>
public sealed partial class MontageViewModel
{
    private List<EffectRow> _videoEffects = [];
    private List<EffectRow> _audioEffects = [];
    private List<Choice> _videoFxKinds = [];
    private List<Choice> _audioFxKinds = [];
    private (MontageClip? Clip, EffectStack Stack) _shownStacks = (null, EffectStack.Empty);
    private bool _isAddingVideo;
    private bool _isAddingAudio;
    private string _fxSearch = "";
    private EffectKind? _draggedEffect;
    private int? _effectDropClip;

    /// <summary>Эффекты видео выбранного куска, сверху вниз — порядок применения.</summary>
    public IReadOnlyList<EffectRow> VideoEffects => _videoEffects;

    /// <summary>Эффекты звука выбранного куска.</summary>
    public IReadOnlyList<EffectRow> AudioEffects => _audioEffects;

    public string VideoFxCount => _videoEffects.Count.ToString(CultureInfo.CurrentCulture);
    public string AudioFxCount => _audioEffects.Count.ToString(CultureInfo.CurrentCulture);

    public bool IsVideoStackEmpty => Clip is not null && _videoEffects.Count == 0;
    public bool IsAudioStackEmpty => Clip is not null && _audioEffects.Count == 0;

    /// <summary>Эффекты видео можно выбирать из списка.</summary>
    public bool IsAddingVideo
    {
        get => _isAddingVideo;
        private set => SetProperty(ref _isAddingVideo, value);
    }

    /// <summary>Эффекты звука можно выбирать из списка.</summary>
    public bool IsAddingAudio
    {
        get => _isAddingAudio;
        private set => SetProperty(ref _isAddingAudio, value);
    }

    /// <summary>Что набрано в поиске эффекта.</summary>
    public string FxSearch
    {
        get => _fxSearch;
        set
        {
            if (SetProperty(ref _fxSearch, value ?? ""))
            {
                FillFxKinds();
            }
        }
    }

    /// <summary>Виды эффектов видео, которых ещё нет в стопке.</summary>
    public IReadOnlyList<Choice> VideoFxKinds => _videoFxKinds;

    /// <summary>Виды эффектов звука, которых ещё нет в стопке.</summary>
    public IReadOnlyList<Choice> AudioFxKinds => _audioFxKinds;

    /// <summary>В поиске ничего не нашлось.</summary>
    public bool IsFxNothingFound => (_isAddingVideo || _isAddingAudio) && _videoFxKinds.Count == 0 && _audioFxKinds.Count == 0;

    /// <summary>Название вида эффекта для стопки.</summary>
    public string EffectNameOf(EffectKind kind) => kind switch
    {
        EffectKind.Picture => Strings.FxPicture,
        EffectKind.Lut => Strings.FxLut,
        EffectKind.Vignette => Strings.FxVignette,
        EffectKind.Grain => Strings.FxGrain,
        EffectKind.Denoise => Strings.FxDenoise,
        EffectKind.Caption => Strings.FxCaption,
        EffectKind.Motion => Strings.FxMotion,
        EffectKind.Volume => Strings.FxVolume,
        EffectKind.Equalizer => Strings.FxEq,
        EffectKind.NoiseReduction => Strings.FxAudioNoise,
        EffectKind.Evenness => Strings.FxEvenness,
        EffectKind.Fades => Strings.FxFades,
        _ => kind.ToString(),
    };

    /// <summary>Что этот эффект сейчас делает — коротко, второй строкой в стопке.</summary>
    public string EffectSummaryOf(EffectItem item)
    {
        var settings = item.Settings;
        var parts = new List<string>();

        void Signed(string label, int value) => parts.Add($"{label} {value.ToString("+0;−0;0", CultureInfo.CurrentCulture)}");
        void Whole(string label, int value, string? tail = null) => parts.Add($"{label} {value.ToString("0", CultureInfo.CurrentCulture)}{tail}");
        void Seconds(string label, TimeSpan value) => parts.Add($"{label} {Texts.Fill(Strings.Seconds, value.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture))}");

        switch (item.Kind)
        {
            case EffectKind.Picture:
                if (settings.Brightness != 0)
                {
                    Signed(Strings.MontageBrightness, settings.Brightness);
                }

                if (settings.Contrast != 0)
                {
                    Signed(Strings.MontageContrast, settings.Contrast);
                }

                if (settings.Saturation != 0)
                {
                    Signed(Strings.MontageSaturation, settings.Saturation);
                }

                if (settings.Zoom != 100)
                {
                    Whole(Strings.MontageZoom, settings.Zoom, " %");
                }

                if (settings.Sharpness != 0)
                {
                    Whole(Strings.MontageSharpness, settings.Sharpness);
                }

                break;
            case EffectKind.Lut:
                parts.Add(settings.Lut.Length == 0 ? Strings.MontageLutNone : Path.GetFileName(settings.Lut));
                break;
            case EffectKind.Vignette:
                Whole(Strings.MontageVignette, settings.Vignette, " %");
                break;
            case EffectKind.Grain:
                Whole(Strings.MontageGrain, settings.Grain, " %");
                break;
            case EffectKind.Denoise:
                Whole(Strings.MontageDenoise, settings.Denoise);
                break;
            case EffectKind.Caption:
                parts.Add(settings.Caption?.Text ?? Strings.MontageFxAsIs);
                break;
            case EffectKind.Motion:
                parts.Add(Strings.MontageMotion);
                break;
            case EffectKind.Volume:
                var db = 20 * Math.Log10(Math.Max(1, settings.Volume) / 100.0);
                parts.Add(db.ToString("+0.0;−0.0;0.0", CultureInfo.CurrentCulture) + " " + Strings.MontageDecibels);
                break;
            case EffectKind.Equalizer:
                parts.Add(string.Join(" · ", new[] { settings.EqLow, settings.EqLowMid, settings.EqMid, settings.EqHighMid, settings.EqHigh }
                    .Select(v => v.ToString("+0;−0;0", CultureInfo.CurrentCulture))));
                break;
            case EffectKind.NoiseReduction:
                Whole(Strings.FxAudioNoise, settings.AudioNoise);
                break;
            case EffectKind.Evenness:
                parts.Add(Strings.MontageFxOn);
                break;
            case EffectKind.Fades:
                Seconds(Strings.MontageFadeIn, settings.SoundFadeIn);
                Seconds(Strings.MontageFadeOut, settings.SoundFadeOut);
                break;
        }

        return parts.Count == 0 ? Strings.MontageFxAsIs : string.Join(" · ", parts);
    }

    /// <summary>Открывает в эффектах тот раздел, где настраивается этот вид.</summary>
    public void OpenEffect(EffectKind kind) => Part.Show(kind switch
    {
        EffectKind.Caption => EffectsPart.Caption,
        EffectKind.Motion => EffectsPart.Motion,
        EffectKind.Lut or EffectKind.Vignette or EffectKind.Grain => EffectsPart.Color,
        EffectKind.Volume or EffectKind.Equalizer or EffectKind.NoiseReduction or EffectKind.Evenness or EffectKind.Fades => EffectsPart.Sound,
        _ => EffectsPart.Picture,
    });

    /// <summary>Вид эффекта, который тянут мышью на кусок; null — ничего не тянут.</summary>
    public EffectKind? DraggedEffect
    {
        get => _draggedEffect;
        private set => SetProperty(ref _draggedEffect, value);
    }

    /// <summary>Кусок, над которым сейчас мышь с эффектом: его подсвечиваем.</summary>
    public int? EffectDropClip
    {
        get => _effectDropClip;
        set => SetProperty(ref _effectDropClip, value);
    }

    /// <summary>Какой эффект тащат словами: подсказка в строке состояния.</summary>
    public string? DraggedEffectName => _draggedEffect is { } kind ? EffectNameOf(kind) : null;

    /// <summary>Взяли эффект из списка: теперь его можно бросить на кусок дорожки.</summary>
    public void BeginEffectDrag(EffectKind kind)
    {
        DraggedEffect = kind;
        EffectDropClip = null;
        OnPropertyChanged(nameof(DraggedEffectName));
    }

    /// <summary>Подсказка, когда эффект уже потащили: куда его бросать.</summary>
    public void AnnounceEffectDrag()
    {
        if (DraggedEffect is { } kind)
        {
            _app.Show(Texts.Fill(Strings.MontageFxDragHint, EffectNameOf(kind)));
        }
    }

    /// <summary>Отпустили эффект над куском: он встаёт в стопку этого куска.</summary>
    /// <returns>true, если эффект добавлен.</returns>
    public bool DropEffect(int? clip)
    {
        if (DraggedEffect is not { } kind)
        {
            return false;
        }

        DraggedEffect = null;
        EffectDropClip = null;
        OnPropertyChanged(nameof(DraggedEffectName));
        if (clip is not { } index || index < 0 || index >= Shown.Clips.Count)
        {
            _app.Show(Strings.MontageFxDragCancel);
            return false;
        }

        AddEffectToClip(index, kind);
        return true;
    }

    /// <summary>Бросили мимо: ничего не меняется.</summary>
    public void CancelEffectDrag()
    {
        if (DraggedEffect is null)
        {
            return;
        }

        DraggedEffect = null;
        EffectDropClip = null;
        OnPropertyChanged(nameof(DraggedEffectName));
    }

    /// <summary>Сколько включённых эффектов на куске с этим номером.</summary>
    public int ClipEffectsAt(int index) =>
        index >= 0 && index < Shown.Clips.Count ? Shown.Clips[index].EffectStack.Items.Count(item => item.IsEnabled) : 0;

    /// <summary>Открывает вкладку эффектов: на куске видно, что на него наложено.</summary>
    public void OpenEffects()
    {
        Tab.Show(MontageTab.Effects);
        ShowTab();
    }

    /// <summary>Кладёт эффект в стопку куска с этим номером: так же, как «＋ добавить», но без выбора куска.</summary>
    public void AddEffectToClip(int index, EffectKind kind)
    {
        if (index < 0 || index >= Shown.Clips.Count)
        {
            return;
        }

        var clip = Shown.Clips[index];
        if (clip.EffectStack.Items.Any(i => i.Kind == kind))
        {
            // Один вид — один эффект в стопке: иначе настройки перекрыли бы друг друга.
            _app.Show(Texts.Fill(Strings.MontageFxAlready, EffectNameOf(kind)));
            Select(index);
            return;
        }

        var item = EffectItem.Of(kind, EffectKinds.Take(kind, clip.Effects));
        var stack = clip.EffectStack.Add(item);
        EditMain(
            m => m.With(index, m.Clips[index].WithStack(stack)),
            index,
            key: $"Fx {index} {kind}");
        Select(index);
        IsAddingVideo = IsAddingAudio = false;
        FillFxKinds();
        _app.Show(Texts.Fill(Strings.MontageFxAdded, EffectNameOf(kind)));
    }

    /// <summary>Включить или выключить эффект стопки.</summary>
    public void SetEffectEnabled(int index, bool enabled) => EditStack(stack => stack.WithEnabled(index, enabled));

    /// <summary>Убрать эффект из стопки.</summary>
    public void RemoveEffect(int index) => EditStack(stack => stack.RemoveAt(index));

    /// <summary>Переставить эффект на одну строку вверх или вниз среди эффектов той же половины.</summary>
    public void MoveEffect(int index, int step) => EditStack(stack =>
    {
        if (index < 0 || index >= stack.Count)
        {
            return stack;
        }

        var audio = stack.Items[index].IsAudio;
        for (var at = index + step; at >= 0 && at < stack.Count; at += step)
        {
            if (stack.Items[at].IsAudio == audio)
            {
                return stack.Move(index, at);
            }
        }

        return stack;
    });

    /// <summary>Перетаскивание: поставить эффект на место другого эффекта той же половины.</summary>
    public void MoveEffectTo(int index, int target) => EditStack(stack =>
    {
        if (index < 0 || index >= stack.Count || target < 0 || target >= stack.Count || index == target)
        {
            return stack;
        }

        return stack.Items[index].IsAudio == stack.Items[target].IsAudio ? stack.Move(index, target) : stack;
    });

    /// <summary>Показывает список видов, которых в стопке видео ещё нет.</summary>
    [RelayCommand]
    private void ShowAddVideo()
    {
        IsAddingAudio = false;
        IsAddingVideo = !IsAddingVideo;
        FillFxKinds();
    }

    /// <summary>Показывает список видов, которых в стопке звука ещё нет.</summary>
    [RelayCommand]
    private void ShowAddAudio()
    {
        IsAddingVideo = false;
        IsAddingAudio = !IsAddingAudio;
        FillFxKinds();
    }

    /// <summary>Кладёт выбранный вид в стопку.</summary>
    [RelayCommand]
    private void AddEffect(object? value)
    {
        if (Clip is not { } clip || value is not Choice { Value: EffectKind kind })
        {
            return;
        }

        var settings = EffectKinds.Take(kind, clip.Effects);
        EditStack(stack => stack.Add(EffectItem.Of(kind, settings)));
        IsAddingVideo = IsAddingAudio = false;
        FillFxKinds();
    }

    /// <summary>Правка стопки с записью в историю.</summary>
    private void EditStack(Func<EffectStack, EffectStack> change, string? key = null)
    {
        if (Clip is not { } clip)
        {
            return;
        }

        var stack = change(clip.EffectStack);
        if (!Equals(stack, clip.EffectStack))
        {
            EditClip(c => c.WithStack(stack), key);
        }
    }

    /// <summary>Перестраивает стопки, если стопка куска поменялась.</summary>
    private void ShowStacks()
    {
        var clip = Clip;
        var stack = clip?.EffectStack ?? EffectStack.Empty;
        if (Equals(_shownStacks.Clip, clip) && Equals(_shownStacks.Stack, stack))
        {
            return;
        }

        _shownStacks = (clip, stack);
        _videoEffects = RowsOf(stack, audio: false);
        _audioEffects = RowsOf(stack, audio: true);
        FillFxKinds();
        foreach (var name in new[]
        {
            nameof(VideoEffects), nameof(AudioEffects), nameof(VideoFxCount), nameof(AudioFxCount),
            nameof(IsVideoStackEmpty), nameof(IsAudioStackEmpty),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private List<EffectRow> RowsOf(EffectStack stack, bool audio)
    {
        var rows = new List<EffectRow>();
        var side = stack.Items.Where(i => i.IsAudio == audio).ToList();
        foreach (var (item, place) in side.Select((item, place) => (item, place)))
        {
            rows.Add(new EffectRow(this, item, stack.IndexOf(item.Kind), place == 0, place == side.Count - 1));
        }

        return rows;
    }

    /// <summary>Наполняет списки «добавить» теми видами, которых ещё нет в стопке.</summary>
    private void FillFxKinds()
    {
        var search = _fxSearch.Trim();
        var stack = Clip?.EffectStack ?? EffectStack.Empty;
        _videoFxKinds = Available(stack, audio: false, search);
        _audioFxKinds = Available(stack, audio: true, search);
        OnPropertyChanged(nameof(VideoFxKinds));
        OnPropertyChanged(nameof(AudioFxKinds));
        OnPropertyChanged(nameof(IsFxNothingFound));

        List<Choice> Available(EffectStack stack, bool audio, string search) =>
        [
            .. EffectKinds.All
                .Where(kind => EffectKinds.IsAudio(kind) == audio && stack.IndexOf(kind) < 0)
                .Select(kind => new Choice(kind, EffectNameOf(kind)))
                .Where(choice => search.Length == 0 || choice.Text.Contains(search, StringComparison.CurrentCultureIgnoreCase)),
        ];
    }
}

/// <summary>Строка стопки эффектов: включён ли, что делает, переставить или убрать.</summary>
public sealed partial class EffectRow : ObservableObject
{
    private readonly MontageViewModel _owner;

    public EffectRow(MontageViewModel owner, EffectItem item, int index, bool isFirst, bool isLast)
    {
        (_owner, Item, Index, IsFirst, IsLast) = (owner, item, index, isFirst, isLast);
    }

    public EffectItem Item { get; }

    /// <summary>Место в полной стопке куска: по нему правятся эффект и его порядок.</summary>
    public int Index { get; }

    public EffectKind Kind => Item.Kind;

    public bool IsAudio => Item.IsAudio;

    public string Name => _owner.EffectNameOf(Kind);

    public string Summary => _owner.EffectSummaryOf(Item);

    public bool IsFirst { get; }

    public bool IsLast { get; }

    /// <summary>Эффект включён: снятая галочка оставляет настройки, но не меняет кадр.</summary>
    public bool IsEnabled
    {
        get => Item.IsEnabled;
        set
        {
            if (value != Item.IsEnabled)
            {
                _owner.SetEffectEnabled(Index, value);
            }
        }
    }

    /// <summary>Эффект выключен — строка бледнее.</summary>
    public bool IsOff => !Item.IsEnabled;

    public bool CanMoveUp => !IsFirst;

    public bool CanMoveDown => !IsLast;

    [RelayCommand]
    private void MoveUp() => _owner.MoveEffect(Index, -1);

    [RelayCommand]
    private void MoveDown() => _owner.MoveEffect(Index, 1);

    [RelayCommand]
    private void Remove() => _owner.RemoveEffect(Index);

    [RelayCommand]
    private void Open() => _owner.OpenEffect(Kind);
}
