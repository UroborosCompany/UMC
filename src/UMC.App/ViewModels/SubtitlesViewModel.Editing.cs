// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Что на волне тянут мышью.</summary>
public enum LinePart
{
    Start,
    End,
    Whole,
}

/// <summary>Вариант расположения панелей в диалоге.</summary>
public sealed record LayoutChoice(EditorLayout Layout, string Name, bool IsCurrent, IRelayCommand Choose);

public sealed record LayoutList(IReadOnlyList<LayoutChoice> Choices);

/// <summary>Правка строк: поля под таблицей, плеер и волна.</summary>
public sealed partial class SubtitlesViewModel
{
    // Место внутри строки: на самой границе предыдущий кадр ещё без неё.
    private const double InsideLine = 0.001;

    /// <summary>Выбор меняет программа, а не пользователь: перематывать видео не нужно.</summary>
    private bool _isQuiet;

    private int _drags;

    public PlayerViewModel Player { get; }
    public WaveViewModel Wave { get; }

    /// <summary>Курсор стоит в поле ввода. Тогда выбранная строка не меняется сама.</summary>
    public bool IsTyping { get; set; }

    public bool HasLine => Selected is not null;

    [ObservableProperty]
    public partial bool IsLooping { get; set; }

    [ObservableProperty]
    public partial bool IsFollowing { get; set; } = true;

    /// <summary>Строка, которая сейчас на экране.</summary>
    [ObservableProperty]
    public partial string Caption { get; private set; } = "";

    public EditorLayout Layout
    {
        get => _app.Settings.EditorLayout;
        private set
        {
            _app.Settings.EditorLayout = value;
            _app.SaveSettings();
            OnPropertyChanged();
        }
    }

    public AppSettings Settings => _app.Settings;

    /// <summary>Нужно поставить курсор в поле с текстом строки.</summary>
    public event Action? TextWanted;

    public string LineText
    {
        get => Current?.Text ?? "";
        set
        {
            value = value.ReplaceLineEndings("\n");
            if (Current is { } line && line.Text != value)
            {
                Edit(_document.Content.WithText(SelectedIndex, value), step: $"text {SelectedIndex}");
            }
        }
    }

    public string StartText
    {
        get => Current is { } line ? Texts.TimeCode(line.Start) : "";
        set
        {
            if (value != StartText && Texts.ParseTime(value) is { } start && HasLine)
            {
                Edit(_document.Content.MoveTo(SelectedIndex, start, VideoEnd));
            }

            // Непонятный ввод заменяется прежним временем.
            OnPropertyChanged();
        }
    }

