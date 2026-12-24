// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Controls;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core;
using UMC.Core.Conversion;
using UMC.Core.Updates;

namespace UMC.App.ViewModels;

public enum SettingsTab
{
    General,
    Cards,
    Subtitles,
    About,
}

/// <summary>Число с кнопками «меньше» и «больше».</summary>
public sealed partial class Stepper : ObservableObject
{
    private readonly double _step;
    private readonly double _minimum;
    private readonly double _maximum;
    private readonly Func<double, string> _format;
    private readonly Action<double> _changed;
    private double _value;

    public Stepper(double value, double minimum, double maximum, double step, Func<double, string> format, Action<double> changed)
    {
        (_step, _minimum, _maximum, _format, _changed) = (step, minimum, maximum, format, changed);
        _value = Math.Clamp(value, minimum, maximum);
    }

    public string Text => _format(_value);

    private bool CanGoDown => _value > _minimum + 0.001;

    private bool CanGoUp => _value < _maximum - 0.001;

    [RelayCommand(CanExecute = nameof(CanGoDown))]
    private void Less() => Change(-_step);

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void More() => Change(_step);

    private void Change(double by)
    {
        _value = Math.Round(Math.Clamp(_value + by, _minimum, _maximum), 2);
        OnPropertyChanged(nameof(Text));
        LessCommand.NotifyCanExecuteChanged();
        MoreCommand.NotifyCanExecuteChanged();
        _changed(_value);
    }
}

