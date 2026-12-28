// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia.Threading;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Строка в «Информации»: слева название, справа значение.</summary>
public sealed record InfoRow(string Label, string Value);

/// <summary>Вкладка «Информация»: что за файл, что со звуком и графики кадра.</summary>
public sealed partial class MontageViewModel
{
    // Громкость считается один раз на файл: проход по всему звуку дорогой.
    private static readonly Dictionary<string, Loudness> Loudnesses = [];

    private LoudnessReader? _loudness;
    private string _loudnessKey = "";

    /// <summary>Сведения о видео выбранного куска.</summary>
    public IReadOnlyList<InfoRow> VideoRows { get; private set; } = [];

    /// <summary>Сведения о звуке выбранного куска.</summary>
    public IReadOnlyList<InfoRow> SoundRows { get; private set; } = [];

    /// <summary>Имя файла выбранного куска.</summary>
    public string InfoName => Clip is { } clip ? Path.GetFileName(clip.Source.Path) : "";

    /// <summary>Полный путь файла выбранного куска.</summary>
    public string InfoPath => Clip?.Source.Path ?? "";

    /// <summary>Что показывать графиком яркости.</summary>
    public Picker ScopeViewMode { get; private set; } = null!;

    /// <summary>«Информация» открыта: вкладка «Кусок» и выбран кусок.</summary>
    public bool IsInfoSeen => IsCutTab && Clip is not null;

    public bool IsLumaWaveSeen => IsInfoSeen && ScopeViewMode.Value is ScopeView.Wave;
    public bool IsLumaBarsSeen => IsInfoSeen && ScopeViewMode.Value is ScopeView.Bars;
    public bool IsLumaRoseSeen => IsInfoSeen && ScopeViewMode.Value is ScopeView.Rose;
    public bool IsLumaRingSeen => IsInfoSeen && ScopeViewMode.Value is ScopeView.Ring;

    /// <summary>Таймкод кадра, по которому нарисована яркость.</summary>
    public string InfoFrameTime => IsInfoSeen
        ? Frames(TimeSpan.FromSeconds(Math.Max(0, Player.Position - SoundOffset)), Clip?.Source.Tracks
            .FirstOrDefault(t => t.Kind is TrackKind.Video or TrackKind.Cover)?.FrameRate)
        : "";

    /// <summary>Волна выбранного куска: из неё берётся уровень звука.</summary>
    public Waveform? SoundWave => Clip is { } clip ? Files.Sound(clip.Source) : null;

    /// <summary>Уровень звука уже прочитан: график не пустой.</summary>
    public bool IsSoundLevelSeen => IsInfoSeen && SoundWave is { Count: > 0 };

    /// <summary>«L · R» у стерео, «М» у моно: что видно на графике уровня.</summary>
    public string SoundLevelHint => SoundWave?.IsStereo == true ? Strings.InfoLevelStereo : Strings.InfoLevelMono;

    /// <summary>Кусок в файле, в секундах.</summary>
    public double SoundFrom => Clip?.Start.TotalSeconds ?? 0;

    public double SoundTo => Clip?.End.TotalSeconds ?? 0;

    /// <summary>С какого места монтажа начинается кусок.</summary>
    public double SoundOffset => Shown.StartOf(Selected).TotalSeconds;

    /// <summary>Кадр ещё не пришёл из плеера: графики пустые.</summary>
    public bool IsScopeMissing => IsInfoSeen && Scope is null;

