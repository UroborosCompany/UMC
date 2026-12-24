// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.Core.Playback;

/// <summary>
/// Плеер на FFmpeg: одна его копия отдаёт кадры, другая звук. Все методы вызываются из одного потока,
/// обычно из потока окна; он же несколько десятков раз в секунду вызывает <see cref="Tick"/>.
/// </summary>
/// <param name="openSound">Открывает звуковое устройство; null, если его нет. Тогда видео идёт по часам.</param>
/// <param name="time">Часы. Свои нужны тестам, чтобы не зависеть от занятости компьютера.</param>
public sealed class MediaPlayer(FfmpegTools tools, Func<IAudioOutput?>? openSound = null, TimeProvider? time = null) : IDisposable
{
    // Если кадры отстали сильнее, ждём их, а не показываем слайды.
    private static readonly TimeSpan MaxLag = TimeSpan.FromSeconds(0.5);

    private readonly Func<IAudioOutput?> _openSound = openSound ?? DefaultSound;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _started;
    private PlaybackSource? _source;
    private FrameStream? _frames;
    private SoundStream? _sound;
    private (int Width, int Height) _view = (640, 360);
    private TimeSpan _anchor;
    private TimeSpan _shown;
    private bool _isWaiting;
    private bool _needsFrame;
    private bool _seekAgain;
    private double _volume = 0.7;
    private double _speed = 1;

    /// <summary>Открытый файл; null, если открыт ролик из кусков или ничего.</summary>
    public MediaInfo? Media { get; private set; }

    /// <summary>Есть что показывать.</summary>
    public bool IsOpen => _source is not null;

    /// <summary>Дорожка, которая звучит; null, если звука нет.</summary>
    public MediaTrack? Audio => (_source as FileSource)?.Audio;

    public TimeSpan Duration => _source?.Duration ?? TimeSpan.Zero;
    public bool IsPlaying { get; private set; }

    /// <summary>Нужны вызовы <see cref="Tick"/>: видео идёт или кадр ещё не готов.</summary>
    public bool IsBusy => IsPlaying || _needsFrame;

    /// <summary>Файл открыт. Windows не даёт удалить или переименовать его, пока это так.</summary>
    public bool HoldsFile => _frames is not null || _sound is not null;

    /// <summary>Кадр, который сейчас на экране.</summary>
    public VideoFrame? Frame { get; private set; }

    public TimeSpan Position
    {
        get
        {
            var position = IsPlaying && !_isWaiting ? _anchor + _time.GetElapsedTime(_started) * _speed : _anchor;
            return position < Duration ? position : Duration;
        }
    }

