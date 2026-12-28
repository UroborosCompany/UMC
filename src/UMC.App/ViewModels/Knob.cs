// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;

namespace UMC.App.ViewModels;

/// <summary>Ползунок с подписью и значением.</summary>
/// <param name="changed">Вызывается, только когда двигает пользователь.</param>
public sealed partial class Knob(string label, double minimum, double maximum, double step, Func<double, string> format, Action<double> changed)
    : ObservableObject
{
    private double _value = Math.Clamp(0, minimum, maximum);

    public string Label { get; } = label;
    public double Minimum { get; } = minimum;
    public double Maximum { get; } = maximum;
    public double Step { get; } = step;
    public string Text => format(_value);

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    /// <summary>Что делает ползунок; null — подсказки нет.</summary>
    public string? Hint { get; init; }

    public double Value
    {
        get => _value;
        set
        {
            var rounded = Round(value);
            if (rounded != _value)
            {
                Set(rounded);
                changed(rounded);
            }
        }
    }

    /// <summary>Показать значение, не считая это движением пользователя.</summary>
    public void Show(double value) => Set(Round(value));

    private double Round(double value) =>
        double.IsFinite(value) ? Math.Clamp(Math.Round(Math.Round(value / Step) * Step, 3), Minimum, Maximum) : _value;

    private void Set(double value)
    {
        _value = value;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Text));
    }
}
