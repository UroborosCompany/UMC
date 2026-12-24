// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Файл проекта, запасная копия на случай сбоя, лёгкие копии видео.</summary>
public sealed partial class MontageViewModel
{
    private static readonly TimeSpan BackupEvery = TimeSpan.FromSeconds(15);

    private readonly DispatcherTimer _backupTimer = new(DispatcherPriority.Background) { Interval = BackupEvery };
    private readonly HashSet<string> _notLight = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _closing = new();
    private LightCopies _light = null!;
    private FileStream? _backupLock;
    private string? _project;
    private Content? _saved;
    private Content? _backedUp;
    private bool _isRestored;
    private bool _isStale;
    private bool _isMakingLight;

    /// <summary>То, что сохраняется в проект. Правки создают новый ролик, поэтому сравнить достаточно ссылки.</summary>
    private sealed record Content(Montage Montage, MontageSettings Settings, bool IsSeparate, object? Lines, object? Shape)
    {
        public bool Equals(Content? other) => other is not null && ReferenceEquals(Montage, other.Montage)
            && (Settings, IsSeparate, Lines, Shape).Equals((other.Settings, other.IsSeparate, other.Lines, other.Shape));

        public override int GetHashCode() => HashCode.Combine(Settings, IsSeparate, Lines, Shape);
    }

    /// <summary>Имя проекта для заголовка окна; null, пока он не сохранён.</summary>
    public string? ProjectName => _project is { } path ? Path.GetFileName(path) : null;

    /// <summary>Есть что потерять. Простую обрезку, уже отправленную в очередь, сохранять незачем.</summary>
    public bool IsChanged => HasClips && Now != _saved && (_project is not null || _isRestored || (_undo.Count > 1 && (!_isQueued || IsExtended)));

    /// <summary>Качество просмотра.</summary>
    public Picker View { get; private set; } = null!;

    /// <summary>Делать лёгкие копии видео больше Full HD.</summary>
    public bool UsesLight
    {
        get => _app.Settings.MontageLight;
        set
        {
            _app.Settings.MontageLight = value;
            _isStale = _montage.Sources.Any(LightCopies.IsHeavy);
            OnPropertyChanged();
            Refresh();
        }
    }

    /// <summary>Какая копия сейчас готовится; пусто, если никакая.</summary>
    [ObservableProperty]
    public partial string LightText { get; private set; } = "";

    private Content Now => new(_montage, _settings, Result.Value is true, Lines.Value, Shape.Value);

    private string BackupPath => Path.Combine(_app.Folder, "montage-backup" + ProjectFile.Extension);

    public async Task OpenProjectAsync(string path)
    {
        if (await KeepChangesAsync() && await LoadAsync(path) is { } project)
        {
            Take(project, path);
            _app.Show(Texts.Fill(Strings.MontageProjectOpened, ProjectName));
        }
    }

    /// <summary>Спрашивает о несохранённых изменениях.</summary>
    /// <returns>false, если пользователь передумал.</returns>
    public async Task<bool> KeepChangesAsync()
    {
        if (!IsChanged)
        {
            return true;
        }

        var message = ProjectName is { } name ? Texts.Fill(Strings.MontageUnsaved, name) : Strings.MontageUnsavedNew;
        var answer = await _app.AskAsync(new DialogViewModel(Strings.UnsavedTitle) { Message = message }
            .With("cancel", Strings.Cancel).With("no", Strings.DoNotSave).With("save", Strings.Save, isPrimary: true));
        return answer == "no" || (answer == "save" && await SaveAsync(chooseName: false));
    }