    /// <summary>От 0 до 1.</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            if (_sound is not null)
            {
                _sound.Volume = _volume;
            }
        }
    }

    /// <summary>От 0,5 до 2. Высота голоса не меняется.</summary>
    public double Speed
    {
        get => _speed;
        set
        {
            if (Math.Abs(_speed - value) < 0.001)
            {
                return;
            }

            Hold(Position);
            _speed = value;
            StopSound();
            if (IsPlaying)
            {
                StartSound();
            }
        }
    }

    /// <param name="from">С какого места начать.</param>
    public void Open(MediaInfo media, TimeSpan from = default)
    {
        Close();
        Media = media;
        _source = new FileSource(media);
        Seek(from);
    }

    /// <summary>Открывает ролик из кусков. Если он уже открыт, показывает его после правки: прежний кадр остаётся, пока не готов новый.</summary>
    /// <param name="isCompared">Показать слева кадр без эффектов.</param>
    /// <param name="pictures">Тот же ролик с лёгкими копиями вместо тяжёлых видео.</param>
    public void Open(Montage montage, MontageFormat format, TimeSpan position, bool isCompared = false, Montage? pictures = null)
    {
        if (montage.Clips.Count == 0)
        {
            Close();
            return;
        }

        if (_source is FileSource)
        {
            Close();
        }

        _source = new MontageSource(montage, format, isCompared, pictures);
        Seek(position);
    }

    /// <summary>Меняет дорожку, которая звучит. Дорожка может лежать и в другом файле.</summary>
    public void Listen(MediaTrack? track)
    {
        if (_source is not FileSource file || track == file.Audio)
        {
            return;
        }

        file.Audio = track;
        Hold(Position);
        StopSound();
        if (IsPlaying)
        {
            StartSound();
        }
    }

    public void Close()
    {
        Release();
        IsPlaying = false;
        Media = null;
        _source = null;
        Frame = null;
        Hold(TimeSpan.Zero);
    }

    /// <summary>Отпускает файл: пока плеер не нужен, видео можно переименовать или удалить. Последний кадр остаётся.</summary>
    public void Release()
    {
        Pause();
        StopSound();
        _frames?.Dispose();
        _frames = null;
        _needsFrame = _seekAgain = false;
    }

    /// <summary>Не больше стольких строк в кадре: так тяжёлый ролик играет без рывков; null – по размеру окна.</summary>
    public int? MaxLines
    {
        get;
        set
        {
            if (field != value)
            {
                var before = _source is { HasVideo: true } ? FrameSize() : default;
                field = value;
                if (_frames is not null && before != FrameSize())
                {
                    StartFrames(Position);
                }
            }
        }
    }

    /// <summary>Размер места для видео в точках экрана: крупнее распаковывать незачем.</summary>
    public void SetViewSize(int width, int height)
    {
        _view = (Math.Max(16, width), Math.Max(16, height));
        // Если файл уже отпустили, размер помнит последний кадр.
        var size = _frames is { } frames ? (frames.Width, frames.Height) : Frame is { } frame ? (frame.Width, frame.Height) : default;
        if (_source is { HasVideo: true } && size != default && size != FrameSize())
        {
            StartFrames(Position);
        }
    }

    public void Play()
    {
        if (_source is null || IsPlaying)
        {
            return;
        }

        if (Position >= Duration - TimeSpan.FromMilliseconds(100))
        {
            Seek(TimeSpan.Zero);
        }

        IsPlaying = true;
        Hold(_anchor);
        if (_frames is null)
        {
            StartFrames(_anchor);
        }

        if (_sound is null)
        {
            StartSound();
        }
    }

    public void Pause()
    {
        if (IsPlaying)
        {
            var position = Position;
            IsPlaying = false;
            Hold(position);
            _sound?.Pause();
        }
    }

    public void Seek(TimeSpan position)
    {
        if (_source is null)
        {
            return;
        }

        Hold(position < TimeSpan.Zero ? TimeSpan.Zero : position > Duration ? Duration : position);
        StopSound();
        if (_frames is not null && _needsFrame)
        {
            // Пока тянут ползунок, показываем каждый кадр, который успел распаковаться.
            _seekAgain = true;
        }
        else
        {
            StartFrames(_anchor);
        }

        if (IsPlaying)
        {
            StartSound();
        }
    }

    /// <summary>Двигает время и выбирает кадр.</summary>
    /// <returns>true, если появился новый <see cref="Frame"/>.</returns>
    public bool Tick()
    {
        if (_source is null)
        {
            return false;
        }

        var hasNew = false;
        if (_needsFrame && _frames is not null && (!_frames.IsEmpty || _frames.HasEnded))
        {
            hasNew = Show(_frames.TakeFirst());
            _needsFrame = false;
            if (_seekAgain)
            {
                StartFrames(_anchor);
                return hasNew;
            }
        }

        if (!IsPlaying)
        {
            return hasNew;
        }

        if (_isWaiting)
        {
            if (_needsFrame || _frames is { IsReady: false } || _sound is { IsReady: false })
            {
                return hasNew;
            }

            _isWaiting = false;
            _started = _time.GetTimestamp();
            _sound?.Resume();
        }

        FollowSound();
        hasNew |= Show(_frames?.Take(Position));
        if (Position >= Duration)
        {
            Pause();
        }
        else if (_frames is { IsEmpty: true, HasEnded: false } && Position - _shown > MaxLag)
        {
            Hold(Position);
            _sound?.Pause();
        }

        return hasNew;
    }

    public void Dispose() => Close();

    private static IAudioOutput? DefaultSound() => OperatingSystem.IsWindows() ? WaveOutput.Open() : null;

    /// <summary>Останавливает время в этом месте. Если видео идёт, время снова пойдёт, когда будут готовы и кадры, и звук.</summary>
    private void Hold(TimeSpan position)
    {
        _anchor = position;
        _isWaiting = IsPlaying;
    }

    private void FollowSound()
    {
        if (_sound?.Position is not { } heard)
        {
            return;
        }

        // Устройство сообщает время ступеньками. Маленькую разницу сглаживаем, большую исправляем сразу.
        var drift = heard - Position;
        if (drift.Duration() > TimeSpan.FromSeconds(0.15))
        {
            _anchor = heard;
            _started = _time.GetTimestamp();
        }
        else
        {
            _anchor += drift * 0.05;
        }
    }

    private bool Show(VideoFrame? frame)
    {
        if (frame is null)
        {
            return false;
        }

        _frames?.Recycle(Frame);
        Frame = frame;
        _shown = frame.Time;
        return true;
    }

    private void StartFrames(TimeSpan from)
    {
        _frames?.Dispose();
        _frames = null;
        _needsFrame = _seekAgain = false;
        if (_source is not { HasVideo: true })
        {
            return;
        }

        // В самом конце файла кадров нет, поэтому берём последний.
        var last = Duration - TimeSpan.FromSeconds(1 / _source.FrameRate) * 1.5;
        from = from > last ? (last > TimeSpan.Zero ? last : TimeSpan.Zero) : from;
        var (width, height) = FrameSize();
        _frames = new FrameStream(tools, _source, from, width, height);
        _shown = from;
        _needsFrame = true;
    }

    private void StartSound()
    {
        StopSound();
        if (_source is { HasAudio: true } && _openSound() is { } output)
        {
            _sound = new SoundStream(tools, _source, _anchor, _speed, _volume, output);
        }
    }

    private void StopSound()
    {
        _sound?.Dispose();
        _sound = null;
    }

    /// <summary>Наибольший размер с пропорциями видео, который помещается в отведённое место.</summary>
    private (int Width, int Height) FrameSize()
    {
        var (width, height) = _source!.Size;
        var scale = Math.Min(1, Math.Min(_view.Width / width, _view.Height / height));
        if (MaxLines is { } lines)
        {
            scale = Math.Min(scale, lines / Math.Min(width, height));
        }

        return (Even(width * scale), Even(height * scale));

        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
    }
}
