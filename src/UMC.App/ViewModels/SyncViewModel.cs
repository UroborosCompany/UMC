// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Точка привязки в таблице. Время в видео можно поправить вручную, как в Aegisub.</summary>
public sealed partial class SyncRow : ObservableObject
{
    private readonly SyncPoint _point;

    public SyncRow(SyncPoint point, string text, PlayerViewModel player, Action changed, IRelayCommand remove)
    {
        _point = point;
        Text = text;
        Remove = remove;
        VideoTime = new TimeField(player, point.InVideo, changed);
    }

    public IRelayCommand Remove { get; }
    public string Text { get; }

    /// <summary>Начало строки в файле — оно не меняется, его и привязываем.</summary>
    public TimeSpan InSubtitles => _point.InSubtitles;

    /// <summary>Куда строка встаёт в видео: можно вписать руками.</summary>
    public TimeField VideoTime { get; }

    public TimeSpan InVideo => VideoTime.Value ?? _point.InVideo;

    public SyncPoint Point => new(InSubtitles, InVideo);

    public string Subtitles => Texts.TimeCode(InSubtitles);

    /// <summary>Сколько точка прибавляет к времени на своём участке.</summary>
    public string Shift => Texts.Signed(InVideo - InSubtitles);

    [ObservableProperty]
    public partial int Number { get; set; }
}

/// <summary>Синхронизация субтитров по точкам: строка встаёт туда, где её слышно.</summary>
public sealed partial class SyncViewModel : ObservableObject
{
    private readonly SubtitleContent _content;
    private readonly PlayerViewModel _player;
    private readonly Func<int> _selected;

    /// <param name="selected">Номер выбранной строки — её и привязываем к указателю.</param>
    /// <param name="editor">Редактор: из него берётся волна звука, по ней и привязывают.</param>
    public SyncViewModel(SubtitleContent content, PlayerViewModel player, Func<int> selected, SubtitlesViewModel editor)
    {
        _content = content;
        _player = player;
        _selected = selected;
        Editor = editor;
        Points.CollectionChanged += (_, _) => Refresh();
    }

    /// <summary>Редактор с волной: видно, где начинается речь.</summary>
    public SubtitlesViewModel Editor { get; }

    /// <summary>Точки по порядку, как их видит человек.</summary>
    public ObservableCollection<SyncRow> Points { get; } = [];

    public bool HasPoints => Points.Count > 0;

    /// <summary>Что получится: сдвиг или растяжение.</summary>
    public string Summary
    {
        get
        {
            if (Points.Count == 0)
            {
                return Strings.SyncEmpty;
            }

            var points = Chosen;
            var first = points[0];
            var shift = Texts.Signed(first.InVideo - first.InSubtitles);
            return SubtitleSync.Factor(points) is { } factor
                ? Texts.Fill(Strings.SyncSummary, points.Count, shift, FrameRateViewModel.Factor(factor))
                : Texts.Fill(Strings.SyncSummaryShift, points.Count, shift);
        }
    }

    /// <summary>Куда встанет выбранная строка.</summary>
    public string Preview
    {
        get
        {
            if (Points.Count == 0 || _selected() is var index && index < 0 || index >= _content.Lines.Count)
            {
                return " ";
            }

            var line = _content.Lines[index];
            return Texts.Fill(Strings.SyncPreview, index + 1, Texts.TimeCode(line.Start), Texts.TimeCode(SubtitleSync.Map(Chosen, line.Start)));
        }
    }

    /// <summary>Кнопка «Привязать» добавляет точку по выбранной строке и указателю плеера.</summary>
    public string BindText => _selected() is var index && index >= 0 && index < _content.Lines.Count
        ? Texts.Fill(Strings.SyncBindTo, index + 1, Texts.TimeCode(_player.Time))
        : Strings.SyncBindNone;

    public IReadOnlyList<SyncPoint> Chosen => [.. Points.Select(p => p.Point)];

    /// <summary>Строка ставится на то место, где сейчас указатель.</summary>
    [RelayCommand]
    private void Bind()
    {
        if (_selected() is var index && index < 0 || index >= _content.Lines.Count)
        {
            return;
        }

        var line = _content.Lines[index];
        var point = new SyncPoint(line.Start, _player.Time);
        // Вторая точка на том же времени субтитров ничего не добавит: правим ту, что есть.
        if (Points.FirstOrDefault(p => p.Point.InSubtitles == point.InSubtitles) is { } same)
        {
            Points[Points.IndexOf(same)] = Make(point, line);
        }
        else
        {
            Points.Add(Make(point, line));
        }

        Renumber();
    }

    /// <summary>Меняет порядок точек так, чтобы проверка проходила: по времени субтитров.</summary>
    [RelayCommand]
    private void SortPoints()
    {
        var sorted = Points.OrderBy(p => p.Point.InSubtitles).ToList();
        Points.Clear();
        foreach (var row in sorted)
        {
            Points.Add(row);
        }

        Renumber();
    }

    /// <summary>Что не так с точками; null — можно применять.</summary>
    public string? Check() => SubtitleSync.Check(Chosen) ?? (FactorIsNegative ? Strings.SyncBad : null);

    /// <summary>Время в видео должно расти: иначе строки поедут назад.</summary>
    private bool FactorIsNegative => SubtitleSync.Factor(Chosen) < 0;

    private SyncRow Make(SyncPoint point, SubtitleLine line)
    {
        SyncRow? row = null;
        row = new SyncRow(
            point,
            SubtitleEditing.Unbreak(line.PlainText),
            _player,
            Refresh,
            new RelayCommand(() =>
            {
                if (row is not null && Points.Remove(row))
                {
                    Renumber();
                }
            }));
        return row;
    }

    private void Renumber()
    {
        for (var i = 0; i < Points.Count; i++)
        {
            Points[i].Number = i + 1;
        }
    }

    private void Refresh()
    {
        Renumber();
        foreach (var name in (string[])
                 [
                     nameof(HasPoints), nameof(Summary), nameof(Preview), nameof(BindText),
                 ])
        {
            OnPropertyChanged(name);
        }
    }
}
