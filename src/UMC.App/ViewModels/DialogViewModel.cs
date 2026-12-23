// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UMC.App.ViewModels;

public sealed record DialogButton(string Key, string Text, bool IsPrimary, IRelayCommand Press);

/// <summary>Диалог внутри окна. Показываются только заполненные части.</summary>
public sealed partial class DialogViewModel(string title) : ObservableObject
{
    private readonly TaskCompletionSource<string?> _answer = new();

    public string Title { get; } = title;

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>Подпись поля ввода; null — поля нет.</summary>
    public string? InputLabel { get; init; }

    [ObservableProperty]
    public partial string Input { get; set; } = "";

    public string? Hint { get; init; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Варианты для выбора; null — их нет.</summary>
    public Picker? Options { get; init; }

    /// <summary>Длинный текст с прокруткой, например лицензия.</summary>
    public string? Document { get; init; }

    /// <summary>Своё содержимое: список форматов, пакетная конвертация.</summary>
    public object? Body { get; init; }

    public bool IsWide { get => field || Document is not null; init; }

    public List<DialogButton> Buttons { get; } = [];

    /// <summary>Ключ нажатой кнопки; null, если диалог закрыли.</summary>
    public Task<string?> Answer => _answer.Task;

    /// <param name="check">Что не так с введённым; null, если всё хорошо.</param>
    public DialogViewModel With(string key, string text, bool isPrimary = false, Func<string?>? check = null)
    {
        Buttons.Add(new DialogButton(key, text, isPrimary, new RelayCommand(() =>
        {
            Error = check?.Invoke();
            if (Error is null)
            {
                Finish(key);
            }
        })));
        return this;
    }

    /// <summary>Enter нажимает главную кнопку.</summary>
    [RelayCommand]
    private void Confirm() => Buttons.Find(b => b.IsPrimary)?.Press.Execute(null);

    [RelayCommand]
    private void Close() => Finish(null);

    public void Finish(string? key) => _answer.TrySetResult(key);
}
