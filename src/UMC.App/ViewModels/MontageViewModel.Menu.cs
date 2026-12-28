// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.App.Controls;
using UMC.Core.Montages;
using System.Windows.Input;

namespace UMC.App.ViewModels;

/// <summary>Какой строке меню что рисовать: команда, галочка, черта или подменю.</summary>
public enum MenuRowKind
{
    Command,
    Toggle,
    Separator,
    Submenu,
}

/// <summary>Строка меню по правой кнопке.</summary>
/// <param name="Header">Название; null у черты.</param>
/// <param name="Hint">Пояснение под названием, как в макете.</param>
/// <param name="Keys">Клавиши справа.</param>
/// <param name="Items">Подпункты.</param>
public sealed record MenuRow(
    string Header,
    MenuRowKind Kind,
    ICommand? Command = null,
    object? Parameter = null,
    IconKind? Icon = null,
    string? Keys = null,
    bool IsOn = true,
    bool IsChecked = false,
    string? Hint = null,
    IReadOnlyList<MenuRow>? Items = null)
{
    public static MenuRow Line { get; } = new("", MenuRowKind.Separator);
}

/// <summary>
/// Меню по правой кнопке на куске — как в Kdenlive: маркеры, участок, «Отделить звук»,
/// стоп-кадр, скорость, эффекты и убрать. Здесь собирается список строк, а рисует его
/// <c>TracksView</c>; по этому же списку проверяются пункты в тестах.
/// </summary>
public sealed partial class MontageViewModel
{
    /// <summary>Кадр держится столько секунд.</summary>
    private const double FreezeLength = 2;

    /// <summary>Метки заперты: их нельзя ни убрать, ни переименовать.</summary>
    [ObservableProperty]
    public partial bool IsMarksLocked { get; private set; }

    /// <summary>У выбранного куска есть звук, и он ещё не отделён.</summary>
    public bool IsSplitSoundSeen => Item is null && Clip is { IsSoundDetached: false } clip && HasSound(clip);

    /// <summary>У выбранного куска есть что копировать: стопка эффектов.</summary>
    public bool IsCopyEffectsSeen => Clip is { } clip && clip.EffectStack.Items.Count > 0;

    /// <summary>Есть ли куда встать маркеру.</summary>
    public bool IsMarkHere => Clip is not null && !IsMarksLocked;

    private void CreateMenu() => IsMarksLocked = _app.Settings.MontageMarksLocked;

    /// <summary>Подменю «Добавить эффект»: все виды, уже стоящие на куске отмечены галочкой.</summary>
    private IReadOnlyList<MenuRow> EffectMenu() =>
    [
        .. ShelfKinds.Select(choice => new MenuRow(
            choice.Text,
            MenuRowKind.Command,
            AddEffectCommand,
            choice,
            IsOn: !HasEffectOnClip((EffectKind)choice.Value!))),
    ];

