// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Resources;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Что открыто в левой панели.</summary>
public enum LeftPane
{
    Files,
    Scopes,
}

/// <summary>Левая панель: список файлов или графики того кадра, что сейчас в плеере.</summary>
public sealed partial class MontageViewModel
{
    // Глазами разницу между кадрами не поймать, а считать сотни раз в секунду незачем.
    private static readonly TimeSpan ScopeDelay = TimeSpan.FromMilliseconds(120);

    private readonly Stopwatch _sinceScope = Stopwatch.StartNew();

    /// <summary>Файлы или графики открыты слева.</summary>
    public Picker LeftTab { get; private set; } = null!;

    /// <summary>«Вместе» или «По цветам»: как показывать яркость и гистограмму.</summary>
    public Picker ScopeMode { get; private set; } = null!;

    public bool IsFilesSeen => IsBinSeen && LeftTab.Value is LeftPane.Files;

    public bool IsScopesSeen => IsBinSeen && LeftTab.Value is LeftPane.Scopes;

    public bool IsScopeByColour => ScopeMode.Value is true;

    /// <summary>Что сейчас на кадре; null, пока плеер ничего не показал.</summary>
    [ObservableProperty]
    public partial ColorScope? Scope { get; private set; }

    private void CreateScopes()
    {
        LeftTab = new Picker(
            [new(LeftPane.Files, Strings.MontageFiles), new(LeftPane.Scopes, Strings.MontageScopes)],
            LeftPane.Files,
            _ =>
            {
                OnPropertyChanged(nameof(IsFilesSeen));
                OnPropertyChanged(nameof(IsScopesSeen));
                ReadScope(isForced: true);
            });
        ScopeMode = new Picker(
            [new(false, Strings.MontageScopeTogether), new(true, Strings.MontageScopeByColour)],
            false,
            _ => OnPropertyChanged(nameof(IsScopeByColour)));
        Player.FrameChanged += () => ReadScope(isForced: false);
    }

    /// <summary>Пересчитывает графики по кадру из плеера, но не чаще восьми раз в секунду.</summary>
    private void ReadScope(bool isForced)
    {
        // Графики нужны и в левой панели, и в «Информации».
        if (!(IsBinSeen && LeftTab.Value is LeftPane.Scopes) && !IsInfoSeen)
        {
            return;
        }

        if (!isForced && _sinceScope.Elapsed < ScopeDelay)
        {
            return;
        }

        _sinceScope.Restart();
        Scope = Player.Frame is { } frame ? ColorScope.Read(frame.Pixels, frame.Width, frame.Height) : ColorScope.Empty;
    }
}