    public string DurationText
    {
        get => Current?.Duration.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture) ?? "";
        set
        {
            if (value != DurationText && Texts.ParseTime(value) is { } duration && Current is { } line)
            {
                Edit(_document.Content.WithEnd(SelectedIndex, line.Start + duration, VideoEnd));
            }

            OnPropertyChanged();
        }
    }

    public string SpeedText => Current is { } line
        ? Texts.Fill(Strings.SubCharsPerSecond, CharsPerSecond(line).ToString("0.0", CultureInfo.CurrentCulture))
        : "";

    public bool IsTooFast => Current is { } line && CharsPerSecond(line) > _app.Settings.CharsPerSecond + 0.05;

    public string LengthText => Current is null ? "" : Texts.Fill(Strings.SubLineLength, LengthNumbers);

    public string LengthNumbers => Current is { } line ? string.Join('/', LineLengths(line)) : "";

    public bool IsTooLong => Current is { } line && LineLengths(line).Max() > _app.Settings.CharsPerLine;

    public string TotalText => Current is { } line ? Texts.Fill(Strings.SubTotalChars, SubtitleEditing.Length(line.Text)) : "";

    private SubtitleLine? Current => Selected?.Line;
    private int SelectedIndex => Selected is { } row ? row.Number - 1 : 0;
    private bool HasNext => Selected is not null && Selected.Number < Rows.Count;
    private bool HasFileOrLines => _document.File is not null || _document.Content.Lines.Count > 0;

    /// <summary>За конец видео строки не ставим. Без видео конца нет.</summary>
    private TimeSpan? VideoEnd => Player.Media?.Duration;

    /// <summary>Начинает перетаскивание: всё до следующего вызова отменяется за один раз.</summary>
    public void StartDrag(int index)
    {
        _drags++;
        Select(index, seek: false);
    }

    public void Drag(LinePart part, double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        var content = _document.Content;
        _lastStepTime = Environment.TickCount64;
        Edit(
            part switch
            {
                LinePart.Start => content.WithStart(SelectedIndex, time),
                LinePart.End => content.WithEnd(SelectedIndex, time, VideoEnd),
                _ => content.Drag(SelectedIndex, time, VideoEnd),
            },
            step: $"drag {_drags}");
        Say(Strings.SubTimeChanged);
    }

    /// <summary>Выбирает строку и показывает её на волне.</summary>
    /// <param name="index">Номер с нуля.</param>
    public void Select(int index, bool seek = true)
    {
        if (index < 0 || index >= Rows.Count)
        {
            return;
        }

        _isQuiet = true;
        Selected = Rows[index];
        _isQuiet = false;
        RefreshLine();
        if (seek)
        {
            SeekToSelected();
        }
    }

    public void SayRangeSet() => Say(Strings.SubRangeSet);

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void EditText() => TextWanted?.Invoke();

    /// <summary>Сдвигает начало или длительность на 0,1 с.</summary>
    /// <param name="what">«start+», «start-», «duration+» или «duration-».</param>
    [RelayCommand(CanExecute = nameof(HasLine))]
    private void Nudge(string what)
    {
        var line = Current!;
        var by = TimeSpan.FromSeconds(what.EndsWith('+') ? 0.1 : -0.1);
        var isStart = what.StartsWith("start", StringComparison.Ordinal);
        Edit(
            isStart
                ? _document.Content.MoveTo(SelectedIndex, line.Start + by, VideoEnd)
                : _document.Content.WithEnd(SelectedIndex, line.End + by, VideoEnd),
            step: $"{(isStart ? "start" : "duration")} {SelectedIndex}");
    }

    [RelayCommand]
    private void AddLine()
    {
        var (from, to) = Wave.Range ?? (Player.Position, Player.Position + 2);
        if (_document.Content.Insert(TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to), VideoEnd) is not var (content, index))
        {
            Say(Strings.SubNoRoom);
            return;
        }

        Edit(content, index);
        Wave.Range = null;
        if (!IsInside(Current!, Player.Time))
        {
            SeekToSelected();
        }

        Wave.Show(Current!.Start.TotalSeconds, Current.End.TotalSeconds);
        TextWanted?.Invoke();
        Say(Strings.SubAdded);
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void DeleteLine()
    {
        Edit(_document.Content.Remove(SelectedIndex));
        Say(Strings.SubDeleted);
    }

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void SplitLine()
    {
        if (_document.Content.Split(SelectedIndex) is { } content)
        {
            Edit(content);
        }
        else
        {
            Say(Strings.SubNoSplit);
        }
    }

    [RelayCommand(CanExecute = nameof(HasNext))]
    private void MergeLine() => Edit(_document.Content.Merge(SelectedIndex));

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void Wrap() => LineText = SubtitleEditing.Balance(LineText);

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void Unwrap() => LineText = SubtitleEditing.Unbreak(LineText);

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void Italic() => LineText = SubtitleEditing.ToggleItalic(LineText, _document.Content.Kind);

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void SetStart() => Edit(_document.Content.WithStart(SelectedIndex, Player.Time));

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void SetEnd() => Edit(_document.Content.WithEnd(SelectedIndex, Player.Time, VideoEnd));

    [RelayCommand(CanExecute = nameof(HasLine))]
    private void SetStartAndShift() => Edit(_document.Content.ShiftFrom(SelectedIndex, Player.Time));

    [RelayCommand]
    private void ClearRange() => Wave.Range = null;

    [RelayCommand]
    private void ToggleLoop() => IsLooping = !IsLooping;

    [RelayCommand]
    private void ToggleFollow() => IsFollowing = !IsFollowing;

    [RelayCommand]
    private void ToggleCenter() => Wave.IsCentered = !Wave.IsCentered;

    [RelayCommand]
    private void ResetZoom() => Wave.ResetZoom();

    [RelayCommand]
    private void ShowWholeWave() => Wave.ShowWhole();

    [RelayCommand]
    private async Task ChooseLayout()
    {
        DialogViewModel? dialog = null;
        dialog = new DialogViewModel(Strings.SubLayoutTip)
        {
            IsWide = true,
            Body = new LayoutList(
            [
                Choice(EditorLayout.VideoRight, Strings.LayoutRight),
                Choice(EditorLayout.VideoLeft, Strings.LayoutLeft),
                Choice(EditorLayout.NoWave, Strings.LayoutNoWave),
                Choice(EditorLayout.NoVideo, Strings.LayoutNoVideo),
            ]),
        }.With("cancel", Strings.Cancel);
        if (Enum.TryParse<EditorLayout>(await _app.AskAsync(dialog), out var layout) && layout != Layout)
        {
            Layout = layout;
        }

        LayoutChoice Choice(EditorLayout layout, string name) =>
            new(layout, name, layout == Layout, new RelayCommand(() => dialog!.Finish(layout.ToString())));
    }

    private void Edit(SubtitleContent content, int? line = null, string? step = null) =>
        Edit(_document with { Content = content, Original = content }, line, step);

    partial void OnSelectedChanged(SubtitleRow? value)
    {
        if (!_isQuiet && value is not null)
        {
            SeekToSelected();
        }

        RefreshLine();
    }

    private void SeekToSelected()
    {
        if (Current is { } line)
        {
            Player.Seek(line.Start.TotalSeconds + InsideLine);
            Wave.Show(line.Start.TotalSeconds, line.End.TotalSeconds);
        }
    }

    private void OnMoved()
    {
        RefreshCaption();
        if (!Player.IsPlaying)
        {
            return;
        }

        if (IsLooping)
        {
            if (Current is { } line && (Player.Time >= line.End || Player.Time < line.Start - TimeSpan.FromSeconds(0.3)))
            {
                Player.Seek(line.Start.TotalSeconds);
            }
        }
        else if (IsFollowing && !IsTyping && Rows.FirstOrDefault(r => IsInside(r.Line, Player.Time)) is { } row && row != Selected)
        {
            Select(row.Number - 1, seek: false);
        }
    }

    private void RefreshCaption() =>
        Caption = _document.Content.Lines.FirstOrDefault(l => IsInside(l, Player.Time))?.Text ?? "";

    /// <summary>Поля под таблицей, подпись на видео и волна после смены или правки строки.</summary>
    private void RefreshLine()
    {
        if (_isQuiet)
        {
            return;
        }

        foreach (var name in (string[])
            [
                nameof(HasLine), nameof(LineText), nameof(StartText), nameof(DurationText), nameof(SpeedText), nameof(IsTooFast),
                nameof(LengthText), nameof(LengthNumbers), nameof(IsTooLong), nameof(TotalText), nameof(HoldsPlace),
                nameof(CanPlace), nameof(PlaceTip), nameof(PlaceHint), nameof(Places),
            ])
        {
            OnPropertyChanged(name);
        }

        foreach (var command in (IRelayCommand[])
            [
                EditTextCommand, NudgeCommand, DeleteLineCommand, SplitLineCommand, MergeLineCommand, WrapCommand, UnwrapCommand,
                ItalicCommand, SetStartCommand, SetEndCommand, SetStartAndShiftCommand, FixCommand, ShiftCommand, ChangeRateCommand,
                StretchCommand, SplitFileCommand, JoinFileCommand, SpreadPlaceCommand,
            ])
        {
            command.NotifyCanExecuteChanged();
        }

        RefreshCanvas();
        RefreshCaption();
        Wave.Refresh();
    }

    private static bool IsInside(SubtitleLine line, TimeSpan time) => time >= line.Start && time < line.End;

    private static double CharsPerSecond(SubtitleLine line) =>
        SubtitleEditing.Length(line.Text) / Math.Max(0.05, line.Duration.TotalSeconds);

    private static IEnumerable<int> LineLengths(SubtitleLine line) => line.PlainText.Split('\n').Select(l => l.Length);
}
