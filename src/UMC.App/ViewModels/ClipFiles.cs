// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>
/// То, что монтаж узнаёт о файлах в фоне: кадры для дорожки, звуковые волны, ключевые кадры.
/// Файлы, которых в ролике больше нет, сразу отпускает.
/// </summary>
public sealed class ClipFiles : IDisposable
{
    private const int FrameWidth = 192;
    private const int MostFrames = 600;
    private const int Loaders = 2;

    private readonly AppServices _app;
    private readonly WaveformReader _waves;
    private readonly KeyframeReader _keyframes;
    private readonly DispatcherTimer _progress;
    private readonly Dictionary<string, Entry> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Entry File, long At)> _wanted = [];
    private int _loaders;
    private int _frames;
    private bool _isDisposed;

    public ClipFiles(AppServices app)
    {
        _app = app;
        _waves = new WaveformReader(app.Tools);
        _keyframes = new KeyframeReader(app.Tools);
        _progress = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Changed?.Invoke());
        _progress.Stop();
    }

    /// <summary>Прочитано что-то новое.</summary>
    public event Action? Changed;

    /// <summary>Читает файлы ролика и бросает остальные.</summary>
    /// <param name="others">Файлы, которых в ролике ещё нет, но их кадры уже нужны.</param>
    public void Use(Montage montage, IEnumerable<MediaInfo> others)
    {
        var needed = montage.Sources.Concat(others).DistinctBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var (path, file) in _files)
        {
            if (needed.TrueForAll(m => !m.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            {
                file.Stop();
            }
        }

        foreach (var media in needed)
        {
            if (!_files.TryGetValue(media.Path, out var file) || file.Media != media)
            {
                file?.Stop();
                _files[media.Path] = file = new Entry(media);
            }

            if (!file.IsRead && !file.IsReading)
            {
                _ = ReadAsync(file);
            }
        }
    }

    public Waveform? Sound(MediaInfo media) => Find(media)?.Sound;

    /// <summary>Ключевые кадры на участке, в секундах.</summary>
    public IReadOnlyList<double> KeyframesBetween(MediaInfo media, double from, double to) => Find(media)?.Keyframes.Between(from, to) ?? [];

    /// <summary>Последний ключевой кадр не позже этого места; null, если до него ещё не дочитали.</summary>
    public double? KeyframeBefore(MediaInfo media, double time)
    {
        // Начало файла подходит всегда, а время ключевого кадра округлено.
        const double Tolerance = 0.002;
        return time <= Tolerance ? 0
            : Find(media) is not { } file || file.Keyframes.ReadUntil < time ? null
            : file.Keyframes.Between(0, time + Tolerance) is { Count: > 0 } found ? found[^1] : 0;
    }

    /// <summary>Перед рисованием: прежние заказы кадров уже не нужны.</summary>
    public void ForgetWanted() => _wanted.Clear();

    /// <summary>Кадр около этого места. Пока его нет, даёт ближайший готовый.</summary>
    /// <param name="step">Через сколько секунд стоят соседние кадры на дорожке.</param>
    public Bitmap? Frame(MediaInfo media, double time, double step)
    {
        if (Find(media) is not { } file)
        {
            return null;
        }

        // Сетка общая для близких масштабов: при плавном увеличении почти все кадры остаются прежними.
        var grid = Math.Pow(2, Math.Floor(Math.Log2(Math.Max(0.04, step))));
        var last = Math.Max(0, (media.Duration?.TotalSeconds ?? 0) - 0.1);
        var at = (long)(Math.Clamp(Math.Round(time / grid) * grid, 0, last) * 1000);
        if (file.Frames.TryGetValue(at, out var frame) && frame is not null)
        {
            return frame;
        }

        if (!file.Frames.ContainsKey(at) && !_wanted.Contains((file, at)))
        {
            _wanted.Add((file, at));
            if (_loaders < Loaders)
            {
                _ = LoadAsync();
            }
        }

        // У пустого набора пар MinBy не вернул бы null, а бросил исключение.
        return file.Frames.Where(f => f.Value is not null).OrderBy(f => Math.Abs(f.Key - at)).FirstOrDefault().Value;
    }

    public void Dispose()
    {
        _isDisposed = true;
        _progress.Stop();
        _wanted.Clear();
        foreach (var file in _files.Values)
        {
            file.Stop();
        }
    }

    private Entry? Find(MediaInfo media) => _files.GetValueOrDefault(media.Path);

    private async Task ReadAsync(Entry file)
    {
        var token = file.Start();
        _progress.Start();
        try
        {
            var sound = file.Media.Tracks.Where(t => t is { Kind: TrackKind.Audio, IsForeign: false }).OrderByDescending(t => t.IsDefault).FirstOrDefault();
            await Task.WhenAll(
                file.Media.Tracks.Any(t => t.Kind == TrackKind.Video) ? _keyframes.ReadAsync(file.Media, file.Keyframes, token) : Task.CompletedTask,
                sound is null ? Task.CompletedTask : _waves.ReadAsync(file.Media, sound, file.Sound!, token));
            file.IsRead = true;
        }
        catch (OperationCanceledException)
        {
            // Куски этого файла удалили. Если их вернут, прочитаем заново.
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            // Файл пропал: останется прочитанная часть, а об ошибке скажет очередь.
            file.IsRead = true;
        }

        file.Finish(token);
        if (!_files.Values.Any(f => f.IsReading))
        {
            _progress.Stop();
        }

        Changed?.Invoke();
    }

    private async Task LoadAsync()
    {
        _loaders++;
        // Рисование ещё не закончилось и может заказать кадры, которые нужнее.
        await Task.Yield();
        while (!_isDisposed && _wanted.Count > 0)
        {
            var (file, at) = _wanted[0];
            _wanted.RemoveAt(0);
            if (!file.Frames.TryAdd(at, null))
            {
                continue;
            }

            file.Frames[at] = await _app.FrameAsync(file.Media, TimeSpan.FromMilliseconds(at), FrameWidth, CancellationToken.None);
            if (++_frames > MostFrames)
            {
                // Всё, что ещё видно, закажут снова.
                _frames = 0;
                foreach (var old in _files.Values)
                {
                    old.Frames.Clear();
                }
            }

            Changed?.Invoke();
        }

        _loaders--;
    }

    private sealed class Entry(MediaInfo media)
    {
        private CancellationTokenSource? _reading;

        public MediaInfo Media { get; } = media;
        public Dictionary<long, Bitmap?> Frames { get; } = [];
        public Waveform? Sound { get; private set; }
        public Keyframes Keyframes { get; private set; } = new();
        public bool IsRead { get; set; }
        public bool IsReading => _reading is not null;

        public CancellationToken Start()
        {
            _reading = new CancellationTokenSource();
            Keyframes = new Keyframes();
            Sound = Media.Tracks.Any(t => t is { Kind: TrackKind.Audio, IsForeign: false }) ? new Waveform(Media.Duration ?? TimeSpan.Zero) : null;
            return _reading.Token;
        }

        public void Stop()
        {
            _reading?.Cancel();
            _reading = null;
        }

        /// <summary>Чтение закончилось, если за это время не начали новое.</summary>
        public void Finish(CancellationToken token)
        {
            if (_reading?.Token == token)
            {
                _reading = null;
            }
        }
    }
}
