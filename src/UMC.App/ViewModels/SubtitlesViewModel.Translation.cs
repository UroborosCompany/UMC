// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;
using UMC.Core.Translation;

namespace UMC.App.ViewModels;

/// <summary>Перевод субтитров моделью на компьютере: без интернета, с выбором языка.</summary>
public sealed partial class SubtitlesViewModel
{
    /// <summary>Переводит строки и кладёт перевод в редактор правкой документа.</summary>
    /// <remarks>
    /// Перевод не сохраняется сам: модель путает имена и шутит мимо, поэтому результат — черновик
    /// рядом с исходником, а не замена файла.
    /// </remarks>
    [RelayCommand(CanExecute = nameof(HasLine))]
    private async Task Translate()
    {
        if (await ChooseTranslatorAsync() is not { } translator)
        {
            return;
        }

        var name = _document.FileName;
        var outcome = await _loader.TranslateAsync(_document.Content, translator, name);
        if (outcome is null)
        {
            Say(Strings.TrStopped);
            return;
        }

        // Перевод — правка, а не новый файл: его видно в списке отмены, и без сохранения он не теряется молча.
        Edit(new Document(outcome.Content, outcome.Content, DraftName(translator), null, null, null)
        {
            Folder = _document.Folder,
        });
        Say(outcome.Doubtful > 0
            ? Texts.Fill(Strings.TrDoubt, outcome.Lines, outcome.Doubtful)
            : Texts.Fill(Strings.TrDone, outcome.Lines));
    }

    /// <summary>Выбирает модель перевода. Одна модель в поставке — вопросов не задаём.</summary>
    /// <returns>null, если моделей нет или пользователь передумал.</returns>
    private async Task<ITranslator?> ChooseTranslatorAsync()
    {
        var models = _app.Translations;
        if (models.Count > 1)
        {
            var picker = new Picker(models.Select(m => new Choice(m, m.Name) { Note = m.Folder }), models[0]);
            var dialog = new DialogViewModel(Strings.TrChooseTitle) { Message = Strings.TrChoose, Options = picker };
            if (await _app.AskAsync(dialog.With("cancel", Strings.Cancel).With("ok", Strings.TrGo, isPrimary: true)) != "ok")
            {
                return null;
            }

            _app.ChooseTranslation((TranslationModel)picker.Value!);
        }

        // Модель одна и она ещё не открывалась — берём её.
        if (_app.Translator is null && models.Count > 0)
        {
            _app.ChooseTranslation(models[0]);
        }

        if (_app.Translator is { } translator)
        {
            return translator;
        }

        // Модели нет вовсе: честно говорим, что положить и куда.
        await _app.AskAsync(new DialogViewModel(Strings.TrMissingTitle)
        {
            Message = Texts.Fill(Strings.TrMissing, Path.Combine(AppContext.BaseDirectory, "translate")),
        }.With("ok", Strings.Close, isPrimary: true));
        return null;
    }

    /// <summary>Имя черновика: «Фильм.en» — по языку, на который переводили.</summary>
    private string DraftName(ITranslator translator)
    {
        var match = LanguageCode().Match(translator.Name);
        return _document.Name + "." + (match.Success ? match.Value.ToLowerInvariant() : translator.Name);
    }

    /// <summary>Код языка в конце имени модели: opus-mt-ru-en → en.</summary>
    [GeneratedRegex(@"[a-z]{2,3}$")]
    private static partial Regex LanguageCode();
}