    /// <summary>После сбоя предлагает вернуть монтаж, который не успели сохранить.</summary>
    public async Task RestoreAsync()
    {
        if (_backupLock is null || !File.Exists(BackupPath))
        {
            return;
        }

        var name = Strings.MontageUnsavedNew.TrimEnd('.');
        try
        {
            // Читаем только имя: сами видео понадобятся, если пользователь согласится.
            var (seen, _) = await ProjectFile.LoadAsync(BackupPath, paths => Task.FromResult<IReadOnlyList<MediaInfo?>>([.. paths.Select(_ => (MediaInfo?)null)]));
            name = seen.Owner is { } owner ? Path.GetFileName(owner) : name;
        }
        catch (Exception e) when (e is ProjectException or IOException or UnauthorizedAccessException)
        {
            // Копия не дописалась: возвращать нечего.
            DeleteBackup();
            return;
        }

        var time = File.GetLastWriteTime(BackupPath).ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        var answer = await _app.AskAsync(new DialogViewModel(Strings.MontageBackupTitle) { Message = Texts.Fill(Strings.MontageBackup, time, name) }
            .With("no", Strings.MontageBackupNo).With("yes", Strings.MontageBackupYes, isPrimary: true));
        if (answer == "no")
        {
            DeleteBackup();
        }
        else if (answer == "yes" && await LoadAsync(BackupPath) is { } project)
        {
            Take(project, project.Owner);
            (_saved, _isRestored) = (null, true);
            OnPropertyChanged(nameof(ProjectName));
            _app.GoTo(Section.Montage);
        }
    }

    [RelayCommand]
    private async Task NewProject()
    {
        if (await KeepChangesAsync())
        {
            Take(new MontageProject(Montage.Empty, new MontageSettings()) { IsExtended = IsExtended }, null);
        }
    }

    [RelayCommand]
    private async Task OpenProject()
    {
        if (await _app.PickFilesAsync(Strings.MontageProjectOpen.TrimEnd('…'), Strings.MontageProjectKind, [ProjectFile.Extension], several: false) is { Count: > 0 } paths)
        {
            await OpenProjectAsync(paths[0]);
        }
    }

    [RelayCommand(CanExecute = nameof(HasClips))]
    private Task SaveProject() => SaveAsync(chooseName: false);

    [RelayCommand(CanExecute = nameof(HasClips))]
    private Task SaveProjectAs() => SaveAsync(chooseName: true);