    /// <summary>
    /// Пункты меню для куска под правой кнопкой. <paramref name="isClip"/> — нажали на кусок,
    /// <paramref name="isMark"/> — на метку.
    /// </summary>
    public IReadOnlyList<MenuRow> ClipMenu(bool isClip, bool isMark)
    {
        var rows = new List<MenuRow>
        {
            new(Strings.MontageMarkToggle, MenuRowKind.Command, ToggleMarkCommand, Icon: IconKind.Flag, Keys: "M",
                IsOn: HasClips && !IsMarksLocked),
            new(Strings.MontageMarkEdit, MenuRowKind.Command, EditMarkNoteCommand, Icon: IconKind.Pen,
                IsOn: MarkHere() is not null && !IsMarksLocked),
            new(Strings.MontageMarkLock, MenuRowKind.Toggle, ToggleMarksLockCommand, Icon: IconKind.Lock, IsChecked: IsMarksLocked),
            new(Strings.MontageMarkExport, MenuRowKind.Command, ExportMarksCommand, Icon: IconKind.Disk, IsOn: Marks.Count > 0),
            new(Strings.MontageMarkGo, MenuRowKind.Submenu, Icon: IconKind.Flag, IsOn: Marks.Count > 0,
                Items: Marks.Count > 0
                    ? [.. Marks.Select(m => new MenuRow(
                        m.Note is { Length: > 0 } note ? $"{Texts.Position(m.At)}  {note}" : Texts.Position(m.At),
                        MenuRowKind.Command, GoToMarkCommand, m))]
                    : [new MenuRow(Strings.MontageMarkNone, MenuRowKind.Command, IsOn: false)]),
            MenuRow.Line,
        };

        if (isClip)
        {
            rows.AddRange(
            [
                new(Strings.MontageSetIn, MenuRowKind.Command, StartHereCommand, Icon: IconKind.SetStart, Keys: "I"),
                new(Strings.MontageSetOut, MenuRowKind.Command, EndHereCommand, Icon: IconKind.SetEnd, Keys: "O"),
                MenuRow.Line,
            ]);

            if (IsSplitSoundSeen)
            {
                // «Отделить звук» — только у куска, у которого есть что отделять.
                rows.Add(new(Strings.MontageSplitSound, MenuRowKind.Command, SplitSoundCommand, Icon: IconKind.Audio,
                    Hint: Strings.MontageSplitSoundHint));
                rows.Add(MenuRow.Line);
            }

            rows.AddRange(
            [
                new(Strings.MontageFreeze, MenuRowKind.Command, FreezeCommand, Icon: IconKind.Stop, Hint: Strings.MontageFreezeHint),
                new(Strings.MontageSpeedMenu, MenuRowKind.Command, ShowSpeedCommand, Icon: IconKind.Bolt),
                MenuRow.Line,
                new(Strings.MontageAddEffect, MenuRowKind.Submenu, Icon: IconKind.Chip, Items: EffectMenu()),
                new(Strings.MontageCopyEffects, MenuRowKind.Command, CopyEffectsCommand, Icon: IconKind.Copy, Keys: "Ctrl+Alt+C",
                    IsOn: IsCopyEffectsSeen),
                new(Strings.MontageDelete, MenuRowKind.Command, DeleteCommand, Icon: IconKind.Trash, Keys: "Delete"),
            ]);
        }
        else if (isMark)
        {
            rows.Add(new(Strings.MontageMarkRemove, MenuRowKind.Command, RemoveMarkCommand, Icon: IconKind.Trash, Keys: "Delete",
                IsOn: !IsMarksLocked));
        }

        return rows;
    }

    /// <summary>Отметки, к которым можно перейти, — по порядку.</summary>
    public IReadOnlyList<MontageMark> Marks => _montage.Marks;

    [RelayCommand]
    private void ToggleMarksLock()
    {
        IsMarksLocked = !IsMarksLocked;
        _app.Settings.MontageMarksLocked = IsMarksLocked;
        _app.SaveSettings();
        if (IsMarksLocked)
        {
            _app.Show(Strings.MontageMarkLocked);
        }
    }

    /// <summary>Маркер под указателем, а если его нет — под указателем плеера.</summary>
    public MontageMark? MarkHere()
    {
        var at = TimeSpan.FromSeconds(Math.Round(Player.Position, 3));
        return _montage.Marks
            .Where(m => Math.Abs((m.At - at).TotalSeconds) < MarkReach)
            .MinBy(m => Math.Abs((m.At - at).TotalSeconds));
    }

    /// <summary>Переименовать маркер: заметка и есть его название.</summary>
    [RelayCommand]
    private async Task EditMarkNote()
    {
        if (MarkHere() is not { } mark || IsMarksLocked)
        {
            return;
        }

        var dialog = new DialogViewModel(Strings.MontageMenuMarkTitle) { InputLabel = Strings.MontageNote, Input = mark.Note };
        dialog.With("cancel", Strings.Cancel).With("ok", Strings.Save, isPrimary: true);
        if (await _app.AskAsync(dialog) == "ok")
        {
            EditMark(mark with { Note = dialog.Input.Trim() }, $"note {mark.At}");
        }
    }

    [RelayCommand]
    private void GoToMark(MontageMark? mark)
    {
        if (mark is not null)
        {
            Seek(mark.At.TotalSeconds);
        }
    }

