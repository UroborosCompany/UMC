// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Text;

namespace UMC.App.ViewModels;

/// <summary>Проверка орфографии в редакторе субтитров.</summary>
public sealed partial class SubtitlesViewModel
{
    /// <summary>Ищет ошибки во всех строках, правит их и складывает свои слова в настройки.</summary>
    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Spell()
    {
        var checker = _app.Spelling;
        if (checker.IsEmpty)
        {
            await _app.AskAsync(new DialogViewModel(Strings.SpellNoDictTitle)
            {
                Message = Texts.Fill(Strings.SpellNoDict, Path.Combine(AppContext.BaseDirectory, "dict")),
            }.With("ok", Strings.Close, isPrimary: true));
            return;
        }

        var content = _document.Content;
        var body = await Task.Run(() => new SpellViewModel(content, checker));
        if (!body.HasRows)
        {
            Say(Strings.SpellNone);
            return;
        }

        var dialog = new DialogViewModel(Strings.SpellTitle) { Body = body, IsWide = true };
        if (await _app.AskAsync(dialog.With("cancel", Strings.Cancel).With("ok", Strings.SpellRun, isPrimary: true, body.Check)) != "ok")
        {
            return;
        }

        foreach (var word in body.OwnAdded)
        {
            _app.AddOwnWord(word);
        }

        if (body.IsChanged)
        {
            Edit(body.Content, SelectedIndex);
            Say(Texts.Fill(Strings.SpellDone, body.Fixed));
        }
        else if (body.OwnAdded.Count > 0)
        {
            Say(Texts.Fill(Strings.SpellOwned, body.OwnAdded.Count));
        }
        else
        {
            Say(Strings.SpellNone);
        }
    }

    /// <summary>Список своих слов: имена, названия, термины — их проверка пропускает.</summary>
    [RelayCommand]
    private async Task OwnWords()
    {
        var body = new OwnWordsViewModel(_app.Settings.OwnWords);
        var dialog = new DialogViewModel(Strings.SpellOwnTitle) { Body = body, Message = Strings.SpellOwnHint, IsWide = true };
        if (await _app.AskAsync(dialog.With("cancel", Strings.Cancel).With("ok", Strings.Save, isPrimary: true, body.Check)) == "ok")
        {
            _app.SetOwnWords(body.Words);
            Say(Texts.Fill(Strings.SpellOwnSaved, body.Words.Count));
        }
    }
}
