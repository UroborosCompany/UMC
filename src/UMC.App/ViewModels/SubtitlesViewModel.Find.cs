// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Поиск и замена над таблицей.</summary>
public sealed partial class SubtitlesViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Query))]
    public partial bool IsFindOpen { get; private set; }

    [ObservableProperty]
    public partial bool HasReplace { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Query), nameof(FoundText))]
    public partial string FindText { get; set; } = "";

    [ObservableProperty]
    public partial string ReplaceText { get; set; } = "";

    /// <summary>Что подсветить в таблице.</summary>
    public string Query => IsFindOpen ? FindText : "";

    public string FoundText => FindText.Length == 0 ? "" : Texts.Fill(Strings.FindCount, _document.Content.Lines.Count(IsFound));

    /// <summary>Нужно поставить курсор в поле «Найти».</summary>
    public event Action? FindWanted;

    [RelayCommand]
    private void Find() => OpenFind(hasReplace: false);

    [RelayCommand]
    private void Replace() => OpenFind(hasReplace: true);

    [RelayCommand]
    private void CloseFind() => IsFindOpen = false;

    [RelayCommand]
    private void FindNext()
    {
        if (FindText.Length == 0)
        {
            return;
        }

        // Последней проверяем саму выбранную строку.
        var first = HasLine ? SelectedIndex + 1 : 0;
        var next = Enumerable.Range(first, Rows.Count).Select(i => i % Rows.Count).FirstOrDefault(i => IsFound(Rows[i].Line), -1);
        if (next < 0)
        {
            Say(Strings.FindNone);
        }
        else
        {
            Select(next);
        }
    }

    [RelayCommand]
    private void ReplaceOne()
    {
        if (FindText.Length > 0 && Current is { } line && IsFound(line))
        {
            Edit(_document.Content.WithText(SelectedIndex, SubtitleEditing.Replace(line.Text, FindText, ReplaceText)));
        }

        FindNext();
    }

    [RelayCommand]
    private void ReplaceAll()
    {
        if (FindText.Length == 0)
        {
            return;
        }

        var lines = _document.Content.Lines;
        var count = lines.Count(IsFound);
        if (count > 0)
        {
            Edit(_document.Content with
            {
                Lines = [.. lines.Select(l => IsFound(l) ? l with { Text = SubtitleEditing.Replace(l.Text, FindText, ReplaceText) } : l)],
            });
        }

        Say(count == 0 ? Strings.FindNone : Texts.Fill(Strings.FindReplaced, count));
    }

    private void OpenFind(bool hasReplace)
    {
        if (ShowsText)
        {
            ToggleText();
        }

        HasReplace = hasReplace;
        IsFindOpen = true;
        FindWanted?.Invoke();
    }

    private bool IsFound(SubtitleLine line) => SubtitleEditing.Find(line.Text, FindText).Count > 0;
}
