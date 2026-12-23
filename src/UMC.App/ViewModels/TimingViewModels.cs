// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Поле со временем в диалоге. Время можно взять у видео.</summary>
public sealed partial class TimeField : ObservableObject
{
    private readonly PlayerViewModel _player;
    private readonly Action _changed;

    public TimeField(PlayerViewModel player, TimeSpan value, Action changed)
    {
        _player = player;
        _changed = changed;
        Text = Texts.TimeCode(value);
    }

    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>null, если введено не время.</summary>
    public TimeSpan? Value => Texts.ParseTime(Text);

    public bool HasMedia => _player.HasMedia;

    [RelayCommand]
    private void UsePosition() => Text = Texts.TimeCode(_player.Time);

    [RelayCommand]
    private void UseLength() => Text = Texts.TimeCode(TimeSpan.FromSeconds(_player.Length));

    partial void OnTextChanged(string value) => _changed();
}

/// <summary>Сдвиг строк по времени.</summary>
public sealed partial class ShiftViewModel : ObservableObject
{
    public enum Lines
    {
        All,
        Following,
        Selected,
    }

    [ObservableProperty]
    public partial string Amount { get; set; } = 0.5.ToString("0.000", CultureInfo.CurrentCulture);

    public Picker Way { get; } = new([new(1, Strings.ShiftLater), new(-1, Strings.ShiftEarlier)], 1);

    public Picker Scope { get; } = new(
        [new(Lines.All, Strings.ShiftAll), new(Lines.Following, Strings.ShiftNext), new(Lines.Selected, Strings.ShiftOne)],
        Lines.All);

    /// <summary>На сколько сдвинуть; раньше — меньше нуля. null, если введено не время.</summary>
    public TimeSpan? By
    {
        get
        {
            // Минус перед числом разворачивает направление: «позже на −0,5» значит раньше.
            var text = Amount.Trim();
            var isNegative = text is ['-' or '−', ..];
            return Texts.ParseTime(isNegative ? text[1..] : text) * ((int)Way.Value! * (isNegative ? -1 : 1));
        }
    }

    public string? Check() => By is { } by && by != TimeSpan.Zero ? null : Strings.ShiftBad;
}

/// <summary>Пересчёт времени на другую частоту кадров.</summary>
public sealed class FrameRateViewModel : ObservableObject
{
    // 23,976 и 24 — разные частоты, а 23,976 и 24000/1001 — одна и та же.
    private const double SameRate = 0.015;

    /// <param name="source">Частота, на которую рассчитаны субтитры, если она записана в файле.</param>
    /// <param name="video">Частота открытого видео.</param>
    public FrameRateViewModel(double? source, double? video)
    {
        var to = Known(video ?? 24);
        var from = Known(source ?? 25);
        if (IsSame(from, to))
        {
            from = IsSame(to, 25) ? SubtitleContent.DefaultFrameRate : 25;
        }

        From = Rates(from);
        To = Rates(to);
    }

    public Picker From { get; }
    public Picker To { get; }
    public double FromRate => (double)From.Value!;
    public double ToRate => (double)To.Value!;
    public string FactorText => Texts.Fill(Strings.TimeFactor, Factor(FromRate / ToRate));

    public static string Factor(double value) => value.ToString("0.0000", CultureInfo.CurrentCulture);

    public string? Check() => IsSame(FromRate, ToRate) ? Strings.RateSame : null;

    private static bool IsSame(double a, double b) => Math.Abs(a - b) < SameRate;

    /// <summary>Частота из списка, если она почти такая же.</summary>
    private static double Known(double rate) =>
        BatchViewModel.Rates().Select(c => (double)c.Value!).Where(r => IsSame(r, rate)).Append(rate).First();

    private Picker Rates(double rate)
    {
        var choices = BatchViewModel.Rates().ToList();
        if (choices.TrueForAll(c => (double)c.Value! != rate))
        {
            choices.Add(BatchViewModel.ToChoice(rate));
        }

        return new Picker(choices.OrderBy(c => (double)c.Value!), rate, _ => OnPropertyChanged(nameof(FactorText)));
    }
}

/// <summary>Растяжение по первой и последней строке.</summary>
public sealed class StretchViewModel : ObservableObject
{
    private readonly (TimeSpan First, TimeSpan Last) _span;

    public StretchViewModel(SubtitleContent content, PlayerViewModel player)
    {
        _span = content.Span()!.Value;
        FirstText = Preview(content.Lines.MinBy(l => l.Start)!);
        LastText = Preview(content.Lines.MaxBy(l => l.Start)!);
        First = new TimeField(player, _span.First, Refresh);
        Last = new TimeField(player, _span.Last, Refresh);
    }

    public TimeField First { get; }
    public TimeField Last { get; }
    public string FirstText { get; }
    public string LastText { get; }

    public double? Factor => First.Value is { } first && Last.Value is { } last && last > first
        ? (last - first) / (_span.Last - _span.First)
        : null;

    public string FactorText => Factor is { } factor ? Texts.Fill(Strings.TimeFactor, FrameRateViewModel.Factor(factor)) : " ";

    public string? Check() => Factor is null ? Strings.StretchBad : null;

    private static string Preview(SubtitleLine line) => SubtitleEditing.Unbreak(line.PlainText);

