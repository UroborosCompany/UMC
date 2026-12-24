// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core;
using UMC.Core.Updates;

namespace UMC.App.ViewModels;

public enum UpdateStage
{
    /// <summary>Ещё не проверяли.</summary>
    Unknown,
    Checking,
    Latest,
    Found,
    Loading,

    /// <summary>Скачано, можно ставить.</summary>
    Ready,

    /// <summary>Не удалось проверить.</summary>
    NotChecked,

    /// <summary>Новая версия есть, но скачать или запустить её не удалось.</summary>
    Failed,
}

/// <summary>Обновление программы: проверка, загрузка, установка. Полоса вверху окна и строка в «О программе».</summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly Func<bool> _isBusy;
    private Update? _update;
    private string? _prepared;
    private long _loaded;

    /// <param name="isBusy">У пользователя есть незаконченная работа: закрывать программу без вопроса нельзя.</param>
    public UpdateViewModel(AppServices app, Func<bool> isBusy)
    {
        _app = app;
        _isBusy = isBusy;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(IsLoading), nameof(IsShown), nameof(ActionText))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(ActCommand))]
    public partial UpdateStage Stage { get; private set; }

    /// <summary>Пользователь отложил обновление до следующего запуска.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial bool IsPostponed { get; private set; }

    /// <summary>Программа закрывается, чтобы обновиться.</summary>
    public bool IsRestarting { get; private set; }

    public bool IsLoading => Stage == UpdateStage.Loading;

    /// <summary>Нужна полоса вверху окна.</summary>
    public bool IsShown => !IsPostponed && Stage is UpdateStage.Found or UpdateStage.Loading or UpdateStage.Ready or UpdateStage.Failed;

    public double Percent => _update is { Size: > 0 } update ? 100.0 * _loaded / update.Size : 0;

    public string Text => Stage switch
    {
        UpdateStage.Checking => Strings.UpdateChecking,
        UpdateStage.Latest => Strings.UpdateLatest,
        UpdateStage.Found => Texts.Fill(Strings.UpdateFound, _update!.Version),
        UpdateStage.Loading => Texts.Fill(Strings.UpdateLoading, _update!.Version, Texts.Size(_loaded), Texts.Size(_update.Size)),
        UpdateStage.Ready => Texts.Fill(Strings.UpdateReady, _update!.Version),
        UpdateStage.NotChecked or UpdateStage.Failed => Problem,
        _ => "",
    };

    /// <summary>Что делает главная кнопка полосы.</summary>
    public string ActionText => Stage switch
    {
        UpdateStage.Ready => Strings.UpdateRestart,
        UpdateStage.Failed => Strings.UpdateAgain,
        _ => _app.Program.Kind == CopyKind.Development ? Strings.UpdateOpenPage : Strings.UpdateNow,
    };

    private string Problem { get; set; } = "";

    private bool CanCheck => Stage is not (UpdateStage.Checking or UpdateStage.Loading or UpdateStage.Ready);

    private bool CanAct => Stage is UpdateStage.Found or UpdateStage.Ready or UpdateStage.Failed;

    /// <summary>Пора закрыть окно: дальше работает установщик.</summary>
    public event Action? RestartWanted;

    /// <summary>Уборка и проверка при запуске. Если связи нет, пользователя не беспокоим.</summary>
    public async Task StartAsync()
    {
        await _app.Program.CleanAsync();
        if (_app.Settings.CheckForUpdates && _app.Program.Kind != CopyKind.Development && Stage == UpdateStage.Unknown)
        {
            await CheckAsync();
            if (Stage == UpdateStage.NotChecked)
            {
                Stage = UpdateStage.Unknown;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        Stage = UpdateStage.Checking;
        try
        {
            _ = AppVersion.TryParse(AppInfo.Version, out var current);
            _update = await _app.Updates.FindAsync(current!, _app.Program.Kind == CopyKind.Portable);
            IsPostponed = false;
            Stage = _update is null ? UpdateStage.Latest : UpdateStage.Found;
        }
        catch (Exception e) when (IsExpected(e))
        {
            Fail(UpdateStage.NotChecked, Explain(e));
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ActAsync(CancellationToken cancellationToken)
    {
        if (_app.Program.Kind == CopyKind.Development)
        {
            OpenNotes();
        }
        else if (_prepared is not null)
        {
            Restart();
        }
        else if (await LoadAsync(cancellationToken) && !_isBusy())
        {
            Restart();
        }
    }

    /// <summary>Останавливает загрузку.</summary>
    [RelayCommand]
    private void Cancel() => ActCommand.Cancel();

    [RelayCommand]
    private void Postpone() => IsPostponed = true;

    [RelayCommand]
    private void OpenNotes() => SystemActions.Open(_update!.Page);

    /// <summary>Окно закрывается. Если это ради обновления, запускает его.</summary>
    /// <returns>false, если запустить не удалось: тогда программа остаётся открытой.</returns>
    public bool Leave()
    {
        if (!IsRestarting)
        {
            return true;
        }

        try
        {
            _app.Program.StartUpdate(_prepared!);
            return true;
        }
        catch (Exception e) when (IsExpected(e))
        {
            IsRestarting = false;
            _prepared = null;
            Fail(UpdateStage.Failed, Texts.Fill(Strings.UpdateNotStarted, e.Message));
            return false;
        }
    }

    /// <summary>Пользователь передумал закрывать программу.</summary>
    public void Stay() => IsRestarting = false;

    private void Restart()
    {
        IsRestarting = true;
        RestartWanted?.Invoke();
    }

    private async Task<bool> LoadAsync(CancellationToken cancellationToken)
    {
        _loaded = 0;
        Stage = UpdateStage.Loading;
        try
        {
            // Progress возвращает вызовы в поток окна. Чаще сотни раз за файл обновлять полосу незачем.
            var update = _update!;
            var shown = 0L;
            IProgress<long> progress = new Progress<long>(done =>
            {
                if (IsLoading)
                {
                    _loaded = done;
                    OnPropertyChanged(nameof(Percent));
                    OnPropertyChanged(nameof(Text));
                }
            });
            var file = await _app.Updates.DownloadAsync(update, _app.Program.UpdateFolder, done =>
            {
                if (done - shown >= update.Size / 100 || done == update.Size)
                {
                    shown = done;
                    progress.Report(done);
                }
            }, cancellationToken);
            _prepared = await Task.Run(() => _app.Program.Prepare(file), CancellationToken.None);
            Stage = UpdateStage.Ready;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Stage = UpdateStage.Found;
        }
        catch (Exception e) when (IsExpected(e))
        {
            Fail(UpdateStage.Failed, Explain(e));
        }

        return false;
    }

    private void Fail(UpdateStage stage, string problem)
    {
        Problem = problem;
        Stage = stage;
        OnPropertyChanged(nameof(Text));
    }

    private static bool IsExpected(Exception error) =>
        error is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or DamagedUpdateException
            or InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception;

    private static string Explain(Exception error) => error switch
    {
        // Закрытый репозиторий для программы выглядит так же, как удалённый.
        System.Net.Http.HttpRequestException { StatusCode: HttpStatusCode.NotFound } => Strings.UpdateNoAccess,
        System.Net.Http.HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => Strings.UpdateLimit,
        System.Net.Http.HttpRequestException or OperationCanceledException or System.Net.Http.HttpIOException => Strings.UpdateNoLink,
        System.Text.Json.JsonException or DamagedUpdateException or InvalidDataException => Strings.UpdateDamaged,
        _ when FileErrors.IsDiskFull(error) => Strings.UpdateDiskFull,
        _ => Texts.Fill(Strings.UpdateNotSaved, error.Message),
    };
}