/// <summary>Видеокарта или процессор на вкладке «Видеокарты».</summary>
public sealed partial class DeviceViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly DeviceSettings _settings;

    public DeviceViewModel(VideoDevice device, AppServices app)
    {
        Device = device;
        _app = app;
        _settings = app.Settings.For(device);
        Jobs = new Stepper(_settings.Jobs, 1, IsCpu ? 4 : 3, 1, v => v.ToString(CultureInfo.CurrentCulture), v =>
        {
            _settings.Jobs = (int)v;
            _app.OnDevicesChanged();
        });
        Update();
    }

    public VideoDevice Device { get; }
    public bool IsCpu => Device == VideoDevice.Cpu;
    public bool IsCard => !IsCpu;
    public IconKind Icon => FileViewModel.DeviceIcon(Device);
    public Stepper Jobs { get; }
    public string UseText => Texts.Fill(Strings.UseCard, Texts.Name(Device));

    public string Note => Device switch
    {
        VideoDevice.Nvidia => Texts.Fill(Strings.HardwareEncoding, "NVENC"),
        VideoDevice.Amd => Texts.Fill(Strings.HardwareEncoding, "AMF"),
        VideoDevice.Intel => Texts.Fill(Strings.HardwareEncoding, "Quick Sync"),
        _ => Strings.ProcessorNote,
    };

    public bool IsOn
    {
        get => IsWorking && (IsCpu || _settings.IsOn);
        set
        {
            if (value != IsOn && IsWorking)
            {
                _settings.IsOn = value;
                _app.OnDevicesChanged();
            }
        }
    }

    /// <summary>Прошла проверку пробным кадром.</summary>
    [ObservableProperty]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    /// <summary>Работает и включена: ставим галочку.</summary>
    [ObservableProperty]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string State { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> Codecs { get; private set; } = [];

    public void Update()
    {
        var name = IsCpu ? _app.Hardware.Processor : _app.Hardware.Cards.GetValueOrDefault(Device);
        Name = !IsCpu ? name ?? Texts.Name(Device)
            : name is null ? Strings.Processor
            : $"{Strings.Processor} {name}";
        IsWorking = _app.Found.IsPresent(Device);
        IsChecking = _app.IsChecking && IsCard;
        IsReady = !IsChecking && IsOn;
        Codecs = [.. Enum.GetValues<VideoCodec>().Where(c => c != VideoCodec.Gif && _app.Found.Supports(Device, c)).Select(Texts.Name)];
        State = IsCpu ? Strings.ProcessorReady
            : IsChecking ? Strings.CardChecking
            : !IsWorking ? (name is null ? Strings.CardMissing : Strings.CardFailed)
            : IsOn ? Strings.CardWorks
            : Strings.CardOff;
        OnPropertyChanged(nameof(IsOn));
    }
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly ConverterViewModel _converter;

    /// <param name="applyTheme">Меняет тему всей программы.</param>
    public SettingsViewModel(AppServices app, ConverterViewModel converter, Action<AppTheme> applyTheme)
    {
        _app = app;
        _converter = converter;
        var settings = app.Settings;

        Tab = new Picker(
            [
                new(SettingsTab.General, Strings.TabGeneral), new(SettingsTab.Cards, Strings.TabCards),
                new(SettingsTab.Subtitles, Strings.KindSubtitles), new(SettingsTab.About, Strings.TabAbout),
            ],
            SettingsTab.General,
            _ => ShowTab());
        Language = new Picker(
            [new("ru", "Русский"), new("en", "English")],
            settings.Culture().TwoLetterISOLanguageName,
            v =>
            {
                settings.Language = (string)v!;
                _app.SaveSettings();
                _app.Show(Strings.LanguageRestart);
            });
        Theme = new Picker(
            [new(AppTheme.Dark, Strings.ThemeDark), new(AppTheme.Light, Strings.ThemeLight), new(AppTheme.Auto, Strings.ThemeAuto)],
            settings.Theme,
            v =>
            {
                settings.Theme = (AppTheme)v!;
                _app.SaveSettings();
                applyTheme(settings.Theme);
            });
        IfExists = new Picker(
            [
                new(ExistingFile.Number, Strings.ExistsNumber), new(ExistingFile.Ask, Strings.ExistsAsk),
                new(ExistingFile.Replace, Strings.ExistsReplace),
            ],
            settings.IfExists,
            v => Save(() => settings.IfExists = (ExistingFile)v!));
        Notify = new Picker(
            [new(true, Strings.NotifyShow), new(false, Strings.NotifyHide)],
            settings.NotifyWhenFinished,
            v => Save(() => settings.NotifyWhenFinished = (bool)v!));

        Devices =
        [
            .. new[] { VideoDevice.Nvidia, VideoDevice.Amd, VideoDevice.Intel, VideoDevice.Cpu }.Select(d => new DeviceViewModel(d, app)),
        ];
        Preferred = new Picker(
            [
                new(null, Strings.PreferredFree), new(VideoDevice.Nvidia, "NVIDIA"), new(VideoDevice.Amd, "AMD"),
                new(VideoDevice.Intel, "Intel"),
            ],
            settings.PreferredCard,
            v =>
            {
                settings.PreferredCard = (VideoDevice?)v;
                _app.OnDevicesChanged();
            });
        IfCardFails = new Picker(
            [new(true, Strings.FallbackCpu), new(false, Strings.FallbackStop)],
            settings.FallBackToCpu,
            v =>
            {
                settings.FallBackToCpu = (bool)v!;
                _app.OnDevicesChanged();
            });

        ShortestLine = new Stepper(
            settings.ShortestLineSeconds, 0.5, 2, 0.1,
            v => Texts.Fill(Strings.Seconds, v.ToString("0.0", CultureInfo.CurrentCulture)),
            v => Save(() => settings.ShortestLineSeconds = v));
        CharsPerSecond = new Stepper(settings.CharsPerSecond, 12, 30, 1, Texts.Number, v => Save(() => settings.CharsPerSecond = (int)v));
        CharsPerLine = new Stepper(settings.CharsPerLine, 30, 60, 1, Texts.Number, v => Save(() => settings.CharsPerLine = (int)v));
        SaveEncoding = new Picker(
            [new("UTF-8", "UTF-8"), new(null, Strings.EncodingSource), new("windows-1251", "Windows-1251")],
            settings.SubtitleEncoding,
            v => Save(() => settings.SubtitleEncoding = (string?)v));

        _app.DevicesChanged += ShowDevices;
        _app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppServices.IsChecking))
            {
                ShowDevices();
                CheckAgainCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>Задаёт главное окно: обновление показывается и там.</summary>
    public UpdateViewModel? Update { get; internal set; }

    public bool CheckForUpdates
    {
        get => _app.Settings.CheckForUpdates;
        set => Save(() => _app.Settings.CheckForUpdates = value);
    }

    public Picker Tab { get; }
    public Picker Language { get; }
    public Picker Theme { get; }
    public Picker IfExists { get; }
    public Picker Notify { get; }
    public Picker Preferred { get; }
    public Picker IfCardFails { get; }
    public Picker SaveEncoding { get; }
    public Stepper ShortestLine { get; }
    public Stepper CharsPerSecond { get; }
    public Stepper CharsPerLine { get; }
    public IReadOnlyList<DeviceViewModel> Devices { get; }
    public ConverterViewModel Converter => _converter;

    public string FfmpegText => _app.HasFfmpeg ? Strings.FfmpegBuiltIn : Strings.FfmpegMissingTitle;
    public string VersionText { get; } = Texts.Fill(Strings.Version, AppInfo.Version);
    public string RepositoryText { get; } = UpdateSource.Repository["https://".Length..];

    public bool IsGeneralTab => Tab.Value is SettingsTab.General;
    public bool IsCardsTab => Tab.Value is SettingsTab.Cards;
    public bool IsSubtitlesTab => Tab.Value is SettingsTab.Subtitles;
    public bool IsAboutTab => Tab.Value is SettingsTab.About;

    public void Open(SettingsTab tab)
    {
        Tab.Show(tab);
        ShowTab();
    }

    private bool CanCheck => !_app.IsChecking;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAgain()
    {
        await _app.CheckCardsAsync();
        var working = Devices.Where(d => d.IsCard && d.IsWorking).Select(d => Texts.Name(d.Device)).ToList();
        _app.Show(working.Count == 0 ? Strings.CardsNone : Texts.Fill(Strings.CardsWork, string.Join(", ", working)));
    }

    [RelayCommand]
    private void OpenRepository() => SystemActions.Open(UpdateSource.Repository);

    [RelayCommand]
    private Task ShowAuthors() => ShowDocument(Strings.ThirdParty, "THIRD-PARTY-NOTICES.md");

    [RelayCommand]
    private Task ShowLicense() => ShowDocument(Strings.LicenseName, "LICENSE");

    private Task ShowDocument(string title, string resource)
    {
        using var reader = new StreamReader(typeof(SettingsViewModel).Assembly.GetManifestResourceStream(resource)!);
        return _app.AskAsync(new DialogViewModel(title) { Document = reader.ReadToEnd() }.With("ok", Strings.Close, isPrimary: true));
    }

    private void Save(Action change)
    {
        change();
        _app.SaveSettings();
    }

    private void ShowDevices()
    {
        var hadCards = Devices.Any(d => d.IsCard && d.IsOn);
        foreach (var device in Devices)
        {
            device.Update();
        }

        if (hadCards && Devices.All(d => d.IsCpu || !d.IsOn) && Devices.Any(d => d.IsCard && d.IsWorking))
        {
            _app.Show(Strings.AllCardsOff);
        }
    }

    private void ShowTab()
    {
        OnPropertyChanged(nameof(IsGeneralTab));
        OnPropertyChanged(nameof(IsCardsTab));
        OnPropertyChanged(nameof(IsSubtitlesTab));
        OnPropertyChanged(nameof(IsAboutTab));
    }
}
