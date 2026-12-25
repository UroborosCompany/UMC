// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UMC.App.ViewModels;

/// <summary>Что именно двигается.</summary>
public enum MotionKind
{
    /// <summary>Сдвиг вбок.</summary>
    Across,

    /// <summary>Сдвиг вниз.</summary>
    Down,

    /// <summary>Размер.</summary>
    Size,

    /// <summary>Поворот.</summary>
    Rotate,

    /// <summary>Плотность.</summary>
    Density,
}

/// <summary>
/// Строка движения: ползунок, число и три кнопки – предыдущая точка, точка здесь и следующая.
/// Ползунок показывает значение в том месте ролика, где стоит указатель.
/// </summary>
/// <param name="changed">Вызывается, только когда двигает пользователь.</param>
public sealed partial class MotionRow(MotionKind kind, string label, double minimum, double maximum, double step, Func<double, string> format, Action<MotionRow, double> changed)
    : ObservableObject
{
    private double _value = Math.Clamp(0, minimum, maximum);

    public MotionKind Kind { get; } = kind;
    public string Label { get; } = label;
    public double Minimum { get; } = minimum;
    public double Maximum { get; } = maximum;
    public double Step { get; } = step;
    public string Text => format(_value);

    /// <summary>Пользователь двигает ползунок.</summary>
    public Action<MotionRow>? Toggle { get; set; }

    public Action<MotionRow>? GoPrevious { get; set; }
    public Action<MotionRow>? GoNext { get; set; }

    /// <summary>У этого движения есть точки: значение меняется по ходу куска.</summary>
    [ObservableProperty]
    public partial bool IsKeyed { get; set; }

    /// <summary>Прямо здесь стоит точка.</summary>
    [ObservableProperty]
    public partial bool IsAtKey { get; set; }

    [ObservableProperty]
    public partial bool HasPrevious { get; set; }
    [ObservableProperty]
    public partial bool HasNext { get; set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    public double Value
    {
        get => _value;
        set
        {
            var rounded = Round(value);
            if (rounded != _value)
            {
                Set(rounded);
                changed(this, rounded);
            }
        }
    }

    /// <summary>Показать значение, не считая это движением пользователя.</summary>
    public void Show(double value) => Set(Round(value));

    [RelayCommand]
    private void ToggleKey() => Toggle?.Invoke(this);

    [RelayCommand]
    private void Previous() => GoPrevious?.Invoke(this);

    [RelayCommand]
    private void Next() => GoNext?.Invoke(this);

    private double Round(double value) =>
        double.IsFinite(value) ? Math.Clamp(Math.Round(Math.Round(value / Step) * Step, 3), Minimum, Maximum) : _value;

    private void Set(double value)
    {
        _value = value;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Text));
    }
}
