// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Расширенный режим: дорожки, тексты, метки, список файлов.</summary>
public sealed partial class MontageViewModel
{
    /// <summary>Номер новой дорожки, на которую ставят кусок.</summary>
    public const int NewRow = -1;

    // Метка ближе этого к указателю убирается той же кнопкой, что и ставится.
    private const double MarkReach = 0.3;
    private static readonly TimeSpan TextLength = TimeSpan.FromSeconds(4);

    private readonly List<MediaInfo> _bin = [];
    private TimeSpan? _mark;
    private bool _isCaptionBoxed;
    private bool _isCaptionSmooth;

    /// <summary>Дорожки сверху вниз.</summary>
    public ObservableCollection<LayerRow> Rows { get; } = [];

    /// <summary>Файлы слева.</summary>
    public ObservableCollection<BinFile> Bin { get; } = [];

    public Knob ItemSize { get; private set; } = null!;
    public Knob ItemX { get; private set; } = null!;
    public Knob ItemY { get; private set; } = null!;
    public Knob ItemOpacity { get; private set; } = null!;
    public Knob ItemFadeIn { get; private set; } = null!;
    public Knob ItemFadeOut { get; private set; } = null!;
    public Picker NoteColor { get; private set; } = null!;

    public bool IsExtended
    {
        get => _app.Settings.MontageExtended;
        set
        {
            if (value != _app.Settings.MontageExtended)
            {
                _app.Settings.MontageExtended = value;
                (_item, _mark) = (null, null);
                ShowMode();
                Refresh();
                OnPropertyChanged(nameof(IsClipMonitorSeen));
                OnPropertyChanged(nameof(IsMixerSeen));
            }
        }
    }

    /// <summary>Куски липнут к указателю, меткам и соседям.</summary>
    public bool IsMagnet
    {
        get => _app.Settings.MontageMagnet;
        set { _app.Settings.MontageMagnet = value; OnPropertyChanged(); }
    }

    /// <summary>Правка главной дорожки двигает остальное следом.</summary>
    public bool IsRipple
    {
        get => _app.Settings.MontageRipple;
        set { _app.Settings.MontageRipple = value; OnPropertyChanged(); }
    }