    private void Refresh() => OnPropertyChanged(nameof(FactorText));
}

/// <summary>Разделение файла на две части.</summary>
public sealed partial class SplitFileViewModel : ObservableObject
{
    private readonly SubtitleContent _content;

    public SplitFileViewModel(SubtitleContent content, TimeSpan place, PlayerViewModel player, string firstName, string secondName)
    {
        _content = content;
        FilesText = Texts.Fill(Strings.SplitFiles, firstName, secondName);
        Place = new TimeField(player, place, () => OnPropertyChanged(nameof(CountsText)));
    }

    public TimeField Place { get; }
    public string FilesText { get; }

    [ObservableProperty]
    public partial bool StartsFromZero { get; set; } = true;

    public string CountsText => Parts is var (first, second) ? Texts.Fill(Strings.SplitCounts, first.Lines.Count, second.Lines.Count) : " ";

    /// <summary>null, если место не введено.</summary>
    public (SubtitleContent First, SubtitleContent Second)? Parts =>
        Place.Value is { } at ? _content.SplitAt(at, StartsFromZero) : null;

    public string? Check() => Parts is ({ Lines.Count: > 0 }, { Lines.Count: > 0 }) ? null : Strings.SplitBad;
}

/// <summary>Присоединение второго файла.</summary>
public sealed class JoinFileViewModel(TimeSpan place, PlayerViewModel player)
{
    public TimeField Place { get; } = new(player, place, () => { });

    public string? Check() => Place.Value is null ? Strings.JoinBad : null;
}

/// <summary>Найденная ошибка в списке.</summary>
public sealed partial class FlawRow : ObservableObject
{
    public FlawRow(SubtitleFlaw flaw, bool isChosen)
    {
        Flaw = flaw;
        IsChosen = isChosen && flaw.CanFix;
        Line = Texts.Fill(Strings.FixLine, flaw.Line + 1);
        var value = flaw.Value.ToString(flaw.Kind == SubtitleFlawKind.TooShort ? "0.00" : "0.0", CultureInfo.CurrentCulture);
        Text = (flaw.Kind, flaw.CanFix) switch
        {
            (SubtitleFlawKind.Empty, _) => Strings.FixEmpty,
            (SubtitleFlawKind.ExtraSpaces, _) => Strings.FixSpaces,
            (SubtitleFlawKind.SpaceBeforeSign, _) => Strings.FixSign,
            (SubtitleFlawKind.LongLine, true) => Strings.FixLong,
            (SubtitleFlawKind.LongLine, false) => Strings.FixLongHand,
            (SubtitleFlawKind.Overlap, true) => Strings.FixOverlap,
            (SubtitleFlawKind.Overlap, false) => Strings.FixOverlapHand,
            (SubtitleFlawKind.TooShort, true) =>
                Texts.Fill(Strings.FixShort, value, flaw.NewDuration!.Value.TotalSeconds.ToString("0.0#", CultureInfo.CurrentCulture)),
            (SubtitleFlawKind.TooShort, false) => Texts.Fill(Strings.FixShortHand, value),
            (SubtitleFlawKind.TooFast, true) => Texts.Fill(Strings.FixFast, value),
            (SubtitleFlawKind.TooFast, false) => Texts.Fill(Strings.FixFastHand, value),
            _ => Strings.FixOrder,
        };
    }

    public SubtitleFlaw Flaw { get; }
    public string Line { get; }
    public string Text { get; }
    public bool CanFix => Flaw.CanFix;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>Список ошибок, где отмечено, что исправлять.</summary>
public sealed class FixViewModel : ObservableObject
{
    private bool _isQuiet;

    /// <param name="keepsOverlaps">Наложения не отмечать: в ASS надписи и реплики часто видны одновременно.</param>
    public FixViewModel(IReadOnlyList<SubtitleFlaw> flaws, bool keepsOverlaps)
    {
        Rows = [.. flaws.Select(f => new FlawRow(f, !keepsOverlaps || f.Kind != SubtitleFlawKind.Overlap))];
        Summary = Texts.Fill(Strings.FixFound, Rows.Count, Rows.Count(r => r.CanFix));
        foreach (var row in Rows)
        {
            row.PropertyChanged += (_, _) =>
            {
                if (!_isQuiet)
                {
                    OnPropertyChanged(nameof(IsAll));
                }
            };
        }
    }

    public IReadOnlyList<FlawRow> Rows { get; }
    public string Summary { get; }
    public bool CanFix => Rows.Any(r => r.CanFix);
    public IReadOnlyList<SubtitleFlaw> Chosen => [.. Rows.Where(r => r.IsChosen).Select(r => r.Flaw)];

    /// <summary>null, если отмечена только часть.</summary>
    public bool? IsAll
    {
        get => Rows.Where(r => r.CanFix).Select(r => r.IsChosen).Distinct().ToList() is [var one] ? one : CanFix ? null : false;
        set
        {
            _isQuiet = true;
            foreach (var row in Rows.Where(r => r.CanFix))
            {
                row.IsChosen = value == true;
            }

            _isQuiet = false;
            OnPropertyChanged();
        }
    }

    public string? Check() => Chosen.Count == 0 ? Strings.FixNothing : null;
}
