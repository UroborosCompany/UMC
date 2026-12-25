// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Что открыто в части «Звук».</summary>
public enum SoundPage
{
    /// <summary>Громкость и частоты выбранного куска.</summary>
    Clip,

    /// <summary>Дорожки всего ролика: громкость, тишина и кто под кого стихает.</summary>
    Mix,
}

/// <summary>Что дорожка делает, когда говорят.</summary>
public enum TrackRole
{
    /// <summary>Как все.</summary>
    Plain,

    /// <summary>Здесь говорят.</summary>
    Voice,

    /// <summary>Становится тише, когда говорят.</summary>
    Ducked,
}

/// <summary>Часть «Звук»: громкость куска, частоты, очистка и микшер дорожек.</summary>
public sealed partial class MontageViewModel
{
    // Готовые наборы частот: 100, 300, 1000, 3000 и 8000 Гц.
    private static readonly (string Key, int[] Bands)[] EqPresets =
    [
        ("voice", [-9, -3, 1, 4, 2]),
        ("hum", [-12, -5, 0, 0, 0]),
        ("warm", [4, 3, 0, -2, -3]),
    ];

    private List<MixRow> _mixRows = [];
    private VoiceRecorder? _recorder;
    private string? _recorded;

    public Picker SoundTab { get; private set; } = null!;
    public Picker EqPreset { get; private set; } = null!;
    public IReadOnlyList<Knob> EqBands { get; private set; } = [];
    public Knob AudioNoise { get; private set; } = null!;
    public Knob Duck { get; private set; } = null!;

    /// <summary>Дорожки в микшере: главная и все, где есть картинка или звук.</summary>
    public IReadOnlyList<MixRow> MixRows => _mixRows;

    public bool IsSoundClip => SoundTab.Value is SoundPage.Clip;
    public bool IsSoundMix => SoundTab.Value is SoundPage.Mix;

    /// <summary>Идёт запись с микрофона.</summary>
    [ObservableProperty]
    public partial bool IsRecording { get; private set; }

    /// <summary>Надпись на кнопке записи.</summary>
    public string RecordText => IsRecording ? Strings.MontageRecordStop : Strings.MontageRecord;

    public string RecordHint => IsRecording ? Strings.MontageRecordGoing : Strings.MontageRecordHint;

    /// <summary>Кто говорит и кто стихает: подпись под микшером.</summary>
    public string MixHint => Texts.Fill(Strings.MontageDuckHint, Voices.Any() ? string.Join(", ", Voices) : Strings.MontageNobody, Hushed.Any() ? string.Join(", ", Hushed) : Strings.MontageNobody);

    /// <summary>Куску можно менять звук: у картинки звука нет.</summary>
    public bool IsSoundSeen => Clip is { } clip && MontagePlanner.HasSound(clip.Source);

    private IEnumerable<string> Voices => _mixRows.Where(r => r.IsVoice).Select(r => r.Name);
    private IEnumerable<string> Hushed => _mixRows.Where(r => r.IsDucked).Select(r => r.Name);

    /// <summary>Сгладить тихое и громкое.</summary>
    public bool IsAudioEvened
    {
        get => Clip?.Effects.IsAudioEvened == true;
        set
        {
            if (Clip is not null && Clip.Effects.IsAudioEvened != value)
            {
                Change(e => e with { IsAudioEvened = value }, nameof(IsAudioEvened));
            }
        }
    }