    public bool IsBinOpen
    {
        get => _app.Settings.MontageFiles;
        set
        {
            _app.Settings.MontageFiles = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsBinSeen));
            OnPropertyChanged(nameof(IsFilesSeen));
            OnPropertyChanged(nameof(IsFxBrowserSeen));
            OnPropertyChanged(nameof(IsScopesSeen));
            // Графики читают кадр из плеера: пока панель закрыта, его незачем разбирать.
            ReadScope(isForced: true);
        }
    }

    public bool IsBinSeen => IsExtended && IsBinOpen;

    /// <summary>Микшер стоит справа от дорожек; в простом режиме его нет.</summary>
    public bool IsMixerSeen => IsExtended;

    /// <summary>Выбранный кусок дополнительной дорожки.</summary>
    public LayerItem? Item => _item is { } id ? _montage.Find(id) : null;

    /// <summary>Выбранная метка.</summary>
    public MontageMark? Mark => _mark is { } at ? _montage.Marks.FirstOrDefault(m => m.At == at) : null;

    /// <summary>Есть то, чего в простом виде не видно.</summary>
    public bool IsMoreHidden => !IsExtended && (_montage.Layers.Any(l => l.Items.Count > 0) || _montage.Marks.Count > 0 || _montage.IsLayered);

    // Что видно на панели справа.
    public bool IsMarkSeen => IsCutTab && Mark is not null;
    public bool IsTextSeen => IsCutTab && Mark is null && Item?.Text is not null;
    public bool IsClipSeen => IsCutTab && Mark is null && Clip is not null;
    public bool IsItemSeen => IsCutTab && Mark is null && Item is not null;
    public bool IsPlaceSeen => IsItemSeen && Item!.Clip is not null && _montage.LayerOf(Item.Id)!.Kind == LayerKind.Video;
    public bool IsFadeSeen => IsItemSeen && Item!.Clip is not null;
    public bool IsNoteSeen => IsExtended && IsClipSeen;
    public bool IsOutputSeen => IsExtended ? IsWholeTab : IsCutTab;
    public bool IsEffectsSeen => IsEffectsTab && Clip is not null;

    /// <summary>Переход показан: он открывается разделом внутри эффектов, своей вкладки у него больше нет.</summary>
    public bool IsTransitionSeen => IsTransitionPart && Clip is not null;

    /// <summary>Полоска разделов видна и у перехода: иначе из раздела перехода не выйти.</summary>
    public bool IsPartsBoxSeen => IsEffectsSeen;

    /// <summary>Правая колонка свойств показана.</summary>
    public bool IsEffectsBoxSeen => IsEffectsTab && Clip is not null;

    /// <summary>Стопки и настройки эффектов видны, когда это не переход.</summary>
    public bool IsEffectsBodySeen => IsEffectsSeen && !IsTransitionPart;
    /// <summary>
    /// Полка эффектов над дорожками: она осталась простому режиму, где левого дока с эффектами нет.
    /// В расширенном режиме эффекты берут из дока «Эффекты» слева, как в Kdenlive.
    /// </summary>
    public bool IsShelfSeen => HasClips && !IsExtended;

    /// <summary>В расширенном режиме о способе сохранения говорится, только если начать нельзя.</summary>
    public bool IsSaySeen => !IsExtended || SayTone == Tone.Bad;

    public bool IsPartSeen => IsEffectsSeen && !IsTransitionPart;
    public bool IsClipNeeded => IsEffectsTab && Clip is null;
    public bool IsMainClip => Item is null;
    public bool CanShift => HasSeveralClips && Item is null;

    /// <summary>Настройки надписи: текста на своей дорожке или надписи на куске.</summary>
    public bool IsCaptionSeen => IsTextSeen || (IsEffectsSeen && IsCaptionPart && (!IsExtended || HasCaption));

    public bool IsManyTextsSeen => IsEffectsSeen && IsCaptionPart && !IsExtended;
    public bool IsAddTextSeen => IsTextSeen || (IsEffectsSeen && IsCaptionPart && IsExtended);

    public string MarkTitle => Mark is { } mark ? Texts.Fill(Strings.MontageMarkTitle, Texts.Position(mark.At)) : "";
    public string AtText => Item is { } item ? Texts.TimeCode(item.At) : "";
    public string LengthText => Item is { } item ? Texts.TimeCode(item.Length) : "";

    public string NoteText
    {
        get => Mark?.Note ?? Clip?.Note ?? "";
        set
        {
            if (value == NoteText)
            {
                return;
            }

            if (Mark is { } mark)
            {
                EditMark(mark with { Note = value }, "note");
            }
            else if (Clip is not null)
            {
                NoteClip(c => c with { Note = value }, "note");
            }
        }
    }

    public bool IsCaptionBoxed
    {
        get => _isCaptionBoxed;
        set { _isCaptionBoxed = value; ChangeCaption(); }
    }

    public bool IsCaptionSmooth
    {
        get => _isCaptionSmooth;
        set { _isCaptionSmooth = value; ChangeCaption(); }
    }

    private MontageCaption? CaptionNow => Item is { } item ? item.Text ?? item.Clip!.Effects.Caption : Clip?.Effects.Caption;

    /// <summary>Нужно место для ввода: только что поставили метку или текст.</summary>
    public event Action<bool>? WantsText;

    /// <summary>Выбирает кусок дополнительной дорожки.</summary>
    public void SelectItem(int id)
    {
        if (_montage.Find(id) is not null && (id != _item || _mark is not null))
        {
            (_item, _mark, _lastChange) = (id, null, null);
            if (Clip is not null && !MontagePlanner.Accepts(Clip.Source))
            {
                // У звука меняются скорость и сам звук.
                OpenPart(MontagePlanner.HasSound(Clip.Source) ? EffectsPart.Sound : EffectsPart.Speed);
            }

            ShowPart();
            ShowClip();
            Timeline.Refresh();
        }
    }

    public void SelectMark(TimeSpan at)
    {
        _mark = at;
        Tab.Show(MontageTab.Cut);
        ShowTab();
        ShowClip();
        Timeline.Refresh();
    }

    /// <summary>Место, к которому прилипнет край, или null.</summary>
    /// <param name="reach">С какого расстояния липнуть, в секундах.</param>
    /// <param name="item">Кусок, который тянут: сам к себе он не липнет.</param>
    /// <param name="clip">То же для главной дорожки.</param>
    public double? Near(double time, double reach, int? item = null, int? clip = null)
    {
        if (!IsMagnet)
        {
            return null;
        }

        var places = _montage.Marks.Select(m => m.At.TotalSeconds).Append(0).Append(Player.Position)
            .Concat(_montage.Layers.SelectMany(l => l.Items).Where(i => i.Id != item).SelectMany(i => new[] { i.At.TotalSeconds, i.End.TotalSeconds }))
            .Concat(Enumerable.Range(0, _montage.Clips.Count).Where(i => i != clip).SelectMany(i => new[] { _montage.StartOf(i).TotalSeconds, _montage.EndOf(i).TotalSeconds }));
        var near = places.MinBy(p => Math.Abs(p - time));
        return Math.Abs(near - time) <= reach ? near : null;
    }

    public bool IsLockedRow(int row) => IsExtended && StateOf(row).IsLocked;

    /// <summary>Запертую дорожку пробуют сдвинуть мышью.</summary>
    public void StartLocked() => _app.Show(Strings.MontageLocked);

    /// <summary>Где был край куска, пока его не начали тянуть.</summary>
    public double EdgeBefore(bool isStart) => _beforeDrag is not { } before ? 0
        : before.Item is { } id && before.Montage.Find(id) is { } item ? (isStart ? item.At : item.End).TotalSeconds
        : (isStart ? before.Montage.StartOf(before.Selected) : before.Montage.EndOf(before.Selected)).TotalSeconds;

    /// <summary>Щёлкнули по свободному месту: выбран снова кусок главной дорожки под указателем.</summary>
    public void Unselect()
    {
        if (_item is not null || _mark is not null)
        {
            Select(Selected);
        }
    }

    public void StartItemDrag(int id)
    {
        if (IsLocked(_montage.LayerOf(id)!.Id))
        {
            return;
        }

        SelectItem(id);
        Player.Pause();
        _beforeDrag = new State(_montage, Selected, id, Player.Position);
        Timeline.Hold();
    }

    /// <summary>Ставит выбранный кусок на другое место или на другую дорожку.</summary>
    /// <param name="row">Номер дорожки, 0 – главная, <see cref="NewRow"/> – новая.</param>
    /// <param name="at">С какой секунды.</param>
    public void MoveTo(int row, double at)
    {
        var place = TimeSpan.FromSeconds(Math.Max(0, at));
        if (Item is { } item)
        {
            var from = _montage.LayerOf(item.Id)!;
            if (IsLocked(from.Id) || (row >= 0 && IsLocked(row)))
            {
                return;
            }

            if (row == 0)
            {
                PutOnMain(m => m.Without(item.Id), item.Clip!, place);
            }
            else if (row == NewRow)
            {
                EditItem(item.Id, m => Added(m, from.Kind, out var layer).With(layer, item with { At = place }), item.Id);
            }
            else
            {
                EditItem(item.Id, m => m.With(row, item with { At = place }), item.Id);
            }

            return;
        }

        if (IsLocked(0) || (row > 0 && IsLocked(row)))
        {
            return;
        }

        var (index, clip) = (Selected, _montage.Clips[Selected]);
        if (row == 0)
        {
            var (changed, now) = _montage.Take(index, IsRipple).Insert(clip, place, IsRipple);
            if (!changed.Clips.SequenceEqual(_montage.Clips))
            {
                EditMain(_ => changed, now, m => EdgeOf(m, now, isStart: true));
            }
        }
        else if (_montage.Clips.Count == 1)
        {
            _app.Show(Strings.MontageLastClip);
        }
        else
        {
            var id = 0;
            Apply(
                m =>
                {
                    var taken = Settle(m.Take(index, IsRipple), m);
                    if (row == NewRow)
                    {
                        taken = Added(taken, LayerKind.Video, out row);
                    }

                    id = taken.NextId;
                    return taken.With(row, new LayerItem(id, place) { Clip = clip with { Gap = TimeSpan.Zero, Transition = TransitionKind.Cut } });
                },
                0,
                null);
            SelectItem(id);
        }
    }

    /// <summary>Ставит файл из списка на дорожку. Если он туда не подходит, для него появится новая.</summary>
    public void Put(MediaInfo media, int row, double at)
    {
        var place = TimeSpan.FromSeconds(Math.Max(0, at));
        var hasVideo = MontagePlanner.Accepts(media);
        if (!hasVideo && !MontagePlanner.HasSound(media))
        {
            _app.Show(Texts.Fill(Strings.MontageNothingFits, Path.GetFileName(media.Path)));
            return;
        }

        if (!HasClips && !hasVideo)
        {
            _app.Show(Strings.MontageVideoFirst);
            return;
        }

        var clip = new MontageClip(media, TimeSpan.Zero, media.Duration!.Value);
        if (!HasClips || (row == 0 && hasVideo))
        {
            PutInMainAt(clip, place);
            return;
        }

        var kind = KindOf(row);
        if (kind is null || kind == LayerKind.Text || (kind == LayerKind.Video && (!hasVideo || row == 0)) || (kind == LayerKind.Audio && !MontagePlanner.HasSound(media)))
        {
            (row, kind) = (NewRow, hasVideo ? LayerKind.Video : LayerKind.Audio);
        }

        if (row != NewRow && IsLocked(row))
        {
            return;
        }

        Place(row, kind!.Value, new LayerItem(0, place) { Clip = clip });
    }

    /// <summary>
    /// Кусок встаёт туда, куда его бросили: место под ним режется на две половины,
    /// а брошенное ложится между ними. Так бросок в середину не уезжает ни в начало, ни в конец.
    /// </summary>
    private void PutInMainAt(MontageClip clip, TimeSpan at)
    {
        var shortest = TimeSpan.FromSeconds(Shortest);
        if (IsLocked(0) || !HasClips || at <= TimeSpan.Zero)
        {
            PutOnMain(m => m, clip, at);
            return;
        }

        var (index, time) = At(at.TotalSeconds);
        var under = _montage.Clips[index];
        // На самом начале или на самом конце куска резать нечего – обычная вставка.
        if (time - under.Start < shortest || under.End - time < shortest)
        {
            PutOnMain(m => m, clip, at);
            return;
        }

        EditMain(
            m =>
            {
                var cut = m with
                {
                    Clips =
                    [
                        .. m.Clips.Take(index), under with { End = time, Transition = TransitionKind.Cut },
                        under with { Start = time, Gap = TimeSpan.Zero, Note = "" }, .. m.Clips.Skip(index + 1),
                    ],
                };
                // Брошенный кусок раздвигает хвост, а не ищет свободное место рядом.
                return cut.Insert(clip, at, isPushing: true).Montage;
            },
            index + 1);
    }

    /// <summary>Двойной щелчок по файлу: видео встаёт в конец, звук – под указатель.</summary>
    public void Put(MediaInfo media)
    {
        if (MontagePlanner.Accepts(media))
        {
            Put(media, 0, _montage.MainLength.TotalSeconds);
            return;
        }

        var at = TimeSpan.FromSeconds(Player.Position);
        Put(media, FreeRow(LayerKind.Audio, at, media.Duration ?? TimeSpan.Zero), at.TotalSeconds);
    }

    /// <summary>Читает файлы и ставит их на дорожку друг за другом.</summary>
    public async Task PutFilesAsync(IReadOnlyList<string> paths, int row, double at)
    {
        List<MediaInfo> ready = [];
        List<string> broken = [];
        await foreach (var (path, media) in _app.ReadFilesAsync(paths))
        {
            if (media is null)
            {
                broken.Add(Path.GetFileName(path));
            }
            else
            {
                ready.Add(media);
            }
        }

        foreach (var media in ready)
        {
            Keep(media);
            var before = _montage;
            Put(media, row, at);
            if (_montage != before)
            {
                at += media.Duration?.TotalSeconds ?? 0;
                row = row == NewRow && _item is { } id ? _montage.LayerOf(id)!.Id : row;
            }
        }

        ShowBin();
        if (broken.Count > 0)
        {
            _app.Show(Texts.Fill(Strings.CannotRead, Texts.Names(broken)));
        }
    }

    /// <summary>Ввели, где начинается кусок другой дорожки или сколько виден текст.</summary>
    public void SetItemTime(bool isLength, string text)
    {
        if (Item is { } item && Texts.ParseTime(text) is { } time && Texts.TimeCode(time) != (isLength ? LengthText : AtText))
        {
            var row = _montage.LayerOf(item.Id)!.Id;
            var changed = isLength ? item with { TextLength = TimeSpan.FromSeconds(Math.Max(Shortest, time.TotalSeconds)) } : item with { At = time };
            EditItem(item.Id, m => isLength ? m.Replace(changed) : m.With(row, changed), item.Id, m => m.Find(item.Id)!.At.TotalSeconds);
        }

        OnPropertyChanged(nameof(AtText));
        OnPropertyChanged(nameof(LengthText));
    }

    [RelayCommand(CanExecute = nameof(HasClips))]
    private void Duplicate()
    {
        if (Item is { } item)
        {
            var row = _montage.LayerOf(item.Id)!.Id;
            var id = _montage.NextId;
            EditItem(item.Id, m => m.With(row, item with { Id = id, At = item.End }), id);
        }
        else if (Mark is null)
        {
            var index = Selected;
            EditMain(
                m => m with { Clips = [.. m.Clips.Take(index + 1), m.Clips[index] with { Gap = TimeSpan.Zero, Note = "" }, .. m.Clips.Skip(index + 1)] },
                index + 1,
                m => EdgeOf(m, index + 1, isStart: true));
        }
    }

    /// <summary>Добавляет текст у указателя. Если это место занято, текст встаёт на другую дорожку.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void AddText()
    {
        if (!IsExtended)
        {
            IsExtended = true;
        }

        var at = TimeSpan.FromSeconds(Player.Position);
        AddTextTo(FreeRow(LayerKind.Text, at, TextLength), at);
    }

    [RelayCommand]
    private void AddTextRow() => AddTextTo(NewRow, TimeSpan.FromSeconds(Player.Position));

    [RelayCommand]
    private Task AddVideoRow() => PickAsync(NewRow, ConverterViewModel.VideoExtensions, Strings.KindVideo);

    [RelayCommand]
    private Task AddSoundRow() => PickAsync(NewRow, ConverterViewModel.MediaExtensions, Strings.FilterVideo, isSound: true);

    /// <summary>Ставит метку у указателя или убирает ту, что уже там.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void ToggleMark()
    {
        var at = TimeSpan.FromSeconds(Math.Round(Player.Position, 3));
        if (_montage.Marks.Where(m => Math.Abs((m.At - at).TotalSeconds) < MarkReach).MinBy(m => Math.Abs((m.At - at).TotalSeconds)) is { } old)
        {
            if (IsMarksLocked)
            {
                // Запертые метки не убираются, пока их не разблокируют.
                _app.Show(Strings.MontageMarkLocked);
                return;
            }

            Edit(m => m with { Marks = [.. m.Marks.Where(x => x != old)] }, Selected);
            _mark = null;
            ShowClip();
            return;
        }

        Edit(m => m with { Marks = [.. m.Marks.Append(new MontageMark(at, "")).OrderBy(x => x.At)] }, Selected);
        SelectMark(at);
        WantsText?.Invoke(true);
    }

    [RelayCommand]
    private void RemoveMark()
    {
        if (IsMarksLocked)
        {
            _app.Show(Strings.MontageMarkLocked);
            return;
        }

        if (Mark is { } mark)
        {
            Edit(m => m with { Marks = [.. m.Marks.Where(x => x != mark)] }, Selected);
            _mark = null;
            ShowClip();
        }
    }

    [RelayCommand]
    private void ToggleEye(LayerRow row) => SetState(row, row.State with { IsHidden = !row.State.IsHidden });

    [RelayCommand]
    private void ToggleSound(LayerRow row) => SetState(row, row.State with { IsMuted = !row.State.IsMuted });

    [RelayCommand]
    private void ToggleLock(LayerRow row) => SetState(row, row.State with { IsLocked = !row.State.IsLocked });

    [RelayCommand]
    private void ToggleMagnet() => IsMagnet = !IsMagnet;

    [RelayCommand]
    private void ToggleRipple() => IsRipple = !IsRipple;

    [RelayCommand]
    private void ToggleBin() => IsBinOpen = !IsBinOpen;

    [RelayCommand]
    private async Task RenameRow(LayerRow row)
    {
        var dialog = new DialogViewModel(Strings.MontageRenameTitle) { InputLabel = Strings.MontageRenameTitle, Input = row.Name };
        dialog.With("cancel", Strings.Cancel).With("ok", Strings.Save, isPrimary: true);
        if (await _app.AskAsync(dialog) == "ok" && dialog.Input.Trim() is { Length: > 0 } name)
        {
            Edit(m => m.With(LayerIn(m, row) with { Name = name }), Selected);
        }
    }

    [RelayCommand]
    private Task AddToRow(LayerRow row) => row.Kind == LayerKind.Audio
        ? PickAsync(row.Id, ConverterViewModel.MediaExtensions, Strings.FilterVideo)
        : PickAsync(row.Id, ConverterViewModel.VideoExtensions, Strings.KindVideo);

    [RelayCommand]
    private void RaiseRow(LayerRow row) => ShiftRow(row, -1);

    [RelayCommand]
    private void LowerRow(LayerRow row) => ShiftRow(row, 1);

    [RelayCommand]
    private void RemoveRow(LayerRow row)
    {
        if (!IsLocked(row.Id))
        {
            Edit(m => m with { Layers = [.. m.Layers.Where(l => l.Id != row.Id)] }, Selected);
        }
    }

    [RelayCommand]
    private void PutFile(BinFile file) => Put(file.Media);

    [RelayCommand]
    private void PutFileHere(BinFile file) => Put(file.Media, NewRow, Player.Position);

    [RelayCommand]
    private void Forget(BinFile file)
    {
        if (!file.IsUsed)
        {
            _bin.Remove(file.Media);
            ShowBin();
        }
    }

    private void CreateLayers()
    {
        ItemSize = Frame(Strings.MontageSize, 10, 200, (f, v) => f with { Size = v });
        ItemX = Frame(Strings.MontageFromLeft, -100, 100, (f, v) => f with { X = v });
        ItemY = Frame(Strings.MontageFromTop, -100, 100, (f, v) => f with { Y = v });
        ItemOpacity = Frame(Strings.MontageSolid, 0, 100, (f, v) => f with { Opacity = v });
        ItemFadeIn = Fade(Strings.MontageAppear, (i, t) => i with { FadeIn = t });
        ItemFadeOut = Fade(Strings.MontageVanish, (i, t) => i with { FadeOut = t });
        NoteColor = new Picker(
            [
                new(MontageMark.DefaultColor, Strings.MontageYellow), new("FF6B5E", Strings.MontageRed),
                new("6FE3A1", Strings.MontageGreen), new("7FC4FF", Strings.MontageBlue),
            ],
            MontageMark.DefaultColor,
            v =>
            {
                if (Mark is { } mark)
                {
                    EditMark(mark with { Color = (string)v! });
                }
                else if (Clip is not null)
                {
                    NoteClip(c => c with { NoteColor = (string)v! });
                }
            });
        ShowMode();

        Knob Frame(string label, double from, double to, Func<ItemFrame, int, ItemFrame> change) =>
            new(label, from, to, 1, v => $"{v:0} %", v => ChangeItem(i => i with { Frame = change(i.Frame, (int)v) }, label));
        Knob Fade(string label, Func<LayerItem, TimeSpan, LayerItem> change) => new(
            label, 0, 5, 0.1,
            v => v == 0 ? Strings.MontageFadeNone : Texts.Fill(Strings.Seconds, v.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)),
            v => ChangeItem(i => change(i, TimeSpan.FromSeconds(v)), label));
    }

    private void ShowMode()
    {
        Tab.Find(MontageTab.Cut).Text = IsExtended ? Strings.MontageTabClip : Strings.MontageTabCut;

        OnPropertyChanged(nameof(IsExtended));
        OnPropertyChanged(nameof(IsBinSeen));
        ShowPanels();
    }

    private void ShowPanels()
    {
        foreach (var name in new[]
        {
            nameof(IsMarkSeen), nameof(IsTextSeen), nameof(IsClipSeen), nameof(IsItemSeen), nameof(IsPlaceSeen), nameof(IsFadeSeen), nameof(IsNoteSeen), nameof(IsOutputSeen),
            nameof(IsEffectsSeen), nameof(IsPartSeen), nameof(IsTransitionSeen), nameof(IsPartsBoxSeen), nameof(IsEffectsBodySeen), nameof(IsEffectsBoxSeen), nameof(IsSaySeen), nameof(IsClipNeeded), nameof(IsMainClip), nameof(CanShift), nameof(IsCaptionSeen), nameof(IsManyTextsSeen), nameof(IsAddTextSeen), nameof(IsMoreHidden),
            nameof(IsFilesSeen), nameof(IsScopesSeen), nameof(IsShelfSeen), nameof(IsMotionPlace), nameof(IsMotionKey), nameof(IsMotionSeen), nameof(IsKeySeen), nameof(HasMotionKeys),
        })
        {
            OnPropertyChanged(name);
        }

        ShowStacks();
    }

    /// <summary>Показывает настройки выбранного куска другой дорожки, его пометку или метку.</summary>
    private void ShowItem()
    {
        if (Item is { } item)
        {
            ItemSize.Show(item.Frame.Size);
            ItemX.Show(item.Frame.X);
            ItemY.Show(item.Frame.Y);
            ItemOpacity.Show(item.Frame.Opacity);
            ItemFadeIn.Show(item.FadeIn.TotalSeconds);
            ItemFadeOut.Show(item.FadeOut.TotalSeconds);
            Mask.Show(item.Frame.Shape);
            Blend.Show(item.Frame.Blend);
        }

        var isPicture = Clip is null || MontagePlanner.Accepts(Clip.Source);
        Part.Find(EffectsPart.Picture).IsEnabled = Part.Find(EffectsPart.Color).IsEnabled = Part.Find(EffectsPart.Caption).IsEnabled = isPicture;
        NoteColor.Show(Mark?.Color ?? Clip?.NoteColor);
        OnPropertyChanged(nameof(MarkTitle));
        OnPropertyChanged(nameof(NoteText));
        OnPropertyChanged(nameof(AtText));
        OnPropertyChanged(nameof(LengthText));
        ShowPanels();
    }

    /// <summary>Обновляет заголовки дорожек.</summary>
    private void ShowRows()
    {
        var audio = _montage.Layers.Count(l => l.Kind != LayerKind.Audio);
        var layers = _montage.Layers.Select(l => (l.Id, l.Kind, l.Name, l.State)).ToList();
        layers.Insert(audio, (0, LayerKind.Video, $"{Strings.MontageTrackVideo} 1", _montage.Main));
        if (!layers.Select(l => l.Id).SequenceEqual(Rows.Select(r => r.Id)))
        {
            Rows.Clear();
            foreach (var layer in layers)
            {
                Rows.Add(new LayerRow(this, layer.Id, layer.Kind));
            }
        }

        // Значки как в Kdenlive: картинка и текст нумеруются снизу вверх (главная – V1),
        // звук – сверху вниз (A1, A2).
        var pictures = layers.Count(l => l.Kind != LayerKind.Audio);
        var (sound, seen, top) = (0, 0, 0.0);
        for (var i = 0; i < Rows.Count && i < layers.Count; i++)
        {
            var (row, layer) = (Rows[i], layers[i]);
            (row.Name, row.State, row.Top) = (layer.Name, layer.State, top);
            if (layer.Kind == LayerKind.Audio)
            {
                row.Badge = "A" + ++sound;
            }
            else
            {
                row.Badge = "V" + (pictures - ++seen + 1);
            }

            top += row.Height;
        }

        Timeline.Rows = top;
        Timeline.MarkLane = _montage.Marks.Count > 0 ? 22 : 0;
    }

    /// <summary>Запоминает файл в списке слева.</summary>
    private void Keep(MediaInfo media)
    {
        if (_bin.FindIndex(m => m.Path.Equals(media.Path, StringComparison.OrdinalIgnoreCase)) is var index && index < 0)
        {
            _bin.Add(media);
        }
    }

    private void ShowBin()
    {
        var used = _montage.Sources.Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var media in _montage.Sources)
        {
            Keep(media);
        }

        foreach (var gone in Bin.Where(f => !_bin.Contains(f.Media)).ToList())
        {
            Bin.Remove(gone);
        }

        foreach (var media in _bin.Where(m => Bin.All(f => f.Media != m)).ToList())
        {
            var file = new BinFile(this, media);
            Bin.Add(file);
            if (file.HasVideo)
            {
                _ = LoadAsync(file);
            }
        }

        foreach (var file in Bin)
        {
            file.IsUsed = used.Contains(file.Media.Path);
        }

        async Task LoadAsync(BinFile file) =>
            file.Picture = await _app.FrameAsync(file.Media, (file.Media.Duration ?? TimeSpan.Zero) * 0.3, 160);
    }

    private async Task PickAsync(int row, IEnumerable<string> extensions, string filter, bool isSound = false)
    {
        if (await _app.PickFilesAsync(Strings.AddFiles, filter, extensions) is { Count: > 0 } paths)
        {
            if (row == NewRow && isSound)
            {
                // Звук видео тоже можно взять отдельно, поэтому дорожку выбираем сами.
                Edit(m => Added(m, LayerKind.Audio, out row), Selected);
            }

            await PutFilesAsync(paths, row, row == 0 ? _montage.MainLength.TotalSeconds : Player.Position);
        }
    }

    private void AddTextTo(int row, TimeSpan at)
    {
        Place(row, LayerKind.Text, new LayerItem(0, at) { Text = Caption(Strings.MontageTrackText), TextLength = TextLength });
        Tab.Show(MontageTab.Cut);
        ShowTab();
        WantsText?.Invoke(false);
    }

    private void Place(int row, LayerKind kind, LayerItem item)
    {
        var id = 0;
        Apply(
            m =>
            {
                if (row == NewRow)
                {
                    m = Added(m, kind, out row);
                }

                id = m.NextId;
                return m.With(row, item with { Id = id });
            },
            Selected,
            null);
        SelectItem(id);
        Refresh();
    }

    private void PutOnMain(Func<Montage, Montage> before, MontageClip clip, TimeSpan at)
    {
        if (IsLocked(0))
        {
            return;
        }

        var start = before(_montage);
        var (changed, index) = start.Insert(clip, at, IsRipple || start.Clips.Count == 0);
        Apply(_ => IsRipple ? changed.Follow(start) : changed, index, null, m => EdgeOf(m, index, isStart: true));
    }

    /// <summary>Добавляет дорожку и даёт ей имя.</summary>
    private static Montage Added(Montage montage, LayerKind kind, out int id)
    {
        id = montage.NextId;
        var name = kind switch { LayerKind.Text => Strings.MontageTrackText, LayerKind.Video => Strings.MontageTrackVideo, _ => Strings.MontageTrackSound };
        var names = montage.Layers.Select(l => l.Name).ToHashSet();
        // «Видео 1» – это главная дорожка.
        var number = kind == LayerKind.Video ? 2 : 1;
        string Full() => number == 1 ? name : $"{name} {number}";
        while (names.Contains(Full()))
        {
            number++;
        }

        return montage.WithLayer(kind, Full());
    }

    /// <summary>Дорожка этого вида, где это место свободно; иначе новая.</summary>
    private int FreeRow(LayerKind kind, TimeSpan at, TimeSpan length) =>
        _montage.Layers.FirstOrDefault(l => l.Kind == kind && !l.State.IsLocked && l.Items.All(i => i.End <= at || i.At >= at + length))?.Id ?? NewRow;

    private LayerKind? KindOf(int row) => row == 0 ? LayerKind.Video : _montage.Layers.FirstOrDefault(l => l.Id == row)?.Kind;

    private TrackState StateOf(int row) => row == 0 ? _montage.Main : _montage.Layers.FirstOrDefault(l => l.Id == row)?.State ?? default;

    /// <summary>Запертую дорожку менять нельзя, и об этом нужно сказать.</summary>
    private bool IsLocked(int row)
    {
        if (!IsLockedRow(row))
        {
            return false;
        }

        _app.Show(Strings.MontageLocked);
        ShowClip();
        return true;
    }

    private static MontageLayer LayerIn(Montage montage, LayerRow row) => montage.Layers.First(l => l.Id == row.Id);

    private void SetState(LayerRow row, TrackState state) =>
        Edit(m => row.IsMain ? m with { Main = state } : m.With(LayerIn(m, row) with { State = state }), Selected);

    private void ShiftRow(LayerRow row, int by)
    {
        var layers = _montage.Layers.ToList();
        var index = layers.FindIndex(l => l.Id == row.Id);
        if (index >= 0 && index + by >= 0 && index + by < layers.Count && layers[index + by].Kind == row.Kind)
        {
            (layers[index], layers[index + by]) = (layers[index + by], layers[index]);
            Edit(m => m with { Layers = layers }, Selected);
        }
    }

    /// <summary>Правка главной дорожки: остальное следует за ней или остаётся на месте.</summary>
    /// <param name="isSettled">Остальное уже расставлено.</param>
    private void EditMain(Func<Montage, Montage> change, int select, Func<Montage, double>? position = null, string? key = null, bool isSettled = false)
    {
        if (!IsLocked(0))
        {
            Apply(m => isSettled ? change(m) : Settle(change(m), m), select, null, position, key);
        }
    }

    private Montage Settle(Montage now, Montage before) => !IsExtended || IsRipple ? now.Follow(before) : now.Keep(before);

    /// <param name="select">Какой кусок потом выбран.</param>
    private void EditItem(int id, Func<Montage, Montage> change, int? select, Func<Montage, double>? position = null, string? key = null)
    {
        if (!IsLocked(_montage.LayerOf(id)!.Id))
        {
            Apply(change, Selected, select, position, key);
        }
    }

    private void ChangeItem(Func<LayerItem, LayerItem> change, string key)
    {
        if (Item is { } item)
        {
            EditItem(item.Id, m => m.Replace(change(item)), item.Id, key: $"{key} i{item.Id}");
        }
    }

    private void EditMark(MontageMark mark, string? key = null) =>
        Edit(m => m with { Marks = [.. m.Marks.Select(x => x.At == mark.At ? mark : x)] }, Selected, key: key is null ? null : $"{key} {mark.At}");

    /// <summary>Пометка ничего не меняет в ролике, поэтому разрешена и на запертой дорожке.</summary>
    private void NoteClip(Func<MontageClip, MontageClip> change, string? key = null)
    {
        var index = Selected;
        var id = _item;
        Edit(
            m => id is { } item ? m.Replace(m.Find(item)! with { Clip = change(m.Find(item)!.Clip!) }) : m.With(index, change(m.Clips[index])),
            index,
            key: key is null ? null : $"{key} {index} {id}");
    }

    private Montage Trim(Montage montage, int index, bool isStart, double seconds)
    {
        var clip = montage.Clips[index];
        var changed = WithEdge(clip, isStart, seconds);
        if (isStart && IsExtended && !IsRipple)
        {
            // Конец куска стоит на месте, перед ним появляется или исчезает пустота.
            var gap = clip.Gap + clip.Length - changed.Length;
            changed = changed with { Gap = gap > TimeSpan.Zero ? gap : TimeSpan.Zero };
        }

        return Settle(montage.With(index, changed), montage);
    }

    /// <summary>Двигает край куска другой дорожки. Дальше соседа и дальше конца файла он не пойдёт.</summary>
    /// <param name="by">На сколько секунд ролика.</param>
    private static Montage TrimItem(Montage montage, int id, bool isStart, double by)
    {
        var item = montage.Find(id)!;
        var items = montage.LayerOf(id)!.Items;
        var index = items.TakeWhile(i => i.Id != id).Count();
        var (at, end) = (item.At.TotalSeconds, item.End.TotalSeconds);
        if (isStart)
        {
            var from = index > 0 ? items[index - 1].End.TotalSeconds : 0;
            if (item.Clip is { } clip)
            {
                from = Math.Max(from, at - (clip.Start.TotalSeconds / clip.Speed));
            }

            var place = TimeSpan.FromSeconds(Math.Clamp(at + by, from, Math.Max(from, end - Shortest)));
            var moved = place - item.At;
            return montage.Replace(item.Clip is { } own
                ? item with { At = place, Clip = own with { Start = Later(own.Start + (moved * own.Speed), TimeSpan.Zero) } }
                : item with { At = place, TextLength = item.TextLength - moved });
        }

        var to = index + 1 < items.Count ? items[index + 1].At.TotalSeconds : double.MaxValue;
        var length = TimeSpan.FromSeconds(Math.Max(Shortest, Math.Min(end + by, Math.Min(to, 1e7)) - at));
        if (item.Clip is not { } source)
        {
            return montage.Replace(item with { TextLength = length });
        }

        var last = source.Start + (length * source.Speed);
        return montage.Replace(item with { Clip = source with { End = last > source.Source.Duration ? source.Source.Duration.Value : last } });

        static TimeSpan Later(TimeSpan a, TimeSpan b) => a > b ? a : b;
    }

    private void SetItemEdge(int id, bool isStart, double by)
    {
        if (TrimItem(_montage, id, isStart, by) is var changed && changed.Find(id) != _montage.Find(id))
        {
            EditItem(id, _ => changed, id, m => EdgeOf(m.Find(id)!, isStart));
        }
    }

    private void CutItem(LayerItem item)
    {
        var at = Player.Position - item.At.TotalSeconds;
        if (at < Shortest || item.Length.TotalSeconds - at < Shortest)
        {
            _app.Show(Strings.MontageCannotCut);
            return;
        }

        var time = TimeSpan.FromSeconds(at);
        var (row, id) = (_montage.LayerOf(item.Id)!.Id, _montage.NextId);
        var (left, right) = (item with { FadeOut = TimeSpan.Zero }, item with { Id = id, At = item.At + time, FadeIn = TimeSpan.Zero });
        (left, right) = item.Clip is { } clip
            ? (left with { Clip = clip with { End = clip.Start + (time * clip.Speed) } }, right with { Clip = clip with { Start = clip.Start + (time * clip.Speed), Note = "" } })
            : (left with { TextLength = time }, right with { TextLength = item.TextLength - time });
        EditItem(item.Id, m => m.Replace(left).With(row, right), id);
    }

    private static double EdgeOf(LayerItem item, bool isStart) => isStart ? item.At.TotalSeconds : Math.Max(0, item.End.TotalSeconds - 0.04);
}
