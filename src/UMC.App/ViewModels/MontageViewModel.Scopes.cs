// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Resources;
using UMC.Core.Media;

namespace UMC.App.ViewModels;

/// <summary>Что открыто в левой панели: как в Kdenlive — «Проект» и «Эффекты».</summary>
public enum LeftPane
{
    Files,
    Effects,
}

/// <summary>Левая панель: список файлов или графики того кадра, что сейчас в плеере.</summary>
public sealed partial class MontageViewModel
{
    // Глазами разницу между кадрами не поймать, а считать сотни раз в секунду незачем.
    private static readonly TimeSpan ScopeDelay = TimeSpan.FromMilliseconds(120);

    private readonly Stopwatch _sinceScope = Stopwatch.StartNew();

    // Разбор кадра отложен: ждём, пока пройдёт срок, и считаем уже без спешки.
    private bool _isScopePending;

    /// <summary>Файлы или графики открыты слева.</summary>
    public Picker LeftTab { get; private set; } = null!;

    /// <summary>«Вместе» или «По цветам»: как показывать яркость и гистограмму.</summary>
    public Picker ScopeMode { get; private set; } = null!;

    public bool IsFilesSeen => IsBinSeen && LeftTab.Value is LeftPane.Files;

    /// <summary>Слева открыт список эффектов: оттуда их тащат на кусок.</summary>
    public bool IsFxBrowserSeen => IsBinSeen && LeftTab.Value is LeftPane.Effects;

    /// <summary>Графики живут в «Информации» справа: слева их больше нет.</summary>
    public bool IsScopesSeen => false;

    public bool IsScopeByColour => ScopeMode.Value is true;

    /// <summary>Что сейчас на кадре; null, пока плеер ничего не показал.</summary>
    [ObservableProperty]
    public partial ColorScope? Scope { get; private set; }

    private void CreateScopes()
    {
        LeftTab = new Picker(
            [new(LeftPane.Files, Strings.MontageBin), new(LeftPane.Effects, Strings.MontageFxBrowser)],
            LeftPane.Files,
            _ =>
            {
                OnPropertyChanged(nameof(IsFilesSeen));
                OnPropertyChanged(nameof(IsFxBrowserSeen));
                OnPropertyChanged(nameof(IsScopesSeen));
                ReadScope(isForced: true);
            });
        ScopeMode = new Picker(
            [new(false, Strings.MontageScopeTogether), new(true, Strings.MontageScopeByColour)],
            false,
            _ => OnPropertyChanged(nameof(IsScopeByColour)));
        Player.FrameChanged += () => ReadScope(isForced: false);
    }

    /// <summary>Разобрать кадр ещё раз, когда пройдёт срок: без этого поздний кадр терялся.</summary>
    private void ScheduleScope()
    {
        if (_isScopePending)
        {
            return;
        }

        _isScopePending = true;
        Avalonia.Threading.DispatcherTimer.RunOnce(
            () =>
            {
                _isScopePending = false;
                ReadScope(isForced: false);
            },
            ScopeDelay);
    }

    /// <summary>Пересчитывает графики по кадру из плеера, но не чаще восьми раз в секунду.</summary>
    private void ReadScope(bool isForced)
    {
        // Графики нужны и в левой панели, и в «Информации».
        if (!IsInfoSeen)
        {
            return;
        }

        if (!isForced && _sinceScope.Elapsed < ScopeDelay)
        {
            // Кадр пришёл слишком скоро после прошлого разбора: повторим, когда срок пройдёт,
            // иначе на паузе графики так и остались бы от прежнего кадра.
            ScheduleScope();
            return;
        }

        _sinceScope.Restart();
        _isScopePending = false;
        Scope = Player.Frame is { } frame ? ColorScope.Read(frame.Pixels, frame.Width, frame.Height) : ColorScope.Empty;
    }
}
