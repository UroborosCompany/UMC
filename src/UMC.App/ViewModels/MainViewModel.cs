// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core;
using UMC.Core.Conversion;
using UMC.Core.Montages;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Главное окно: разделы, сообщения, диалоги, выход.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public MainViewModel(AppServices app, Action<AppTheme> applyTheme)
    {
        App = app;
        Queue = new QueueViewModel(app);
        Converter = new ConverterViewModel(app, Queue);
        Montage = new MontageViewModel(app, Queue);
        Settings = new SettingsViewModel(app, Converter, applyTheme);
        Subtitles = new SubtitlesViewModel(app, Queue);
        Update = new UpdateViewModel(app, () => app.Dialog is not null || Subtitles.IsChanged || Montage.HasClips || Queue.HasUnfinished || Converter.Files.Count > 0);
        Settings.Update = Update;
        Converter.TrackOpened += (media, track) =>
        {
            Section = Section.Subtitles;
            _ = Subtitles.OpenTrackAsync(media, track);
        };
        Subtitles.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SubtitlesViewModel.Title))
            {
                OnPropertyChanged(nameof(Title));
            }
        };
        Montage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MontageViewModel.ProjectName))
            {
                OnPropertyChanged(nameof(Title));
            }
        };
        app.Navigated += (section, tab) =>
        {
            Section = section;
            if (tab is { } wanted)
            {
                Settings.Open(wanted);
            }
        };
        Converter.Player.PropertyChanged += OnPlayerChanged;
        Montage.Player.PropertyChanged += OnPlayerChanged;
        Subtitles.Player.PropertyChanged += OnPlayerChanged;
        Queue.Ended += job =>
        {
            // На экране очереди результат видно и так.
            if (Section != Section.Queue)
            {
                app.Show(
                    Texts.Fill(job.IsFailed ? Strings.FailedToast : Strings.DoneToast, job.Name),
                    Strings.OpenQueue,
                    () => app.GoTo(Section.Queue));
            }
        };
    }

    public AppServices App { get; }
    public ConverterViewModel Converter { get; }
    public MontageViewModel Montage { get; }
    public QueueViewModel Queue { get; }
    public SettingsViewModel Settings { get; }
    public SubtitlesViewModel Subtitles { get; }
    public UpdateViewModel Update { get; }

    /// <summary>Плеер раздела, который сейчас открыт.</summary>
    public PlayerViewModel Player => IsSubtitles ? Subtitles.Player : IsMontage ? Montage.Player : Converter.Player;

    public bool IsFullScreen => Player.IsFullScreen;

    public string Title => (IsSubtitles ? Subtitles.Title : IsMontage ? Montage.ProjectName : null) is { } name ? $"{name} – {AppInfo.Name}" : AppInfo.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConverter), nameof(IsMontage), nameof(IsQueue), nameof(IsSubtitles), nameof(IsSettings), nameof(Title), nameof(Player))]
    public partial Section Section { get; set; }

    public bool IsConverter => Section == Section.Converter;
    public bool IsMontage => Section == Section.Montage;
    public bool IsQueue => Section == Section.Queue;
    public bool IsSubtitles => Section == Section.Subtitles;
    public bool IsSettings => Section == Section.Settings;

    partial void OnSectionChanged(Section value)
    {
        // Видео не должно играть за экраном и держать файл.
        if (value == Section.Subtitles)
        {
            Subtitles.RefreshRules();
        }
        else
        {
            Subtitles.Player.Release();
        }

        if (value != Section.Converter)
        {
            Converter.Player.Release();
        }

        if (value != Section.Montage)
        {
            Montage.Player.Release();
        }

        Player.RefreshVolume();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.IsFullScreen))
        {
            OnPropertyChanged(nameof(IsFullScreen));
        }
    }

    /// <summary>
    /// Раскладывает брошенные в окно файлы: субтитры — в редактор, остальное — в конвертер или в монтаж, если он открыт.
    /// Одно видео, брошенное на редактор, откроется в его плеере.
    /// </summary>
    /// <param name="place">Дорожка монтажа и секунда, если бросили прямо на неё.</param>
    public async Task DropAsync(IReadOnlyList<string> paths, (int Row, double At)? place = null)
    {
        if (IsSubtitles && paths.Count == 1 && ConverterViewModel.MediaExtensions.Contains(Path.GetExtension(paths[0])))
        {
            await Subtitles.OpenVideoAsync(paths[0]);
            return;
        }

        if (paths.FirstOrDefault(p => Path.GetExtension(p).Equals(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) is { } project)
        {
            Section = Section.Montage;
            await Montage.OpenProjectAsync(project);
            return;
        }

        var subtitles = paths.All(p => File.Exists(p) && IsSubtitleFile(p));
        Section = subtitles ? Section.Subtitles : IsMontage ? Section.Montage : Section.Converter;
        await (subtitles switch
        {
            false when IsMontage && place is { } at => Montage.PutFilesAsync(paths, at.Row, at.At),
            false when IsMontage => Montage.AddAsync(paths),
            false => Converter.AddAsync(paths),
            true when paths.Count == 1 => Subtitles.OpenAsync(paths[0]),
            true => Subtitles.ConvertAsync(paths),
        });

        // У видео DV то же расширение, что и у редких субтитров.
        static bool IsSubtitleFile(string path) =>
            Path.GetExtension(path) is var extension && SubtitleKind.Extensions.Contains(extension) &&
            !ConverterViewModel.MediaExtensions.Contains(extension);
    }

    [RelayCommand]
    private void Go(Section section) => Section = section;

    /// <summary>Проверяет видеокарты и предупреждает, если FFmpeg потерялся.</summary>
    public async Task StartAsync()
    {
        var checking = App.CheckCardsAsync();
        if (!App.HasFfmpeg)
        {
            await App.AskAsync(new DialogViewModel(Strings.FfmpegMissingTitle) { Message = Strings.FfmpegMissing }
                .With("ok", Strings.Close, isPrimary: true));
        }

        await Montage.RestoreAsync();
        await checking;
    }

    /// <summary>Спрашивает о несохранённых субтитрах, о монтаже и о работающей очереди, затем останавливает её.</summary>
    /// <returns>false, если пользователь передумал закрывать программу.</returns>
    public async Task<bool> LeaveAsync()
    {
        if (!await AskToLeaveAsync())
        {
            Update.Stay();
            return false;
        }

        if (!Update.Leave())
        {
            return false;
        }

        await App.Queue.ShutDownAsync();
        return true;
    }

    private async Task<bool> AskToLeaveAsync()
    {
        if (Subtitles.IsChanged)
        {
            Section = Section.Subtitles;
            if (!await Subtitles.KeepChangesAsync())
            {
                return false;
            }
        }

        if (Montage.IsChanged)
        {
            Section = Section.Montage;
            if (!await Montage.KeepChangesAsync())
            {
                return false;
            }
        }

        if (App.Queue.Items.Any(i => i.State == QueueItemState.Running))
        {
            var answer = await App.AskAsync(new DialogViewModel(Strings.ExitTitle) { Message = Strings.ExitText }
                .With("cancel", Strings.Cancel).With("ok", Strings.ExitOk, isPrimary: true));
            if (answer != "ok")
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        // Громкость и размеры панелей меняются часто, поэтому записываются один раз.
        App.SaveSettings();
        Converter.Dispose();
        Montage.Dispose();
        Subtitles.Dispose();
        Queue.Dispose();
    }
}
