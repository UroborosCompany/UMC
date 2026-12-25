// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UMC.App.Services;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class MainWindow : Window
{
    private bool _isLeaving;
    private bool _canClose;
    private WindowState _stateBefore;

    public MainWindow()
    {
        InitializeComponent();
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();

        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) => MarkDrop(false));
        DragDrop.AddDropHandler(this, OnDrop);
        AddHandler(KeyDownEvent, OnPlayerKey, RoutingStrategies.Tunnel);
        FullScreen.PointerPressed += (_, e) =>
        {
            if (Model is { Player: var player })
            {
                (e.ClickCount == 2 ? player.ToggleFullScreenCommand : player.PlayCommand).Execute(null);
            }
        };
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model)
        {
            return;
        }

        model.App.Storage = StorageProvider;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Section) && model.IsSubtitles)
            {
                Editor.FocusLines();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsFullScreen))
            {
                ShowFullScreen(model.IsFullScreen);
            }
        };
        model.Update.RestartWanted += Close;
        model.Queue.AllEnded += () =>
        {
            if (!IsActive && TryGetPlatformHandle() is { } window)
            {
                SystemActions.Flash(window.Handle);
            }
        };
    }

    /// <summary>Сначала останавливаем очередь: иначе остались бы ffmpeg и недописанные файлы.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_canClose || Model is not { } model)
        {
            return;
        }

        e.Cancel = true;
        if (_isLeaving)
        {
            return;
        }

        _isLeaving = true;
        _canClose = await model.LeaveAsync();
        _isLeaving = false;
        if (_canClose)
        {
            model.Dispose();
            Close();
        }
    }

    /// <summary>Сочетания клавиш редактора субтитров и монтажа работают, где бы ни был фокус.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Model is not { App.Dialog: null } model)
        {
            return;
        }

        var command = model.IsSubtitles ? SubtitlesKey(model.Subtitles, e)
            : model.IsMontage ? MontageKey(model.Montage, e)
            : null;
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }
    }

    private static ICommand? MontageKey(MontageViewModel montage, KeyEventArgs e) => (e.KeyModifiers, e.Key) switch
    {
        (KeyModifiers.Control, Key.O) => montage.IsExtended ? montage.OpenProjectCommand : montage.AddFilesCommand,
        (KeyModifiers.Control, Key.N) when montage.IsExtended => montage.NewProjectCommand,
        (KeyModifiers.Control, Key.S) => montage.SaveProjectCommand,
        (KeyModifiers.Control | KeyModifiers.Shift, Key.S) => montage.SaveProjectAsCommand,
        (KeyModifiers.Control, Key.D) => montage.DuplicateCommand,
        // Эффекты одного куска можно повторить на другом.
        (KeyModifiers.Control | KeyModifiers.Alt, Key.C) => montage.CopyEffectsCommand,
        (KeyModifiers.Control | KeyModifiers.Alt, Key.V) => montage.PasteEffectsCommand,
        // Стрелки с управляющей клавишей переводят по меткам, но не мешают править текст.
        (KeyModifiers.Control, Key.Left) when e.Source is not TextBox => montage.PrevMarkCommand,
        (KeyModifiers.Control, Key.Right) when e.Source is not TextBox => montage.NextMarkCommand,
        (KeyModifiers.Control, Key.Z) => montage.UndoCommand,
        (KeyModifiers.Control, Key.Y) or (KeyModifiers.Control | KeyModifiers.Shift, Key.Z) => montage.RedoCommand,
        // Буквы нужны и для набора надписи.
        (KeyModifiers.None or KeyModifiers.Shift, _) when e.Source is TextBox => null,
        (KeyModifiers.Shift, Key.Delete) => montage.DeleteAndCloseCommand,
        (KeyModifiers.None, Key.M) when montage.IsExtended => montage.ToggleMarkCommand,
        (KeyModifiers.None, Key.T) when montage.IsExtended => montage.AddTextCommand,
        (KeyModifiers.None, Key.N) when montage.IsExtended => montage.ToggleMagnetCommand,
        (KeyModifiers.None, Key.R) when montage.IsExtended => montage.ToggleRippleCommand,
        (KeyModifiers.None, Key.S) => montage.CutCommand,
        (KeyModifiers.None, Key.I) => montage.StartHereCommand,
        (KeyModifiers.None, Key.O) => montage.EndHereCommand,
        (KeyModifiers.None, Key.Delete) => montage.DeleteCommand,
        (KeyModifiers.None, Key.Left) => montage.StepBackCommand,
        (KeyModifiers.None, Key.Right) => montage.StepForwardCommand,
        _ => null,
    };

    private static ICommand? SubtitlesKey(SubtitlesViewModel subtitles, KeyEventArgs e) => (e.KeyModifiers, e.Key) switch
    {
        (KeyModifiers.Control, Key.N) => subtitles.NewCommand,
        (KeyModifiers.Control, Key.O) => subtitles.OpenCommand,
        (KeyModifiers.Control, Key.S) => subtitles.SaveCommand,
        (KeyModifiers.Control | KeyModifiers.Shift, Key.S) => subtitles.SaveAsCommand,
        (KeyModifiers.Control, Key.Z) => subtitles.UndoCommand,
        (KeyModifiers.Control, Key.Y) or (KeyModifiers.Control | KeyModifiers.Shift, Key.Z) => subtitles.RedoCommand,
        (KeyModifiers.Control, Key.F) => subtitles.FindCommand,
        (KeyModifiers.Control | KeyModifiers.Shift, Key.F) => subtitles.FixCommand,
        (KeyModifiers.Control, Key.H) => subtitles.ReplaceCommand,
        (KeyModifiers.Control, Key.I) => subtitles.ItalicCommand,
        (KeyModifiers.None, Key.Insert) when e.Source is not TextBox => subtitles.AddLineCommand,
        (KeyModifiers.None, Key.Delete) when e.Source is not TextBox => subtitles.DeleteLineCommand,
        (KeyModifiers.None, Key.Escape) when subtitles.Wave.Range is not null => subtitles.ClearRangeCommand,
        (KeyModifiers.None, Key.F1) => subtitles.ShowKeysCommand,
        (KeyModifiers.None, Key.F2) => subtitles.ToggleTextCommand,
        _ => null,
    };

    /// <summary>
    /// Клавиши плеера важнее того, что под фокусом: пробел не должен снова нажимать кнопку, а F10 — открывать меню.
    /// </summary>
    private void OnPlayerKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { App.Dialog: null, Player: var player } model || !(model.IsSubtitles || model.IsConverter || model.IsMontage))
        {
            return;
        }

        // В конвертере пробел ещё и нажимает кнопки, и отмечает дорожки. В монтаже после щелчка по кнопке он снова включает видео.
        var isPlayerSpace = player.IsFullScreen || (e.Source is not (TextBox or ComboBox or ComboBoxItem or MenuItem or CheckBox)
            && (!model.IsConverter || e.Source is not Button));
        var subtitles = model.IsSubtitles ? model.Subtitles : null;
        ICommand? command = (e.KeyModifiers, e.Key) switch
        {
            (KeyModifiers.None, Key.Escape) when player.IsFullScreen => player.ToggleFullScreenCommand,
            (KeyModifiers.Alt, Key.Enter) => player.ToggleFullScreenCommand,
            (KeyModifiers.None, Key.Space) when isPlayerSpace && (model.IsSubtitles || player.HasMedia) => player.PlayCommand,
            (KeyModifiers.None, Key.F8) => subtitles?.SetStartAndShiftCommand,
            (KeyModifiers.None, Key.F9) => subtitles?.SetStartCommand,
            (KeyModifiers.None, Key.F10) => subtitles?.SetEndCommand,
            _ => null,
        };
        if (command is not null)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }

            e.Handled = true;
        }
        else if (player.IsFullScreen)
        {
            // Окна не видно, поэтому и менять в нём ничего нельзя.
            if (e.Key is Key.Left or Key.Right)
            {
                player.Seek(player.Position + (e.Key == Key.Left ? -5 : 5));
            }

            e.Handled = true;
        }
    }

    private void ShowFullScreen(bool isOn)
    {
        if (isOn)
        {
            _stateBefore = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else if (WindowState == WindowState.FullScreen)
        {
            WindowState = _stateBefore;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.Contains(DataFormat.File) && Model?.App.Dialog is null;
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        MarkDrop(hasFiles);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        MarkDrop(false);
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths is { Count: > 0 } && Model is { App.Dialog: null } model)
        {
            await model.DropAsync(paths, model.IsMontage ? MontagePanel.PlaceAt(e) : null);
        }
    }

    private void MarkDrop(bool isOver) => Classes.Set("drag", isOver);
}