    private void CreateSound()
    {
        SoundTab = new Picker(
            [new(SoundPage.Clip, Strings.MontageSoundClip), new(SoundPage.Mix, Strings.MontageSoundMix)],
            SoundPage.Clip,
            _ => ShowSoundPage());
        List<Choice> presets =
        [
            new("", Strings.MontageEqNone), .. EqPresets.Select(p => (Choice)new Choice(p.Key, EqName(p.Key))), new("own", Strings.MontageEqOwn),
        ];
        EqPreset = new Picker(presets, "", v => TakeEq(v as string ?? ""));
        EqBands =
        [
            new(Strings.MontageEqBandLow, -12, 12, 1, Decibels, v => Change(e => e with { EqLow = (int)v }, "Eq")),
            new(Strings.MontageEqBandLowMid, -12, 12, 1, Decibels, v => Change(e => e with { EqLowMid = (int)v }, "Eq")),
            new(Strings.MontageEqBandMid, -12, 12, 1, Decibels, v => Change(e => e with { EqMid = (int)v }, "Eq")),
            new(Strings.MontageEqBandHighMid, -12, 12, 1, Decibels, v => Change(e => e with { EqHighMid = (int)v }, "Eq")),
            new(Strings.MontageEqBandHigh, -12, 12, 1, Decibels, v => Change(e => e with { EqHigh = (int)v }, "Eq")),
        ];
        AudioNoise = new Knob(Strings.MontageNoise, 0, 100, 5, Whole, v => Change(e => e with { AudioNoise = (int)v }, nameof(AudioNoise)));
        Duck = new Knob(Strings.MontageDuckBy, 0, 24, 1, Decibels, v => Edit(m => m with { Duck = (int)v }, Selected, key: nameof(Duck)));

        static string Whole(double value) => value.ToString("0", CultureInfo.CurrentCulture);
        static string Decibels(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture) + " " + Strings.MontageDecibels;
    }

    private static string EqName(string key) => key switch
    {
        "voice" => Strings.MontageEqVoice,
        "hum" => Strings.MontageEqHum,
        "warm" => Strings.MontageEqWarm,
        _ => Strings.MontageEqNone,
    };

    /// <summary>Какой набор частот сейчас стоит у куска: готовый или своё.</summary>
    private static string EqKeyOf(ClipEffects effects)
    {
        if (!effects.IsEqChanged)
        {
            return "";
        }

        return EqPresets.FirstOrDefault(p => p.Bands.SequenceEqual(effects.Eq)).Key ?? "own";
    }

    /// <summary>Берёт готовые частоты целиком: ползунки встают на место.</summary>
    private void TakeEq(string key)
    {
        var bands = EqPresets.FirstOrDefault(p => p.Key == key).Bands ?? [0, 0, 0, 0, 0];
        if (Clip is not null && (key == "own" || !Clip.Effects.Eq.SequenceEqual(bands)))
        {
            Change(e => e with { EqLow = bands[0], EqLowMid = bands[1], EqMid = bands[2], EqHighMid = bands[3], EqHigh = bands[4] }, "Eq");
            ShowSoundNow();
        }
    }

    private void ShowSoundPage()
    {
        OnPropertyChanged(nameof(IsSoundClip));
        OnPropertyChanged(nameof(IsSoundMix));
        ShowSoundNow();
    }

    private void ShowSoundNow()
    {
        if (Clip is { } clip)
        {
            ShowSound(clip);
        }
    }

    /// <summary>Показывает настройки звука куска и микшер.</summary>
    private void ShowSound(MontageClip clip)
    {
        var effects = clip.Effects;
        foreach (var (knob, value) in EqBands.Zip(effects.Eq))
        {
            knob.Show(value);
        }

        AudioNoise.Show(effects.AudioNoise);
        Duck.Show(_montage.Duck);
        EqPreset.Show(EqKeyOf(effects));
        OnPropertyChanged(nameof(IsAudioEvened));
        OnPropertyChanged(nameof(IsSoundSeen));
        ShowMixRows();
    }

    /// <summary>Дорожки микшера: главная и все, где есть картинка или звук.</summary>
    private void ShowMixRows()
    {
        (int Id, string Name, TrackState State)[] tracks =
        [
            (0, $"{Strings.MontageTrackVideo} 1", _montage.Main),
            .. _montage.Layers.Where(l => l.Kind != LayerKind.Text).Select(l => (l.Id, l.Name, l.State)),
        ];
        if (!tracks.Select(t => t.Id).SequenceEqual(_mixRows.Select(r => r.Id)))
        {
            _mixRows = [.. tracks.Select(t => new MixRow(this, t.Id, t.Name))];
            OnPropertyChanged(nameof(MixRows));
        }

        foreach (var (row, track) in _mixRows.Zip(tracks))
        {
            row.Show(track.Name, track.State);
        }

        OnPropertyChanged(nameof(MixHint));
    }