    private void CreateInfo()
    {
        // Таймкод идёт за плеером, а не за графиком: график считают реже.
        Player.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(Player.Position))
            {
                OnPropertyChanged(nameof(InfoFrameTime));
            }
        };

        ScopeViewMode = new Picker(
            [
                new(ScopeView.Wave, Strings.GraphWave), new(ScopeView.Bars, Strings.GraphBars),
                new(ScopeView.Rose, Strings.GraphRose), new(ScopeView.Ring, Strings.GraphRing),
            ],
            _app.Settings.MontageScopeView,
            value =>
            {
                _app.Settings.MontageScopeView = (ScopeView)value!;
                ShowScopeView();
                _app.SaveSettings();
            });
    }

    private void ShowScopeView()
    {
        foreach (var name in new[] { nameof(IsLumaWaveSeen), nameof(IsLumaBarsSeen), nameof(IsLumaRoseSeen), nameof(IsLumaRingSeen) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Собирает сведения о файле и запускает подсчёт громкости, если её ещё не считали.</summary>
    private void ShowInfo()
    {
        if (Clip is not { } clip)
        {
            VideoRows = [];
            SoundRows = [];
        }
        else
        {
            var media = clip.Source;
            var video = media.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Video or TrackKind.Cover);
            var audio = media.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio);
            VideoRows =
            [
                new(Strings.InfoFormat, Texts.Join(FileFormat(media.Path), video is null ? null : Texts.Codec(video.Codec))),
                new(Strings.InfoFrame, Texts.Join(
                    video is { Width: { } width, Height: { } height } ? $"{width}×{height}" : null,
                    video?.FrameRate is { } rate ? Texts.Fill(Strings.Fps, Texts.FrameRate(rate)) : null)),
                new(Strings.InfoLength, Frames(media.Duration, video?.FrameRate)),
                new(Strings.InfoBitrate, media.BitRate is { } bits ? Texts.Rate(bits / 1000.0) : "—"),
                new(Strings.InfoSize, Texts.Size(media.Size)),
                new(Strings.InfoShot, Shot(media.Path)),
            ];
            SoundRows =
            [
                new(Strings.InfoCodec, audio is null
                    ? Strings.InfoNoSound
                    : Texts.Join(Texts.Codec(audio.Codec), audio.BitRate is { } soundRate ? Texts.Rate(soundRate / 1000.0) : null)),
                new(Strings.InfoChannels, Channels(audio)),
                new(Strings.InfoLoudness, LoudnessText(media, lufs: true)),
                new(Strings.InfoPeak, LoudnessText(media, lufs: false)),
            ];
            ReadLoudness(media);
        }

        foreach (var name in new[]
        {
            nameof(VideoRows), nameof(SoundRows), nameof(InfoName), nameof(InfoPath), nameof(IsInfoSeen), nameof(IsScopeMissing),
            nameof(SoundWave), nameof(IsSoundLevelSeen), nameof(SoundLevelHint), nameof(SoundFrom), nameof(SoundTo), nameof(SoundOffset),
            nameof(InfoFrameTime),
        })
        {
            OnPropertyChanged(name);
        }

        ShowScopeView();
    }

    /// <summary>Дочитали волну: уровень звука появился или подрос.</summary>
    private void ShowSoundLevel()
    {
        if (!IsInfoSeen)
        {
            return;
        }

        OnPropertyChanged(nameof(SoundWave));
        OnPropertyChanged(nameof(IsSoundLevelSeen));
        OnPropertyChanged(nameof(SoundLevelHint));
    }

    /// <summary>Громкость или пик в виде строки; прочерк, пока цифры нет.</summary>
    private string LoudnessText(MediaInfo media, bool lufs)
    {
        if (!Loudnesses.TryGetValue(Key(media), out var known))
        {
            return "—";
        }

        return lufs
            ? known.Lufs is { } level ? Number(level, 1) + " " + Strings.UnitLufs : "—"
            : known.Peak is { } peak ? Number(peak, 1) + " " + Strings.MontageDecibels : "—";
    }

    /// <summary>Читает громкость из файла один раз и запоминает.</summary>
    private void ReadLoudness(MediaInfo media)
    {
        var key = Key(media);
        if (Loudnesses.ContainsKey(key) || _loudnessKey == key)
        {
            return;
        }

        _loudnessKey = key;
        _loudness ??= new LoudnessReader(_app.Tools);
        _ = Task.Run(async () =>
        {
            var value = await _loudness.ReadAsync(media).ConfigureAwait(false);
            Loudnesses[key] = value;
            Dispatcher.UIThread.Post(() =>
            {
                if (Clip is { } clip && Key(clip.Source) == key)
                {
                    ShowInfo();
                }
            });
        });
    }

    private static string Key(MediaInfo media) => $"{media.Path}|{media.Size}";

    private static string FileFormat(string path) =>
        Path.GetExtension(path).TrimStart('.').ToUpperInvariant() is { Length: > 0 } name ? name : "—";

    /// <summary>Длительность с кадрами: 00:02:14:00.</summary>
    private static string Frames(TimeSpan? duration, double? rate)
    {
        if (duration is not { } time)
        {
            return "—";
        }

        var frames = rate is { } perSecond ? (int)Math.Round(time.TotalSeconds % 1 * perSecond) : 0;
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}:{frames:00}";
    }

    private static string Channels(MediaTrack? audio)
    {
        if (audio is null)
        {
            return "—";
        }

        if (audio.Channels is not { } count)
        {
            return Texts.Channels(null);
        }

        var kind = count switch
        {
            1 => Strings.InfoMono,
            2 => Strings.InfoStereo,
            _ => Strings.InfoMulti,
        };
        return Texts.Join(
            kind + " " + Texts.Channels(count),
            audio.SampleRate is { } rate ? Texts.Fill(Strings.InfoKHz, (rate / 1000.0).ToString("0.#", CultureInfo.CurrentCulture)) : null);
    }

    /// <summary>Когда файл снят: по времени создания, если система его знает.</summary>
    private static string Shot(string path)
    {
        try
        {
            var created = File.GetCreationTime(path);
            var time = created.Year > 1980 ? created : File.GetLastWriteTime(path);
            return time.ToString("dd.MM.yyyy, HH:mm", CultureInfo.CurrentCulture);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "—";
        }
    }

    private static string Number(double value, int digits) =>
        value.ToString("0." + new string('0', digits), CultureInfo.CurrentCulture).Replace("-", "−");
}
