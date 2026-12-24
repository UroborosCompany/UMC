// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;

namespace UMC.App.ViewModels;

/// <summary>Масштаб и прокрутка дорожки монтажа. Время в секундах от начала ролика.</summary>
public sealed partial class TimelineViewModel(PlayerViewModel player) : ObservableObject
{
    /// <summary>Поле слева и справа, чтобы края ролика было удобно взять мышью.</summary>
    public const double Side = 12;

    private double _start;
    private double? _held;
    private double _length;
    private double _zoom;

    /// <summary>Ширина дорожки на экране.</summary>
    public double Width { get; set { field = value; Refresh(); } }

    /// <summary>Длина ролика.</summary>
    public double Length
    {
        get => _length;
        set
        {
            _length = value;
            Refresh();
        }
    }

    /// <summary>0 – виден весь ролик, 100 – самое сильное увеличение.</summary>
    public double Zoom
    {
        get => _zoom;
        set
        {
            // Указатель, если он виден, остаётся на своём месте экрана.
            var here = player.Position >= Start && player.Position <= Start + Seen ? player.Position : Start + (Seen / 2);
            ZoomAt(here, value);
        }
    }

    /// <summary>Секунда у левого края.</summary>
    public double Start
    {
        get => _start;
        set
        {
            _start = value;
            Refresh();
        }
    }

    public double PixelsPerSecond => _held ?? Whole * Math.Pow(Most, Zoom / 100);

    /// <summary>Сколько секунд помещается по ширине.</summary>
    public double Seen => Math.Max(1, Width - (2 * Side)) / PixelsPerSecond;

    public double Hidden => Math.Max(0, Length - Seen);
    public bool IsScrolled => Hidden > 0.001;

    /// <summary>Высота всех дорожек вместе.</summary>
    public double Rows { get; set { field = value; RefreshRows(); } }

    /// <summary>Высота полосы с метками; ноль, если их нет.</summary>
    public double MarkLane { get; set { field = value; OnPropertyChanged(); RefreshRows(); } }

    /// <summary>Высота места для них.</summary>
    public double Height { get; set { field = value; RefreshRows(); } }

    public double HiddenRows => Math.Max(0, Rows - Height);
    public bool IsCut => HiddenRows > 0.5;

    /// <summary>На сколько точек дорожки прокручены вверх.</summary>
    public double Top
    {
        get;
        set
        {
            var top = Math.Clamp(value, 0, HiddenRows);
            if (top != field)
            {
                field = top;
                OnPropertyChanged();
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Рисунок нужно обновить.</summary>
    public event Action? Changed;

    private double Whole => Math.Max(1, Width - (2 * Side)) / Math.Max(0.1, Length);

    // У длинного ролика двенадцатикратного увеличения мало: место разреза было бы не разглядеть.
    private double Most => Math.Max(12, Length / 10);

    public double X(double seconds) => Side + ((seconds - _start) * PixelsPerSecond);

    public double At(double x) => _start + ((x - Side) / PixelsPerSecond);

    /// <summary>Меняет масштаб, это место ролика остаётся под мышью.</summary>
    public void ZoomAt(double seconds, double zoom)
    {
        var share = (seconds - _start) * PixelsPerSecond;
        _zoom = Math.Clamp(zoom, 0, 100);
        OnPropertyChanged(nameof(Zoom));
        Start = seconds - (share / PixelsPerSecond);
    }

    /// <summary>Пока тянут край куска, масштаб не меняется, а прокрутка следует за мышью.</summary>
    public void Hold() => _held = PixelsPerSecond;

    public void Drop()
    {
        _held = null;
        Refresh();
    }

    /// <summary>Прокручивает так, чтобы место было видно.</summary>
    public void Show(double seconds)
    {
        if (seconds < _start || seconds > _start + Seen)
        {
            Start = seconds - (Seen / 2);
        }
    }

    /// <summary>Во время воспроизведения дорожка перелистывается, когда указатель доходит до края.</summary>
    public void Follow()
    {
        if (player.IsPlaying && (player.Position > _start + (Seen * 0.97) || player.Position < _start))
        {
            _start = player.Position - (Seen * 0.05);
        }

        Refresh();
    }

    private void RefreshRows()
    {
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(HiddenRows));
        OnPropertyChanged(nameof(IsCut));
        Top = Math.Min(Top, HiddenRows);
        Changed?.Invoke();
    }

    public void Refresh()
    {
        if (_held is null)
        {
            _start = Math.Clamp(_start, 0, Hidden);
        }

        OnPropertyChanged(nameof(Start));
        OnPropertyChanged(nameof(Seen));
        OnPropertyChanged(nameof(Hidden));
        OnPropertyChanged(nameof(IsScrolled));
        Changed?.Invoke();
    }
}
