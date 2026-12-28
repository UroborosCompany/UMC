// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;
using UMC.Core.Text;

namespace UMC.App.ViewModels;

/// <summary>Вариант замены: нажатие подставляет слово в поле.</summary>
/// <param name="Word">Как слово пишется правильно.</param>
public sealed record SpellChoice(string Word, IRelayCommand Take);

/// <summary>Слово с ошибкой: сколько раз встречается и где впервые.</summary>
public sealed class SpellRow : ObservableObject
{
    public SpellRow(string word, int line, TimeSpan at, int count)
    {
        Word = word;
        Line = line;
        At = at;
        Count = count;
    }

    /// <summary>Как написано в субтитрах.</summary>
    public string Word { get; }

    /// <summary>Номер строки, в которой оно встретилось впервые.</summary>
    public int Line { get; }

    public TimeSpan At { get; }

    /// <summary>Сколько раз встречается — столько и исправит «Заменить все».</summary>
    public int Count { get; }

    public string Where => Texts.Position(At);

    public string Times => Count > 1 ? string.Format(CultureInfo.CurrentCulture, Strings.SpellTimes, Count) : "";

}

/// <summary>Проверка орфографии в субтитрах: список ошибок, замена, свои слова.</summary>
/// <remarks>
/// Проверяется весь файл сразу, правки копятся в копии субтитров и попадают в редактор
/// одним действием — «Отмена» возвращает всё как было.
/// </remarks>
public sealed partial class SpellViewModel : ObservableObject
{
    private readonly SpellChecker _checker;
    private readonly List<string> _own = [];
    private readonly HashSet<string> _skipped = new(StringComparer.CurrentCultureIgnoreCase);

    public SpellViewModel(SubtitleContent content, SpellChecker checker)
    {
        Content = content;
        _checker = checker;
        Reset(select: null);
    }

    /// <summary>Субтитры с уже сделанными заменами.</summary>
    public SubtitleContent Content { get; private set; }

    public ObservableCollection<SpellRow> Rows { get; } = [];

    public ObservableCollection<SpellChoice> Variants { get; } = [];

    [ObservableProperty]
    public partial SpellRow? Selected { get; set; }

    /// <summary>На что заменить выбранное слово.</summary>
    [ObservableProperty]
    public partial string Replacement { get; set; } = "";

    /// <summary>Свои слова, добавленные в этом диалоге: их надо сохранить в настройках.</summary>
    public IReadOnlyList<string> OwnAdded => _own;

    /// <summary>Сколько слов исправлено.</summary>
    public int Fixed { get; private set; }

    public bool IsChanged => Fixed > 0;

    /// <summary>«Ошибок: 3 в 2 словах» — коротко, что нашлось.</summary>
    public string Summary => Rows.Count == 0
        ? Fixed > 0 ? Texts.Fill(Strings.SpellAllFixed, Fixed) : Strings.SpellNone
        : string.Format(CultureInfo.CurrentCulture, Strings.SpellSummary, Rows.Count, Rows.Sum(r => r.Count));

    public bool HasRows => Rows.Count > 0;

    /// <summary>Проверять нечего: в настройках нет ни словарей, ни своих слов.</summary>
    public bool NoDictionary => _checker.IsEmpty;

    /// <summary>Диалог закрывается всегда: проверять перед «Готово» нечего.</summary>
    public string? Check() => null;

    partial void OnSelectedChanged(SpellRow? value) => Show(value);

    /// <summary>Показывает, на что заменить выбранное слово: первый вариант уже стоит в поле.</summary>
    private void Show(SpellRow? value)
    {
        Variants.Clear();
        var tips = value is null ? [] : _checker.Suggest(value.Word);
        foreach (var one in tips)
        {
            Variants.Add(new SpellChoice(one, new RelayCommand(() => Replacement = one)));
        }

        Replacement = tips.Count > 0 ? tips[0] : value?.Word ?? "";
    }

    /// <summary>Заменить выбранное слово там, где оно встретилось впервые.</summary>
    [RelayCommand(CanExecute = nameof(CanReplace))]
    private void Replace()
    {
        if (Selected is not { } row || Replacement.Trim().Length == 0)
        {
            return;
        }

        var at = Find(row.Word, after: null);
        if (at is { } mark)
        {
            Apply(mark, Replacement.Trim());
            Fixed++;
        }

        Reset(select: row.Word);
    }

    /// <summary>Заменить выбранное слово везде.</summary>
    [RelayCommand(CanExecute = nameof(CanReplace))]
    private void ReplaceEverywhere()
    {
        if (Selected is not { } row || Replacement.Trim().Length == 0)
        {
            return;
        }

        var word = row.Word;
        Fixed += ReplaceWord(word, Replacement.Trim());
        Reset(select: word);
    }

