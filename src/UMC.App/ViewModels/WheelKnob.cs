// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UMC.App.ViewModels;

/// <summary>Кружок цвета: влево-вправо синее и красное, вверх-вниз пурпурное и зелёное.</summary>
/// <param name="changed">Вызывается, только когда двигает пользователь.</param>
public sealed partial class WheelKnob(string label, Action<int, int> changed) : ObservableObject
{
    private int _x;
    private int _y;

    public string Label { get; } = label;

    public int X
    {
        get => _x;
        set => Set(value, _y, isByUser: true);
    }

    public int Y
    {
        get => _y;
        set => Set(_x, value, isByUser: true);
    }

    /// <summary>Насколько кружок сдвинут по обеим осям.</summary>
    public string Text => _x == 0 && _y == 0 ? "—" : $"{Signed(_x)}, {Signed(_y)}";

    public bool IsMoved => _x != 0 || _y != 0;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    /// <summary>Показать положение, не считая это движением пользователя.</summary>
    public void Show(int x, int y) => Set(x, y, isByUser: false);

    public void Show(Core.Montages.ColorWheel wheel) => Show(wheel.X, wheel.Y);

    /// <summary>Вернуть кружок на место; это правка, которую можно отменить.</summary>
    public void Reset() => Set(0, 0, isByUser: true);

    private static string Signed(int value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture);

    private void Set(int x, int y, bool isByUser)
    {
        x = Math.Clamp(x, -100, 100);
        y = Math.Clamp(y, -100, 100);
        if (x == _x && y == _y)
        {
            return;
        }

        _x = x;
        _y = y;
        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsMoved));
        if (isByUser)
        {
            changed(x, y);
        }
    }
}

/// <summary>Кривая яркости: две точки, тёмные и светлые места кадра.</summary>
/// <param name="changed">Вызывается, только когда двигает пользователь.</param>
public sealed partial class ToneCurve(string label, Action<int, int> changed) : ObservableObject
{
    private int _shadows;
    private int _lights;

    public string Label { get; } = label;

    public int Shadows
    {
        get => _shadows;
        set => Set(value, _lights, isByUser: true);
    }

    public int Lights
    {
        get => _lights;
        set => Set(_shadows, value, isByUser: true);
    }

    public string Text => _shadows == 0 && _lights == 0
        ? "—"
        : $"{Signed(_shadows)} / {Signed(_lights)}";

    public bool IsMoved => _shadows != 0 || _lights != 0;

    /// <summary>Показать кривую, не считая это движением пользователя.</summary>
    public void Show(int shadows, int lights) => Set(shadows, lights, isByUser: false);

    public void Reset() => Set(0, 0, isByUser: true);

    /// <summary>Где проходит кривая: 0 – чёрное, 1 – белое. Те же точки, что и у фильтра curves.</summary>
    public static double At(double x, int shadows, int lights) => x switch
    {
        <= 0 => 0,
        >= 1 => 1,
        <= 0.25 => x * 4 * Dark(shadows),
        <= 0.5 => Dark(shadows) + ((x - 0.25) * 4 * (0.5 - Dark(shadows))),
        <= 0.75 => 0.5 + ((x - 0.5) * 4 * (Light(lights) - 0.5)),
        _ => Light(lights) + ((x - 0.75) * 4 * (1 - Light(lights))),
    };

    private static double Dark(int shadows) => Math.Clamp(0.25 + (shadows * 0.002), 0.05, 0.45);

    private static double Light(int lights) => Math.Clamp(0.75 + (lights * 0.002), 0.55, 0.95);

    private static string Signed(int value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture);

    private void Set(int shadows, int lights, bool isByUser)
    {
        shadows = Math.Clamp(shadows, -100, 100);
        lights = Math.Clamp(lights, -100, 100);
        if (shadows == _shadows && lights == _lights)
        {
            return;
        }

        _shadows = shadows;
        _lights = lights;
        OnPropertyChanged(nameof(Shadows));
        OnPropertyChanged(nameof(Lights));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsMoved));
        if (isByUser)
        {
            changed(shadows, lights);
        }
    }
}
