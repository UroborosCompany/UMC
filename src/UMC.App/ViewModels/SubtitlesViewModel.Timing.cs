// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Время всех строк, исправление ошибок, разделение и слияние файлов.</summary>
public sealed partial class SubtitlesViewModel
{
    private SubtitleRules Rules => new(
        TimeSpan.FromSeconds(_app.Settings.ShortestLineSeconds), _app.Settings.CharsPerSecond, _app.Settings.CharsPerLine);

    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Fix()
    {
        var content = _document.Content;
        var (rules, end) = (Rules, VideoEnd);
        var flaws = await Task.Run(() => content.FindFlaws(rules, end));
        if (flaws.Count == 0)
        {
            await TellAsync(Strings.FixNoneTitle, Strings.FixNone);
            return;
        }

        var body = new FixViewModel(flaws, content.Kind.HasAssTags);
        var dialog = new DialogViewModel(Strings.FixTitle) { Body = body, IsWide = true };
        if (!body.CanFix)
        {
            await _app.AskAsync(dialog.With("cancel", Strings.Close, isPrimary: true));
        }
        else if (await _app.AskAsync(dialog.With("cancel", Strings.Cancel).With("ok", Strings.FixRun, isPrimary: true, body.Check)) == "ok")
        {
            var chosen = body.Chosen;
            var (result, index) = content.Fix(chosen, rules, end, SelectedIndex);
            Edit(result, index);
            Say(Texts.Fill(Strings.FixDone, chosen.Count));
        }
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Shift()
    {
        var body = new ShiftViewModel();
        if (await AskAsync(Strings.SubShift, Strings.ShiftRun, body, body.Check) && body.By is { } by)
        {
            var content = _document.Content;
            var (from, count) = body.Scope.Value switch
            {
                ShiftViewModel.Lines.Following => (SelectedIndex, content.Lines.Count - SelectedIndex),
                ShiftViewModel.Lines.Selected => (SelectedIndex, 1),
                _ => (0, content.Lines.Count),
            };
            var atZero = content.Lines.Skip(from).Take(count).Count(l => l.Start + by < TimeSpan.Zero);
            var (result, index) = content.Shift(by, from, count).Sort(SelectedIndex);
            Edit(result, index);
            SeekToSelected();
            var seconds = by.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture);
            Say(atZero == 0 ? Texts.Fill(Strings.ShiftDone, seconds) : Texts.Fill(Strings.ShiftZero, seconds, atZero));
        }
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task ChangeRate()
    {
        var video = Player.Media?.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video)?.FrameRate;
        var body = new FrameRateViewModel(_document.Content.FrameRate, video);
        if (await AskAsync(Strings.SubRate, Strings.RateRun, body, body.Check, Strings.RateHint))
        {
            ShowScaled(_document.Content.ChangeFrameRate(body.FromRate, body.ToRate), body.FromRate / body.ToRate);
        }
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Stretch()
    {
        var content = _document.Content;
        if (content.Span() is null)
        {
            Say(Strings.StretchNone);
            return;
        }

        var body = new StretchViewModel(content, Player);
        if (await AskAsync(Strings.SubStretch, Strings.StretchRun, body, body.Check, Strings.StretchHint))
        {
            ShowScaled(content.Stretch(body.First.Value!.Value, body.Last.Value!.Value), body.Factor!.Value);
        }
    }

    /// <summary>Ставит время всех строк по точкам: строка встаёт туда, где её слышно.</summary>
    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Sync()
    {
        var content = _document.Content;
        var body = new SyncViewModel(content, Player, () => SelectedIndex, this);
        if (!await AskAsync(Strings.SubTwoPoints, Strings.SyncRun, body, body.Check, Strings.SyncHint, isWide: true) ||
            body.Chosen.Count == 0)
        {
            return;
        }

        Edit(content.Anchor(body.Chosen), SelectedIndex);
        SeekToSelected();
        Say(Texts.Fill(Strings.SyncDone, body.Chosen.Count));
    }

    /// <summary>Записывает две части рядом с открытым файлом. Сам файл остаётся как был.</summary>
    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task SplitFile()
    {
        var document = _document;
        var kind = document.Content.Kind;
        string[] names = [$"{document.Name} (1){kind.Extension}", $"{document.Name} (2){kind.Extension}"];

        // Внутри выбранной строки не режем: новая часть начнётся с неё.
        var place = IsInside(Current!, Player.Time) ? Current!.Start : Player.Time;
        var body = new SplitFileViewModel(document.Content, place, Player, names[0], names[1]);
        if (!await AskAsync(Strings.SubSplitFile, Strings.SplitRun, body, body.Check, Strings.SplitHint) || body.Parts is not var (first, second))
        {
            return;
        }

        if ((document.File is { } file ? Path.GetDirectoryName(file) : document.Folder) is not { } folder)
        {
            var picked = await _app.Storage!.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Strings.SplitRun });
            if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } chosen)
            {
                return;
            }

            folder = chosen;
        }

        var existing = names.Where(n => File.Exists(Path.Combine(folder, n))).ToList();
        if (existing.Count > 0 &&
            !await ConfirmAsync(Strings.ReplaceTitle, Texts.Fill(Strings.ReplaceText, string.Join(", ", existing)), Strings.ExistsReplace))
        {
            return;
        }

        if (await WriteAsync(first, Path.Combine(folder, names[0])) is not null && await WriteAsync(second, Path.Combine(folder, names[1])) is not null)
        {
            Say(Texts.Fill(Strings.SplitDone, Path.Combine(folder, names[0]), names[1]));
        }
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task JoinFile()
    {
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.SubJoinFile.TrimEnd('…'),
            FileTypeFilter = FileTypes(),
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path || await _loader.ReadFileAsync(path, null) is not { Content: var added })
        {
            return;
        }

        var name = Path.GetFileName(path);
        if (added.Lines.Count == 0)
        {
            Say(Texts.Fill(Strings.JoinEmpty, name));
            return;
        }

        // Если второй файл и так продолжает первый, прибавлять ничего не нужно.
        var last = _document.Content.Lines.Max(l => l.End);
        var body = new JoinFileViewModel(added.Lines.Min(l => l.Start) >= last ? TimeSpan.Zero : last, Player);
        if (await AskAsync(Strings.SubJoinFile, Strings.JoinRun, body, body.Check, Texts.Fill(Strings.JoinHint, added.Lines.Count, name), isWide: true) &&
            body.Place.Value is { } place)
        {
            var count = _document.Content.Lines.Count;
            Edit(_document.Content.Append(added, place), count);
            SeekToSelected();
            Say(Texts.Fill(Strings.JoinDone, Rows.Count - count));
        }
    }

    private void ShowScaled(SubtitleContent content, double factor)
    {
        Edit(content);
        SeekToSelected();
        Say(Texts.Fill(Strings.TimeScaled, FrameRateViewModel.Factor(factor)));
    }

    /// <returns>true, если пользователь согласился.</returns>
    private async Task<bool> AskAsync(string title, string run, object body, Func<string?> check, string? hint = null, bool isWide = false) =>
        await _app.AskAsync(new DialogViewModel(title.TrimEnd('…')) { Message = hint, Body = body, IsWide = isWide }
            .With("cancel", Strings.Cancel).With("ok", run, isPrimary: true, check)) == "ok";
}