    /// <summary>Запомнить слово как правильное: имена, названия, термины.</summary>
    [RelayCommand]
    private void AddOwn()
    {
        if (Selected is not { } row)
        {
            return;
        }

        if (!_own.Contains(row.Word, StringComparer.CurrentCultureIgnoreCase))
        {
            _own.Add(row.Word);
        }

        _skipped.Add(row.Word);
        Reset(select: row.Word);
    }

    /// <summary>Пропустить: слово останется как есть и больше не покажется.</summary>
    [RelayCommand]
    private void Skip()
    {
        if (Selected is { } row)
        {
            _skipped.Add(row.Word);
            Reset(select: row.Word);
        }
    }

    private bool CanReplace() => Selected is not null;

    /// <summary>Перечитать субтитры: после замены место слов в строке сдвигается.</summary>
    private void Reset(string? select)
    {
        var chosen = select ?? Selected?.Word;
        Rows.Clear();
        foreach (var group in Mistakes())
        {
            Rows.Add(new SpellRow(group.Word, group.Line, group.At, group.Count));
        }

        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasRows));
        Selected = Rows.FirstOrDefault(r => string.Equals(r.Word, chosen, StringComparison.CurrentCultureIgnoreCase)) ?? Rows.FirstOrDefault();
        Show(Selected);
        ReplaceCommand.NotifyCanExecuteChanged();
        ReplaceEverywhereCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<(string Word, int Line, TimeSpan At, int Count)> Mistakes()
    {
        var groups = new Dictionary<string, (int Line, TimeSpan At, int Count)>(StringComparer.CurrentCultureIgnoreCase);
        var order = new List<string>();
        for (var i = 0; i < Content.Lines.Count; i++)
        {
            var line = Content.Lines[i];
            foreach (var one in _checker.Find(line.Text))
            {
                if (_skipped.Contains(one.Word))
                {
                    continue;
                }

                if (groups.TryGetValue(one.Word, out var found))
                {
                    groups[one.Word] = (found.Line, found.At, found.Count + 1);
                    continue;
                }

                groups[one.Word] = (i + 1, line.Start, 1);
                order.Add(one.Word);
            }
        }

        foreach (var word in order)
        {
            var found = groups[word];
            yield return (word, found.Line, found.At, found.Count);
        }
    }

    /// <summary>Первое место, где стоит слово.</summary>
    private (int Line, int Index, int Length)? Find(string word, int? after)
    {
        for (var i = after ?? 0; i < Content.Lines.Count; i++)
        {
            foreach (var one in _checker.Find(Content.Lines[i].Text))
            {
                if (string.Equals(one.Word, word, StringComparison.CurrentCultureIgnoreCase))
                {
                    return (i, one.Index, one.Length);
                }
            }
        }

        return null;
    }

    /// <summary>Меняет слово в строке. Место считается по той же строке, что проверялась.</summary>
    private void Apply((int Line, int Index, int Length) at, string replacement)
    {
        var lines = Content.Lines.ToList();
        var line = lines[at.Line];
        var text = line.Text;
        if (at.Index >= 0 && at.Index + at.Length <= text.Length)
        {
            text = text.Remove(at.Index, at.Length).Insert(at.Index, replacement);
        }

        lines[at.Line] = line with { Text = text };
        Content = Content with { Lines = lines };
    }

    /// <summary>Меняет все вхождения слова: от последнего к первому, чтобы места не сдвигались.</summary>
    private int ReplaceWord(string word, string replacement)
    {
        var replaced = 0;
        for (var i = 0; i < Content.Lines.Count; i++)
        {
            var marks = _checker.Find(Content.Lines[i].Text)
                .Where(m => string.Equals(m.Word, word, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(m => m.Index)
                .ToList();

            if (marks.Count == 0)
            {
                continue;
            }

            var text = Content.Lines[i].Text;
            foreach (var mark in marks)
            {
                text = text.Remove(mark.Index, mark.Length).Insert(mark.Index, replacement);
                replaced++;
            }

            var lines = Content.Lines.ToList();
            lines[i] = lines[i] with { Text = text };
            Content = Content with { Lines = lines };
        }

        return replaced;
    }
}

/// <summary>Свои слова: по одному в строке, как их видит человек.</summary>
public sealed partial class OwnWordsViewModel : ObservableObject
{
    public OwnWordsViewModel(IEnumerable<string> words) => Text = string.Join(Environment.NewLine, words);

    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>Слова по порядку, без повторов и пустых строк.</summary>
    public IReadOnlyList<string> Words =>
        [.. Text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)];

    public string? Check() => null;
}