    private void CreateProject()
    {
        _light = new LightCopies(_app.Tools, Path.Combine(_app.Folder, "light"));
        _ = Task.Run(() => _light.Clean());
        View = new Picker(
            [new(null, Strings.MontageViewAuto), new(1080, "1080p"), new(720, "720p"), new(540, "540p"), new(360, "360p")],
            _app.Settings.MontageViewLines,
            v =>
            {
                _app.Settings.MontageViewLines = (int?)v;
                Refresh();
            });
        try
        {
            // Вторая запущенная программа не должна принять живую копию первой за следы сбоя.
            Directory.CreateDirectory(_app.Folder);
            _backupLock = new FileStream(Path.Combine(_app.Folder, "montage.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            _backupTimer.Tick += (_, _) => _ = BackUpAsync();
            _backupTimer.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Копию ведёт другая программа, или папка закрыта для записи.
        }
    }

    /// <summary>Программа закрывается как положено, запасная копия больше не нужна.</summary>
    private void CloseProject()
    {
        _backupTimer.Stop();
        _closing.Cancel();
        if (_backupLock is not null)
        {
            DeleteBackup();
            _backupLock.Dispose();
        }
    }

    private int? ViewLines(Montage montage) => (int?)View.Value ?? (montage.IsLayered ? 720 : null);

    private MontageProject Pack(string? owner) => new(_montage, _settings)
    {
        Files = [.. _bin], IsExtended = IsExtended, IsSeparate = Result.Value is true, Lines = (int?)Lines.Value, Shape = (double?)Shape.Value,
        Position = Player.Position, Owner = owner,
    };

    /// <summary>Показывает проект вместо того, что было.</summary>
    private void Take(MontageProject project, string? path)
    {
        _undo.Clear();
        _redo.Clear();
        _bin.Clear();
        _bin.AddRange(project.Files);
        (_item, _mark, _lastChange, _isQueued, _isRestored) = (null, null, null, false, false);
        (_montage, _settings, Selected, _project) = (project.Montage, project.Settings, 0, path);
        _app.Settings.MontageExtended = project.IsExtended;
        Result.Show(project.IsSeparate);
        Lines.Show(project.Lines);
        Shape.Show(project.Shape);
        FrameRate.Show(_settings.FrameRate);
        Audio.Show(_settings.Audio);
        Subtitles.Show(_settings.KeepSubtitles);
        Timeline.ZoomAt(0, 0);
        ShowMode();
        Refresh(_ => project.Position);
        // Показ мог поправить настройки, это ещё не правка пользователя.
        _saved = Now;
        DeleteBackup();
        OnPropertyChanged(nameof(ProjectName));
    }

    /// <returns>null, если проект не открылся или пользователь передумал.</returns>
    private async Task<MontageProject?> LoadAsync(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            var (project, lost) = await ProjectFile.LoadAsync(
                path,
                ReadAsync,
                missing => Dispatcher.UIThread.InvokeAsync(() => FindLostAsync(missing)));
            if (lost.Count > 0)
            {
                _app.Show(Texts.Fill(Strings.MontageLostDone, Texts.Names([.. lost.Select(NameIn)])));
            }

            // Без главной дорожки показывать нечего.
            return project.Montage.Clips.Count > 0 ? project : project with { Montage = Montage.Empty };
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e) when (e is ProjectException or IOException or UnauthorizedAccessException)
        {
            var reason = e is ProjectException { Reason: var why } ? why == ProjectError.Newer ? Strings.MontageNewer : Strings.MontageDamaged : e.Message;
            await _app.AskAsync(new DialogViewModel(Texts.Fill(Strings.MontageOpenError, name)) { Message = reason }.With("ok", Strings.Close, isPrimary: true));
            return null;
        }

        async Task<IReadOnlyList<MediaInfo?>> ReadAsync(IReadOnlyList<string> paths)
        {
            List<MediaInfo?> media = [];
            await foreach (var (_, info) in _app.ReadFilesAsync(paths))
            {
                media.Add(info);
            }

            return media;
        }
    }

    /// <summary>Спрашивает, где теперь лежат пропавшие файлы, пока они не найдутся или пользователь не согласится без них.</summary>
    private async Task<IReadOnlyDictionary<string, string>> FindLostAsync(IReadOnlyList<string> missing)
    {
        Dictionary<string, string> found = [];
        while (missing.Where(m => !found.ContainsKey(m)).ToList() is { Count: > 0 } left)
        {
            var answer = await _app.AskAsync(new DialogViewModel(Strings.MontageLostTitle) { Message = Texts.Fill(Strings.MontageLost, Texts.Names([.. left.Select(NameIn)])) }
                .With("cancel", Strings.Cancel).With("skip", Strings.MontageLostSkip).With("folder", Strings.MontageLostFolder, isPrimary: true));
            if (answer == "skip")
            {
                break;
            }

            if (answer != "folder")
            {
                throw new OperationCanceledException();
            }

            if (await _app.PickFolderAsync(Strings.MontageLostTitle) is { } folder)
            {
                foreach (var (was, now) in await Task.Run(() => Search(folder, left)))
                {
                    found[was] = now;
                }
            }
        }

        return found;

        static List<(string Was, string Now)> Search(string folder, List<string> names)
        {
            var wanted = names.ToLookup(NameIn, StringComparer.OrdinalIgnoreCase);
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
            try
            {
                return [.. Directory.EnumerateFiles(folder, "*", options).SelectMany(f => wanted[Path.GetFileName(f)].Select(w => (w, f)))];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    // Проект мог прийти с другой системы, где папки пишутся иначе.
    private static string NameIn(string path) => path.Split('/', '\\')[^1];

    /// <returns>false, если файл не сохранён.</returns>
    private async Task<bool> SaveAsync(bool chooseName)
    {
        var path = _project;
        if (path is null || chooseName)
        {
            var near = Path.GetDirectoryName(path ?? _montage.Clips[0].Source.Path)!;
            var picked = await _app.Storage!.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.MontageProjectSaveAs.TrimEnd('…'),
                SuggestedFileName = Path.GetFileNameWithoutExtension(path ?? _montage.Clips[0].Source.Path),
                SuggestedStartLocation = await _app.Storage!.TryGetFolderFromPathAsync(near),
                DefaultExtension = ProjectFile.Extension,
                FileTypeChoices = [new FilePickerFileType(Strings.MontageProjectKind) { Patterns = ["*" + ProjectFile.Extension] }],
            });
            if (picked?.TryGetLocalPath() is not { } chosen)
            {
                return false;
            }

            path = chosen;
        }

        return await SaveToAsync(path);
    }

    /// <returns>false, если файл не сохранён.</returns>
    public async Task<bool> SaveToAsync(string path)
    {
        var saved = Now;
        try
        {
            await ProjectFile.SaveAsync(Pack(null), path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _app.AskAsync(new DialogViewModel(Strings.MontageProject) { Message = Texts.Fill(Strings.MontageSaveError, e.Message) }.With("ok", Strings.Close, isPrimary: true));
            return false;
        }

        (_project, _saved, _isRestored) = (path, saved, false);
        DeleteBackup();
        OnPropertyChanged(nameof(ProjectName));
        _app.Show(Texts.Fill(Strings.MontageProjectSaved, ProjectName));
        return true;
    }

    /// <summary>Сохраняет запасную копию, если с прошлого раза что-то изменилось.</summary>
    public async Task BackUpAsync()
    {
        if (_backupLock is null || _beforeDrag is not null || !IsChanged || Now is var now && now == _backedUp)
        {
            return;
        }

        _backedUp = now;
        try
        {
            await ProjectFile.SaveAsync(Pack(_project), BackupPath, _closing.Token);
            if (_closing.IsCancellationRequested || !IsChanged)
            {
                // Пока копия писалась, проект сохранили или закрыли.
                DeleteBackup();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Диск занят или полон: попробуем после следующей правки.
        }
    }

    private void DeleteBackup()
    {
        _backedUp = null;
        if (_backupLock is null)
        {
            return;
        }

        try
        {
            File.Delete(BackupPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Удалится в следующий раз.
        }
    }

    /// <summary>В фоне делает лёгкие копии видео больше Full HD, по одной.</summary>
    private void MakeLight()
    {
        if (!_isMakingLight && IsExtended && UsesLight && _montage.Sources.FirstOrDefault(m => LightCopies.IsHeavy(m) && !_notLight.Contains(m.Path) && _light.Find(m) is null) is { } media)
        {
            _isMakingLight = true;
            _ = MakeLightAsync(media);
        }
    }

    private async Task MakeLightAsync(MediaInfo media)
    {
        var isMade = false;
        try
        {
            Show(0);
            isMade = await _light.MakeAsync(media, new Progress<double>(Show), _closing.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            // Программа закрывается или FFmpeg пропал: плеер покажет исходное видео.
        }

        _isMakingLight = false;
        LightText = "";
        if (_closing.IsCancellationRequested)
        {
            return;
        }

        if (!isMade)
        {
            _notLight.Add(media.Path);
        }
        else if (_montage.Sources.Any(s => s.Path == media.Path))
        {
            _isStale = true;
        }

        Refresh();

        void Show(double share)
        {
            if (_isMakingLight)
            {
                LightText = Texts.Fill(Strings.MontageLightNow, Path.GetFileName(media.Path), (int)(share * 100));
            }
        }
    }
}