    /// <summary>Записывает голос с микрофона в отдельный файл проекта и кладёт его на дорожку звука.</summary>
    [RelayCommand]
    private async Task RecordVoice()
    {
        if (IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        _recorder ??= new VoiceRecorder(_app.Tools);
        var devices = await _recorder.FindAsync(CancellationToken.None);
        if (devices.Count == 0)
        {
            _app.Show(Strings.MontageRecordNoDevice);
            return;
        }

        // Запись живёт рядом с проектом: её нельзя потерять при сохранении ролика.
        Directory.CreateDirectory(_app.Folder);
        _recorded = Path.Combine(_app.Folder, $"Запись {DateTime.Now:HH-mm-ss}.wav");
        try
        {
            _recorder.Start(_recorded, devices[0]);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _app.Show(Strings.MontageRecordNoDevice);
            _recorded = null;
            return;
        }

        IsRecording = true;
        OnPropertyChanged(nameof(RecordText));
        OnPropertyChanged(nameof(RecordHint));
    }

    private async Task StopRecordingAsync()
    {
        if (_recorder is null)
        {
            return;
        }

        await _recorder.StopAsync(CancellationToken.None);
        IsRecording = false;
        OnPropertyChanged(nameof(RecordText));
        OnPropertyChanged(nameof(RecordHint));
        if (_recorded is { } path && File.Exists(path) && new FileInfo(path).Length > 1024)
        {
            await AddRecordingAsync(path);
        }
        else
        {
            _app.Show(Strings.MontageRecordEmpty);
        }

        _recorded = null;
    }

    /// <summary>Кладёт запись на новую дорожку звука с того места, где стоит указатель.</summary>
    public Task AddRecordingAsync(string path) => PutFilesAsync([path], NewRow, Player.Position);

    internal void SetTrack(int id, TrackState state) =>
        Edit(m => id == 0 ? m with { Main = state } : m.With(m.Layers.First(l => l.Id == id) with { State = state }), Selected);

    internal TrackState TrackOf(int id) => id == 0 ? _montage.Main : _montage.Layers.FirstOrDefault(l => l.Id == id)?.State ?? default;
}

/// <summary>Дорожка в микшере: громкость, тишина и роль при разговоре.</summary>
public sealed partial class MixRow : ObservableObject
{
    private readonly MontageViewModel _owner;
    private readonly int _id;

    public MixRow(MontageViewModel owner, int id, string name)
    {
        (_owner, _id, Name) = (owner, id, name);
        Volume = new Knob(Strings.SubVolume, -60, 12, 1, Db, v => owner.SetTrack(id, owner.TrackOf(id) with { Gain = (int)v }));
        Role = new Picker(
            [new(TrackRole.Plain, Strings.MontageRolePlain), new(TrackRole.Voice, Strings.MontageRoleVoice), new(TrackRole.Ducked, Strings.MontageRoleDucked)],
            TrackRole.Plain,
            v => owner.SetTrack(id, owner.TrackOf(id) with { IsVoice = Equals(v, TrackRole.Voice), IsDucked = Equals(v, TrackRole.Ducked) }));
    }

    public int Id => _id;

    public string Name { get; private set; }

    /// <summary>Громкость всей дорожки в децибелах.</summary>
    public Knob Volume { get; }

    /// <summary>Кто говорит и кто стихает.</summary>
    public Picker Role { get; }

    public bool IsVoice => Equals(Role.Value, TrackRole.Voice);
    public bool IsDucked => Equals(Role.Value, TrackRole.Ducked);

    public bool IsMuted
    {
        get => TrackOf().IsMuted;
        set
        {
            if (TrackOf().IsMuted != value)
            {
                _owner.SetTrack(_id, TrackOf() with { IsMuted = value });
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Ставит на место то, что в ролике: название, громкость, тишину и роль.</summary>
    public void Show(string title, TrackState state)
    {
        if (Name != title)
        {
            Name = title;
            OnPropertyChanged(nameof(Name));
        }

        Volume.Show(state.Gain);
        Role.Show(state.IsDucked ? TrackRole.Ducked : state.IsVoice ? TrackRole.Voice : TrackRole.Plain);
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(IsVoice));
        OnPropertyChanged(nameof(IsDucked));
    }

    private TrackState TrackOf() => _owner.TrackOf(_id);

    private static string Db(double value) => value.ToString("+0;−0;0", CultureInfo.CurrentCulture) + " " + Strings.MontageDecibels;
}
