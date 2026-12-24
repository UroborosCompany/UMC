// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UMC.App.ViewModels;

/// <summary>Один вариант в списке. Подпись может меняться на ходу, выбор при этом не сбивается.</summary>
public partial class Choice(object? value, string text) : ObservableObject
{
    public object? Value { get; } = value;

    [ObservableProperty]
    public partial string Text { get; set; } = text;

    /// <summary>Пояснение мелким шрифтом; видно только в диалогах.</summary>
    [ObservableProperty]
    public partial string? Note { get; set; }

    /// <summary>Отмечен точкой: там что-то изменено.</summary>
    [ObservableProperty]
    public partial bool IsMarked { get; set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;
}

/// <summary>Выбор одного варианта: выпадающий список, переключатель или вкладки.</summary>
public sealed partial class Picker : ObservableObject
{
    private readonly Action<object?>? _changed;
    private Choice _selected;

    /// <param name="changed">Вызывается, только когда выбирает пользователь.</param>
    public Picker(IEnumerable<Choice> choices, object? value, Action<object?>? changed = null)
    {
        Choices = [.. choices];
        _changed = changed;
        _selected = Find(value);
    }

    public ObservableCollection<Choice> Choices { get; }

    public Choice? Selected
    {
        get => _selected;
        set
        {
            // null приходит от списка, когда он перестраивается.
            if (value is not null && value != _selected)
            {
                _selected = value;
                OnPropertyChanged();
                _changed?.Invoke(value.Value);
            }
        }
    }

    public object? Value => _selected.Value;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    /// <summary>Показать значение, не считая это выбором пользователя.</summary>
    public void Show(object? value)
    {
        _selected = Find(value);
        OnPropertyChanged(nameof(Selected));
    }

    public Choice Find(object? value) => Choices.FirstOrDefault(c => Equals(c.Value, value)) ?? Choices[0];
}
