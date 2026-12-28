// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Subtitles;
using UMC.Core.Montages;
using UMC.Core.Playback;

namespace UMC.App.ViewModels;

/// <summary>Плеер конвертера и редактора субтитров. Без видео остаётся просто местом на шкале времени.</summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly AppServices _app;
    private readonly MediaPlayer _player;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _rest;
    private double _position;
    private double _emptyLength = 60;
    private Action? _hideHint;

    public PlayerViewModel(AppServices app)
    {
        _app = app;
        _player = new MediaPlayer(app.Tools) { Volume = app.Settings.PlayerVolume / 100.0 };
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Stop();
        // Видео на паузе не должно мешать удалить или переименовать файл. Кадр остаётся на экране.
        _rest = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) =>
        {
            _player.Release();
            Watch();
        });
        _rest.Stop();
        Speed = new Picker(
            new[] { 0.5, 0.75, 1, 1.25, 1.5, 2 }.Select(v => new Choice(v, v.ToString("0.0#", CultureInfo.CurrentCulture) + "x")),
            1.0,
            v =>
            {
                _player.Speed = (double)v!;
                Watch();
            });
    }

    public MediaInfo? Media => _player.Media;
    public MediaTrack? Audio => _player.Audio;

    /// <summary>Открыто видео или ролик из кусков.</summary>
    public bool HasMedia => _player.IsOpen;
    public bool HoldsFile => _player.HoldsFile;
    public string FileName => Media is { } media ? Path.GetFileName(media.Path) : "";
    public VideoFrame? Frame => _player.Frame;
    public Picker Speed { get; }

    /// <summary>Длина в секундах.</summary>
    public double Length => HasMedia ? _player.Duration.TotalSeconds : _emptyLength;

    /// <summary>Место в видео в секундах. Изменить — значит перемотать.</summary>
    public double Position
    {
        get => _position;
        set => Seek(value);
    }

    public TimeSpan Time => TimeSpan.FromSeconds(_position);
    public string PositionShort => Texts.Position(Time);
    public string PositionText => HasMedia ? $"{Texts.Position(Time)} / {Texts.Position(_player.Duration)}" : Texts.Position(Time);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayIcon))]
    public partial bool IsPlaying { get; private set; }

    public Controls.IconKind PlayIcon => IsPlaying ? Controls.IconKind.Pause : Controls.IconKind.Play;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInWindow))]
    public partial bool IsFullScreen { get; private set; }

    public bool IsInWindow => !IsFullScreen;

    /// <summary>Субтитры, которые сейчас на экране.</summary>
    [ObservableProperty]
    public partial string Caption { get; set; } = "";

    /// <summary>Как выглядит текст: тот же стиль уходит в готовый файл.</summary>
    [ObservableProperty]
    public partial AssStyle? CaptionStyle { get; set; }

    /// <summary>В каких единицах внутри субтитров заданы точки.</summary>
    [ObservableProperty]
    public partial Avalonia.Size CaptionCanvas { get; set; } = new(384, 288);

    /// <summary>Громкость в процентах.</summary>
    public double Volume
    {
        get => _app.Settings.PlayerVolume;
        set
        {
            var volume = (int)Math.Round(value);
            if (volume != _app.Settings.PlayerVolume)
            {
                _app.Settings.PlayerVolume = volume;
                _player.Volume = volume / 100.0;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Появился новый кадр, или видео закрыли.</summary>
    public event Action? FrameChanged;

    /// <summary>Изменилось место в видео.</summary>
    public event Action? Moved;

    /// <param name="media">null — закрыть видео.</param>
    /// <param name="from">С какого места начать, в секундах.</param>
    public void Open(MediaInfo? media, double from = 0)
    {
        if (media is null)
        {
            _player.Close();
        }
        else
        {
            _player.Open(media, TimeSpan.FromSeconds(from));
        }

        // Сначала место, потом длина: иначе ползунок сам отмотал бы видео.
        SetPosition(0);
        RefreshMedia();
        if (_player.Position > TimeSpan.Zero)
        {
            SetPosition(_player.Position.TotalSeconds);
        }

        FrameChanged?.Invoke();
        Watch();
    }

    /// <summary>Показывает ролик из кусков, в том числе после каждой правки. Пустой закрывает плеер.</summary>
    /// <param name="position">Место в ролике в секундах.</param>
    /// <param name="isCompared">Показать слева кадр без эффектов.</param>
    /// <param name="pictures">Тот же ролик с лёгкими копиями вместо тяжёлых видео.</param>
    public void Open(Montage montage, MontageFormat format, double position, bool isCompared = false, Montage? pictures = null)
    {
        _player.Open(montage, format, TimeSpan.FromSeconds(Math.Max(0, position)), isCompared, pictures);
        RefreshMedia();
        SetPosition(_player.Position.TotalSeconds);
        if (Frame is null)
        {
            FrameChanged?.Invoke();
        }

        Watch();
    }

    /// <summary>Не больше стольких строк в кадре; null – по размеру окна.</summary>
    public int? MaxLines
    {
        get => _player.MaxLines;
        set => _player.MaxLines = value;
    }

    /// <summary>Какую дорожку слушать.</summary>
    public void Listen(MediaTrack? track)
    {
        _player.Listen(track);
        Watch();
    }

    /// <summary>Громкость общая: её могли поменять в другом разделе.</summary>
    public void RefreshVolume()
    {
        _player.Volume = Volume / 100.0;
        OnPropertyChanged(nameof(Volume));
    }

    /// <summary>Длина шкалы, пока видео не открыто.</summary>
    public void SetEmptyLength(double seconds)
    {
        if (Math.Abs(_emptyLength - seconds) > 0.0005)
        {
            _emptyLength = seconds;
            if (!HasMedia)
            {
                OnPropertyChanged(nameof(Length));
            }
        }
    }

    public void Seek(double seconds)
    {
        seconds = double.IsFinite(seconds) ? Math.Clamp(seconds, 0, Length) : 0;
        if (Math.Abs(seconds - _position) < 0.0005)
        {
            return;
        }

        _player.Seek(TimeSpan.FromSeconds(seconds));
        SetPosition(seconds);
        Watch();
    }

    public void SetViewSize(int width, int height)
    {
        _player.SetViewSize(width, height);
        Watch();
    }

    public void Pause()
    {
        _player.Pause();
        Watch();
    }

    /// <summary>Останавливает видео и отпускает файл.</summary>
    public void Release()
    {
        IsFullScreen = false;
        _player.Release();
        Watch();
    }

    public void Dispose()
    {
        _timer.Stop();
        _rest.Stop();
        _player.Dispose();
    }

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private void Play()
    {
        if (_player.IsPlaying)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }

        Watch();
    }

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private void Stop()
    {
        _player.Pause();
        Seek(0);
        Watch();
    }

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private void ToggleFullScreen()
    {
        IsFullScreen = !IsFullScreen;
    }

    partial void OnIsFullScreenChanged(bool value)
    {
        _hideHint?.Invoke();
        _hideHint = value ? _app.Show(Strings.SubFullLeave) : null;
    }

    private void Tick()
    {
        if (_player.Tick())
        {
            FrameChanged?.Invoke();
        }

        if (_player.IsPlaying || IsPlaying)
        {
            SetPosition(_player.Position.TotalSeconds);
        }

        Watch();
    }

    /// <summary>Таймер работает, только пока есть чего ждать.</summary>
    private void Watch()
    {
        IsPlaying = _player.IsPlaying;
        if (_player.IsBusy != _timer.IsEnabled)
        {
            _timer.IsEnabled = _player.IsBusy;
        }

        var isResting = !_player.IsBusy && _player.HoldsFile;
        if (isResting != _rest.IsEnabled)
        {
            _rest.IsEnabled = isResting;
        }
    }

    private void SetPosition(double seconds)
    {
        _position = seconds;
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(PositionShort));
        Moved?.Invoke();
    }

    private void RefreshMedia()
    {
        OnPropertyChanged(nameof(HasMedia));
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(PositionShort));
        PlayCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        ToggleFullScreenCommand.NotifyCanExecuteChanged();
    }
}