    /// <summary>Маркеры в текстовый файл: время и заметка — список глав для любого плеера.</summary>
    [RelayCommand]
    private async Task ExportMarks()
    {
        if (_montage.Marks.Count == 0 || _app.Storage is not { } storage)
        {
            _app.Show(Strings.MontageMarkNone);
            return;
        }

        var near = Path.GetDirectoryName(_montage.Clips[0].Source.Path)!;
        var picked = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.MontageMarkExport.TrimEnd('…'),
            SuggestedFileName = Path.GetFileNameWithoutExtension(_montage.Clips[0].Source.Path) + " — главы",
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(near),
            DefaultExtension = ".txt",
            FileTypeChoices = [new FilePickerFileType(Strings.MontageMarkSaveKind) { Patterns = ["*.txt"] }],
        });
        if (picked?.TryGetLocalPath() is { } path)
        {
            await ExportMarksToAsync(path);
        }
    }

    /// <summary>Пишет маркеры в файл.</summary>
    public async Task ExportMarksToAsync(string path)
    {
        var lines = _montage.Marks.Select(m => Clock(m.At) + (m.Note.Length > 0 ? "\t" + m.Note : ""));
        await File.WriteAllLinesAsync(path, lines);
        _app.Show(Texts.Fill(Strings.MontageMarkSaved, Texts.Files(_montage.Marks.Count)));
    }

    /// <summary>Звук куска уходит на свою дорожку, видео остаётся как было.</summary>
    [RelayCommand(CanExecute = nameof(IsSplitSoundSeen))]
    private void SplitSound()
    {
        var (index, _) = At(Player.Position);
        if (_montage.SplitSound(index) is not { } split)
        {
            return;
        }

        Apply(_ => split.Montage, split.Item is 0 ? Math.Min(index, split.Montage.Clips.Count - 1) : index, split.Item, null, "split");
        _app.Show(Strings.MontageSplitSoundHint);
    }

    /// <summary>Открывает раздел «Скорость» для выбранного куска.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private void ShowSpeed() => Part.Show(EffectsPart.Speed);

    /// <summary>Стоп-кадр: кадр из-под указателя встаёт отдельным куском на две секунды.</summary>
    [RelayCommand(CanExecute = nameof(HasClips))]
    private async Task Freeze()
    {
        if (Clip is not { } clip || _app.Tools is not { } tools)
        {
            return;
        }

        var (index, time) = At(Player.Position);
        var track = clip.Source.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Video or TrackKind.Cover);
        if (track is null)
        {
            return;
        }

        _app.Show(Strings.MontageFreezeGoing);
        var frame = await new FrameGrabber(tools).GrabAsync(clip.Source, time, track.Width ?? 1280);
        if (frame is null)
        {
            return;
        }

        var (folder, name) = (Path.GetDirectoryName(clip.Source.Path)!, $"стоп-кадр {DateTime.Now:HH-mm-ss}");
        var picture = Path.Combine(folder, name + ".jpg");
        var still = Path.Combine(folder, name + ".mp4");
        try
        {
            await File.WriteAllBytesAsync(picture, frame);
            // Картинка превращается в обычный ролик: дальше монтаж о ней ничего не знает.
            if (!await new StillMaker(tools).MakeAsync(picture, still, FreezeLength, track.FrameRate, _closing.Token))
            {
                return;
            }

            var media = await new MediaReader(tools).ReadAsync(still, _closing.Token);
            EditMain(
                m => m with
                {
                    Clips =
                    [
                        .. m.Clips.Take(index + 1),
                        new MontageClip(media, TimeSpan.Zero, TimeSpan.FromSeconds(FreezeLength)),
                        .. m.Clips.Skip(index + 1),
                    ],
                },
                index + 1,
                m => m.StartOf(index + 1).TotalSeconds);
        }
        finally
        {
            File.Delete(picture);
        }
    }

    /// <summary>00:01:02,500 — так время понимают и плееры, и люди.</summary>
    private static string Clock(TimeSpan time) =>
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{time.Milliseconds:000}";

    private static bool HasSound(MontageClip clip) =>
        clip.Source.Tracks.Any(t => t.Kind == TrackKind.Audio && !t.IsForeign);
}
