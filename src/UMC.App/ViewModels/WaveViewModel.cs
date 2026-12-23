// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Звуковая волна: какой её кусок виден и в каком масштабе.</summary>
public sealed partial class WaveViewModel : ObservableObject, IDisposable
{
    /// <summary>Положение ползунков, при котором масштаб 100 %.</summary>
    private const double NormalZoom = 33;

    private const double NormalPixels = 142;

    private readonly WaveformReader _reader;
    private readonly PlayerViewModel _player;
    private readonly DispatcherTimer _progress;
    private CancellationTokenSource _reading = new();
    private double _start;
    private bool _isZooming;

    public WaveViewModel(AppServices app, PlayerViewModel player)
    {
        _reader = new WaveformReader(app.Tools);
        _player = player;
        _progress = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Refresh());
        _progress.Stop();
        player.Moved += Follow;
    }

    /// <summary>null, если видео не открыто или в нём нет звука.</summary>
    public Waveform? Sound { get; private set; }

    /// <summary>Что написать поверх волны; null, если всё готово.</summary>
    public string? Note => !_player.HasMedia ? Strings.WaveNoVideo
        : Sound is null ? Strings.WaveSilent
        : _progress.IsEnabled ? Texts.Fill(Strings.WaveReading, Texts.Percent(Math.Min(1, Sound.Count / (_player.Length * Waveform.PeaksPerSecond))))
        : null;

    /// <summary>Ширина рисунка на экране.</summary>
    public double Width { get; set { field = value; Refresh(); } }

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomXText))]
    public partial double ZoomX { get; set; } = NormalZoom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomYText))]
    public partial double ZoomY { get; set; } = NormalZoom;

    public string ZoomXText => ZoomX == 0 ? Strings.WaveWhole : Percent(ScaleX(ZoomX));
    public string ZoomYText => Percent(ScaleY);
    public double ScaleY => Scale(ZoomY, 0.25);
    public double PixelsPerSecond => NormalPixels * ScaleX(ZoomX);

    /// <summary>Сколько секунд помещается по ширине.</summary>
    public double Seen => Width / PixelsPerSecond;

    /// <summary>Держать место в видео посередине.</summary>
    [ObservableProperty]
    public partial bool IsCentered { get; set; }

    /// <summary>Выделенное мышью место для новой строки, в секундах.</summary>
    public (double From, double To)? Range { get; set { field = value; Changed?.Invoke(); } }

    /// <summary>Рисунок нужно обновить.</summary>
    public event Action? Changed;

    public double X(double seconds) => (seconds - _start) * PixelsPerSecond;

    public double At(double x) => _start + (x / PixelsPerSecond);

    /// <summary>Читает звук открытого видео. Готовая часть видна сразу.</summary>
    public async Task ReadAsync()
    {
        await _reading.CancelAsync();
        _reading = new CancellationTokenSource();
        Sound = null;
        Range = null;
        _start = 0;
        OnPropertyChanged(nameof(ZoomXText));
        var token = _reading.Token;
        if (_player is not { Media: { } media, Audio: { } track })
        {
            _progress.Stop();
            Refresh();
            return;
        }

        var sound = Sound = new Waveform(media.Duration ?? TimeSpan.Zero);
        _progress.Start();
        Refresh();
        try
        {
            await _reader.ReadAsync(media, track, sound, token);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or Win32Exception)
        {
            // Открыли другое видео, или файл пропал: останется прочитанная часть.
        }

        if (sound == Sound)
        {
            _progress.Stop();
            Refresh();
        }
    }

    /// <summary>Прокручивает волну, если этот промежуток не виден целиком.</summary>
    public void Show(double from, double to)
    {
        var margin = Seen * 0.03;
        if (!IsCentered && (from < _start + margin || to > _start + Seen - margin))
        {
            // Очень длинный промежуток виден с начала.
            Start = Math.Min((from + to - Seen) / 2, from - margin);
        }
    }

    /// <summary>Меняет масштаб, место под мышью остаётся под мышью.</summary>
    public void ZoomAt(double seconds, double steps)
    {
        var share = (seconds - _start) / Seen;
        _isZooming = true;
        ZoomX = Math.Clamp(ZoomX + (steps * 5), 0, 100);
        _isZooming = false;
        Start = seconds - (share * Seen);
    }

    public void ResetZoom()
    {
        ZoomX = NormalZoom;
        ZoomY = NormalZoom;
    }

    /// <summary>Показывает звук всего видео сразу.</summary>
    public void ShowWhole() => ZoomX = 0;

    public void Refresh()
    {
        _start = IsCentered ? _player.Position - (Seen / 2) : Math.Clamp(_start, 0, Math.Max(0, _player.Length - Seen));
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _progress.Stop();
        _reading.Cancel();
    }

    partial void OnZoomXChanged(double oldValue, double newValue)
    {
        if (_isZooming)
        {
            return;
        }

        // Ползунок масштаба не должен уводить с того места, на которое смотрят.
        var seen = Width / (NormalPixels * ScaleX(oldValue));
        var share = (_player.Position - _start) / seen;
        var anchor = share is >= 0 and <= 1 ? _player.Position : _start + (seen / 2);
        _start = anchor - ((share is >= 0 and <= 1 ? share : 0.5) * Seen);
        Refresh();
    }

    partial void OnZoomYChanged(double value) => Changed?.Invoke();

    partial void OnIsCenteredChanged(bool value) => Refresh();

    private void Follow()
    {
        // Во время воспроизведения волна перелистывается, когда место доходит до края.
        var position = _player.Position;
        if (_player.IsPlaying && (position > _start + (Seen * 0.97) || position < _start))
        {
            _start = position - (Seen * 0.1);
        }

        Refresh();
    }

    // В начале ползунка на экран помещается всё видео, даже если оно идёт два часа.
    private double ScaleX(double zoom) =>
        Scale(zoom, _player.Length > 0 && Width > 0 ? Math.Min(0.25, Width / (_player.Length * NormalPixels)) : 0.25);

    /// <param name="smallest">Масштаб в начале ползунка. В конце он всегда 400 %.</param>
    private static double Scale(double zoom, double smallest) => zoom < NormalZoom
        ? Math.Pow(smallest, (NormalZoom - zoom) / NormalZoom)
        : Math.Pow(4, (zoom - NormalZoom) / (100 - NormalZoom));

    private static string Percent(double scale) => (scale * 100).ToString(scale < 0.095 ? "0.#" : "0", CultureInfo.CurrentCulture) + "%";
}
