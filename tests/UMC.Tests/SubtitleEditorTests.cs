// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Правка субтитров в окне программы: мышью и клавишами, как это делает пользователь.</summary>
public sealed class SubtitleEditorTests(SampleMedia samples) : WindowTests
{
    [AvaloniaFact]
    public async Task Subtitles_are_made_from_scratch()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var editor = main.Subtitles;
        main.Section = Section.Subtitles;
        Assert.False(editor.Player.PlayCommand.CanExecute(null));
        Shoot(window, "Editor-empty");

        // Видео, брошенное на редактор, открывается в плеере, а субтитры называются как оно.
        var video = Path.Combine(Folder, "Ролик.mkv");
        File.Copy(samples.Series, video);
        await main.DropAsync([video]);
        Assert.Equal(Section.Subtitles, main.Section);
        Assert.Equal("Ролик.srt – UrosMovieCore", main.Title);
        await WaitAsync(() => editor.Player.Frame is not null && editor.Wave.Note is null);
        Assert.False(editor.IsChanged);
        Assert.Equal(8, editor.Player.Length, 0.1);

        // Звук виден целиком, затем снова крупно.
        editor.ShowWholeWaveCommand.Execute(null);
        Assert.Equal((0, "Весь"), (editor.Wave.Start, editor.Wave.ZoomXText));
        Assert.True(editor.Wave.Seen >= editor.Player.Length - 0.01);
        editor.ResetZoomCommand.Execute(null);
        Assert.Equal("100%", editor.Wave.ZoomXText);

        // Первая строка: перемотать, Insert, набрать текст.
        var wave = Find<WaveView>(window, "Wave");
        window.MouseDown(At(wave, 1.5), MouseButton.Left);
        window.MouseUp(At(wave, 1.5), MouseButton.Left);
        Assert.Equal(1.5, editor.Player.Position, 0.01);
        window.KeyPressQwerty(PhysicalKey.Insert, RawInputModifiers.None);
        Settle();
        var text = Find<TextBox>(window, "TextField");
        Assert.True(text.IsFocused);
        window.KeyTextInput("Первая");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyTextInput("строка!");
        Assert.Equal("Первая\nстрока!", Assert.Single(editor.Rows).Line.Text);
        Assert.Equal("Первая\nстрока!", editor.Caption);
        Assert.Equal("Символов/сек: 6,5", editor.SpeedText);
        Assert.Equal("Длина строки: 6/7", editor.LengthText);

        // Вторая: выделить место мышью.
        window.MouseDown(At(wave, 4), MouseButton.Left);
        window.MouseMove(At(wave, 5));
        window.MouseMove(At(wave, 6.2));
        window.MouseUp(At(wave, 6.2), MouseButton.Left);
        Assert.NotNull(editor.Wave.Range);
        editor.AddLineCommand.Execute(null);
        Settle();
        window.KeyTextInput("Вторая");
        Assert.Equal((4.0, 6.2), Times(editor, 1), IsClose);
        Assert.Null(editor.Wave.Range);
        Shoot(window, "Editor-scratch");

        // Здесь места уже нет.
        editor.Player.Position = 4;
        editor.Player.Position = 3.95;
        editor.AddLineCommand.Execute(null);
        Assert.Equal(2, editor.Rows.Count);

        // Набор текста отменяется целиком, добавление строки отдельно.
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("", editor.Rows[1].Line.Text);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Single(editor.Rows);
        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal("Вторая", editor.Rows[1].Line.Text);

        // Ctrl+S спрашивает имя, предлагая имя видео и его папку.
        var target = Path.Combine(Folder, "Ролик.srt");
        var picker = Picker.Create(target);
        main.App.Storage = picker.Provider;
        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        await WaitAsync(() => !editor.IsChanged);
        Assert.Equal("Ролик.srt", picker.Options!.SuggestedFileName);
        Assert.Equal(
            "1\n00:00:01,500 --> 00:00:03,500\nПервая\nстрока!\n\n2\n00:00:04,000 --> 00:00:06,200\nВторая",
            File.ReadAllText(target).ReplaceLineEndings("\n").Trim());
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Lines_are_edited_with_mouse_and_keys()
    {
        var (window, main) = await OpenAsync(null);
        main.App.Dialog!.Finish("ok");
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        var wave = Find<WaveView>(window, "Wave");
        Assert.Equal(1.121, editor.Player.Position, 0.001);

        // Без видео время задаёт сама шкала. Край строки останавливается у соседа.
        Drag(window, At(wave, 3.24), At(wave, 3.9));
        Assert.Equal((1.12, 3.9), Times(editor, 0), IsClose);
        Drag(window, At(wave, 3.9), At(wave, 5));
        Assert.Equal((1.12, 3.92), Times(editor, 0), IsClose);
        Drag(window, At(wave, 2), At(wave, 1.5));
        Assert.Equal((0.62, 3.42), Times(editor, 0), IsClose);
        editor.UndoCommand.Execute(null);
        editor.UndoCommand.Execute(null);
        editor.UndoCommand.Execute(null);
        Assert.Equal((1.12, 3.24), Times(editor, 0));
        Assert.False(editor.IsChanged);

        // Стрелки в таблице перематывают на строку.
        editor.Select(1);
        Settle();
        Find<SubtitlesView>(window, "Editor").FocusLines();
        Settle();
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.Equal(3, editor.Selected!.Number);
        Assert.Equal(7.521, editor.Player.Position, 0.001);

        // F9, F10, F8.
        editor.Player.Position = 7;
        window.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
        editor.Player.Position = 9;
        window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.None);
        Assert.Equal((7, 9), Times(editor, 2));
        editor.Player.Position = 7.5;
        window.KeyPressQwerty(PhysicalKey.F8, RawInputModifiers.None);
        Assert.Equal((7.5, 9.5), Times(editor, 2));
        Assert.Equal((10.7, 11.35), Times(editor, 3), IsClose);

        // Delete удаляет строку, а в поле текста — букву.
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Settle();
        Assert.Equal(11, editor.Rows.Count);
        Assert.Equal("Видел.", editor.LineText);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle();
        window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyTextInput(" ");
        Assert.Equal(" идел.", editor.LineText);
        window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.Control);
        Assert.Equal("<i> идел.</i>", editor.LineText);

        // Поля времени: набор, Enter, стрелка, ошибка.
        var start = Find<TextBox>(window, "StartBox");
        start.Focus();
        start.SelectAll();
        window.KeyTextInput("11,2");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal((11.2, 11.85), Times(editor, 2), IsClose);
        Assert.Equal("00:00:11,200", start.Text);
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Assert.Equal("00:00:11,300", start.Text);
        start.SelectAll();
        window.KeyTextInput("абв");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("00:00:11,300", start.Text);

        // Недобранное время достаётся той строке, для которой его набирали.
        start.SelectAll();
        window.KeyTextInput("11,5");
        var lines = Find<ListBox>(window, "Lines");
        Click(window, lines.ContainerFromIndex(4)!);
        Assert.Equal(5, editor.Selected!.Number);
        Assert.Equal(11.5, Times(editor, 2).Start, 0.001);
        Assert.Equal((17.06, 18.9), Times(editor, 4), IsClose);

        // Разделить и объединить.
        editor.Select(3);
        editor.SplitLineCommand.Execute(null);
        Assert.Equal(["Там кто-то ждёт нас", "уже третью ночь."], editor.Rows.Skip(3).Take(2).Select(r => r.Line.Text));
        editor.MergeLineCommand.Execute(null);
        Assert.Equal("Там кто-то ждёт нас\nуже третью ночь.", editor.LineText);
        Assert.Equal(Enumerable.Range(1, 11), editor.Rows.Select(r => r.Number));
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Text_is_found_and_replaced()
    {
        var (window, main) = await OpenAsync(null);
        main.App.Dialog!.Finish("ok");
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        Settle();
        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Settle();
        Assert.True(Find<TextBox>(window, "FindBox").IsFocused);
        Assert.False(Find<TextBox>(window, "ReplaceBox").IsVisible);
        window.KeyTextInput("НЕ");
        Assert.Equal("строк: 3", editor.FoundText);
        foreach (var expected in new[] { 6, 10, 1, 6 })
        {
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(expected, editor.Selected!.Number);
        }

        window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        editor.FindText = "он";
        editor.ReplaceText = "она";
        Shoot(window, "Editor-find");
        editor.ReplaceOneCommand.Execute(null);
        Assert.Equal(7, editor.Selected!.Number);
        editor.ReplaceOneCommand.Execute(null);
        Assert.Equal("Фонаарь погаси, как только\nуслышишь воду.", editor.Rows[6].Line.Text.Replace("Фонарь", "Фонаарь", StringComparison.Ordinal));
        editor.ReplaceAllCommand.Execute(null);
        Assert.DoesNotContain(editor.Rows, r => r.Line.Text.Contains("он ", StringComparison.Ordinal));
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(editor.IsFindOpen);
        Assert.Equal("", editor.Query);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Player_follows_the_lines()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        File.Copy(samples.Series, Path.Combine(Folder, "Туман.mkv"));
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        await WaitAsync(() => editor.Player.Frame is not null && editor.Wave.Note is null);
        Assert.Equal(1.121, editor.Player.Position, 0.001);

        // Пробел играет, выбранная строка идёт за видео.
        editor.Player.Position = 3.6;
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.True(editor.Player.IsPlaying);
        await WaitAsync(() => editor.Selected!.Number == 2);
        Assert.Equal("Значит, <i>пойдём</i> по реке.", editor.Caption);

        // Повтор возвращает к началу строки.
        editor.ToggleLoopCommand.Execute(null);
        editor.Player.Position = 5.7;
        await WaitAsync(() => editor.Player.Position < 5);
        Assert.InRange(editor.Player.Position, 3.9, 5);

        // На весь экран и обратно.
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Alt);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal(12, editor.Rows.Count);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(editor.Player.IsPlaying);
        Shoot(window, "Editor-full");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Empty(main.App.Toasts);
        Settle();

        // Уход из редактора останавливает видео.
        editor.Player.PlayCommand.Execute(null);
        main.Section = Section.Queue;
        Assert.False(editor.Player.IsPlaying);
        main.Section = Section.Subtitles;

        // Расположение панелей запоминается.
        editor.ChooseLayoutCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Shoot(window, "Editor-layout");
        ((LayoutList)main.App.Dialog!.Body!).Choices[1].Choose.Execute(null);
        await WaitAsync(() => !editor.ChooseLayoutCommand.IsRunning);
        Shoot(window, "Editor-left");
        Assert.True(Left(window, "TablePane") > Left(window, "VideoPane"));
        Assert.Equal(EditorLayout.VideoLeft, main.App.Settings.EditorLayout);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Subtitles_out_of_sync_are_aligned()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        File.Copy(samples.Series, Path.Combine(Folder, "Туман.mkv"));
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        await WaitAsync(() => editor.Player.Frame is not null);
        var right = editor.Rows.Select(r => r.Line.Start.TotalSeconds).ToList();

        // Файл отстаёт на 2,5 с: сдвигаем обратно. Ноль и буквы диалог не принимает.
        editor.ShiftCommand.Execute(null);
        var shift = await BodyAsync<ShiftViewModel>(main);
        Shoot(window, "Timing-shift");
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Раньше");
        shift.Amount = "абв";
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.NotNull(main.App.Dialog!.Error);
        shift.Amount = "2,5";
        await AcceptAsync(window, main);
        Assert.Equal(right.Select(t => t + 2.5), Starts(editor), Near);
        Assert.Equal("Сдвинуто на 2,500 с", editor.Status);
        editor.ShiftCommand.Execute(null);
        shift = await BodyAsync<ShiftViewModel>(main);
        shift.Amount = "-2.5";
        await AcceptAsync(window, main);
        Assert.Equal(right, Starts(editor), Near);

        // Только выбранная и следующие.
        editor.Select(10);
        editor.ShiftCommand.Execute(null);
        shift = await BodyAsync<ShiftViewModel>(main);
        shift.Amount = "1";
        shift.Scope.Selected = shift.Scope.Find(ShiftViewModel.Lines.Following);
        await AcceptAsync(window, main);
        Assert.Equal(right.Select((t, i) => i < 10 ? t : t + 1), Starts(editor), Near);
        editor.UndoCommand.Execute(null);

        // Частота кадров: видео предлагается само.
        editor.ChangeRateCommand.Execute(null);
        var rate = await BodyAsync<FrameRateViewModel>(main);
        Shoot(window, "Timing-rate");
        Assert.Equal((25, 30), (rate.FromRate, rate.ToRate));
        rate.To.Selected = rate.To.Find(25.0);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("Частоты одинаковые, менять нечего", main.App.Dialog!.Error);
        rate.To.Selected = rate.To.Find(23.976);
        Assert.Equal("Время всех строк умножится на 1,0427", rate.FactorText);
        await AcceptAsync(window, main);
        Assert.Equal(right.Select(t => t * 25 / 23.976), Starts(editor), Near);

        // Возвращаем растяжением: известно, когда звучат первая и последняя реплики.
        editor.StretchCommand.Execute(null);
        var stretch = await BodyAsync<StretchViewModel>(main);
        stretch.First.Text = "1,12";
        stretch.Last.Text = "0:43,16";
        Settle();
        Shoot(window, "Timing-stretch");
        Assert.Equal("Вода. Мы почти пришли.", stretch.LastText);
        Assert.Equal("Время всех строк умножится на 0,9591", stretch.FactorText);
        await AcceptAsync(window, main);
        Assert.Equal(right, Starts(editor), Near);

        // Двумя точками: строка 2 слышна в 5 с, строка 6 — в 20 с.
        editor.Select(1);
        editor.Player.Seek(5);
        editor.SyncCommand.Execute(null);
        var sync = await BodyAsync<SyncViewModel>(main);
        sync.BindCommand.Execute(null);
        Assert.Single(sync.Points);
        editor.Select(5);
        editor.Player.Seek(7.5);
        sync.BindCommand.Execute(null);
        // Время в видео можно и вписать: указатель дальше конца ролика не уходит.
        sync.Points[1].VideoTime.Text = "20";
        Settle();
        Shoot(window, "Timing-sync");
        Assert.Equal(2, sync.Points.Count);
        Assert.Equal((1, 2), (sync.Points[0].Number, sync.Points[1].Number));
        Assert.Equal("00:00:03,960", sync.Points[0].Subtitles);
        Assert.Equal("00:00:05,000", sync.Points[0].VideoTime.Text);
        Assert.Contains("растяжение ×", sync.Summary);
        Assert.Contains("Строка 6:", sync.Preview);
        await AcceptAsync(window, main);

        // Точки известны заранее: строки 2 и 6 встают ровно на 5 и 20 секунд, остальные — по прямой.
        var starts = Starts(editor).ToList();
        Assert.Equal(5, starts[1], Near);
        Assert.Equal(20, starts[5], Near);
        var slope = (20 - 5) / (right[5] - right[1]);
        Assert.Equal(5 + ((right[0] - right[1]) * slope), starts[0], Near);
        Assert.Equal(5 + ((right[2] - right[1]) * slope), starts[2], Near);
        editor.UndoCommand.Execute(null);
        Assert.Equal(right, Starts(editor), Near);

        // Каждое действие отменяется одним шагом.
        for (var i = 0; i < 5; i++)
        {
            editor.UndoCommand.Execute(null);
        }

        Assert.Equal(right, Starts(editor));
        Assert.False(editor.IsChanged);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Common_errors_are_fixed()
    {
        var (window, main) = await OpenAsync(null);
        main.App.Dialog!.Finish("ok");
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        Settle();
        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control | RawInputModifiers.Shift);
        var fix = await BodyAsync<FixViewModel>(main);
        Settle();
        Shoot(window, "Timing-fix");
        Assert.Equal(
            ["Строка 4: Показывается 0,65 с, продлить до 1,0 с", "Строка 10: 22,1 символа в секунду, показать дольше",
                "Строка 11: Лишний пробел перед знаком препинания"],
            fix.Rows.Select(r => $"{r.Line}: {r.Text}"));
        Assert.True(fix.IsAll);
        fix.IsAll = false;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("Отметьте хотя бы одну ошибку", main.App.Dialog!.Error);
        fix.Rows[0].IsChosen = fix.Rows[2].IsChosen = true;
        Assert.Null(fix.IsAll);
        await AcceptAsync(window, main);
        Assert.Equal("Исправлено: 2", editor.Status);
        Assert.Equal((10.2, 11.2), Times(editor, 3), IsClose);
        Assert.Equal("Слышишь?", editor.Rows[10].Line.Text);
        Assert.True(editor.Rows[9].HasProblem);

        editor.FixCommand.Execute(null);
        fix = await BodyAsync<FixViewModel>(main);
        Assert.Single(fix.Rows);
        await AcceptAsync(window, main);
        Assert.DoesNotContain(editor.Rows, r => r.HasProblem);
        editor.FixCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.StartsWith("Ошибок не найдено", main.App.Dialog!.Message, StringComparison.Ordinal);
        main.App.Dialog.Finish("ok");
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task File_is_split_and_joined()
    {
        var (window, main) = await OpenAsync(null);
        main.App.Dialog!.Finish("ok");
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        var whole = editor.Rows.Select(r => (r.Line.Start, r.Line.End, r.Line.Text)).ToList();
        editor.Select(6);
        editor.SplitFileCommand.Execute(null);
        var split = await BodyAsync<SplitFileViewModel>(main);
        Settle();
        Shoot(window, "Timing-split");
        Assert.Equal("00:00:20,280", split.Place.Text);
        Assert.Equal("Строк в первой части: 6, во второй: 6", split.CountsText);
        split.Place.Text = "0";
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.NotNull(main.App.Dialog!.Error);
        split.Place.Text = "20";
        await AcceptAsync(window, main);
        await WaitAsync(() => !editor.SplitFileCommand.IsRunning);
        Assert.False(editor.IsChanged);
        var second = Path.Combine(Folder, "Туман (2).srt");
        Assert.Equal("00:00:00,280 --> 00:00:03,720", File.ReadAllLines(second)[1]);

        // Вторая часть присоединяется к первой, и получается исходный файл.
        await editor.OpenAsync(Path.Combine(Folder, "Туман (1).srt"));
        Assert.Equal(6, editor.Rows.Count);
        main.App.Storage = Picker.Create(second).Provider;
        editor.JoinFileCommand.Execute(null);
        var join = await BodyAsync<JoinFileViewModel>(main);
        Settle();
        Shoot(window, "Timing-join");
        Assert.Equal("00:00:18,400", join.Place.Text);
        join.Place.Text = "20";
        await AcceptAsync(window, main);
        await WaitAsync(() => !editor.JoinFileCommand.IsRunning);
        Assert.Equal(whole, editor.Rows.Select(r => (r.Line.Start, r.Line.End, r.Line.Text)));
        Assert.Equal(7, editor.Selected!.Number);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Mistaken_words_are_found_and_fixed()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var file = Path.Combine(Folder, "Правка.srt");
        File.WriteAllText(file, """
            1
            00:00:01,120 --> 00:00:03,240
            Туман севодня не рассеется.

            2
            00:00:03,960 --> 00:00:05,880
            Я не хочу туда возвращатся.

            3
            00:00:07,520 --> 00:00:09,760
            Он уехал в Смоленкс и не вернулся.
            """);
        await main.DropAsync([file]);
        var editor = main.Subtitles;
        Assert.Equal(3, editor.Rows.Count);

        editor.SpellCommand.Execute(null);
        var body = await BodyAsync<SpellViewModel>(main);
        Settle();
        Shoot(window, "Spelling");
        Assert.Equal(["севодня", "возвращатся", "Смоленкс"], body.Rows.Select(r => r.Word));
        Assert.Equal([1, 2, 3], body.Rows.Select(r => r.Line));
        Assert.Equal("Ошибок: 3 в 3 словах", body.Summary);
        Assert.Contains("сегодня", body.Variants.Select(v => v.Word));

        // Правка идёт в копию: до «Готово» текст прежний.
        var row = body.Rows[0];
        body.Selected = row;
        body.Variants.First(v => v.Word == "сегодня").Take.Execute(null);
        Assert.Equal("сегодня", body.Replacement);
        body.ReplaceEverywhereCommand.Execute(null);
        Assert.Equal("Туман севодня не рассеется.", editor.Rows[0].Line.Text);

        // «Смоленкс» — имя собственное: в свои слова, и проверка его больше не трогает.
        body.Selected = body.Rows.First(r => r.Word == "Смоленкс");
        body.AddOwnCommand.Execute(null);
        body.Selected = body.Rows.First(r => r.Word == "возвращатся");
        body.SkipCommand.Execute(null);
        Assert.Single(body.OwnAdded);
        await AcceptAsync(window, main);

        Assert.Equal("Туман сегодня не рассеется.", editor.Rows[0].Line.Text);
        Assert.Equal("Исправлено слов: 1", editor.Status);
        Assert.Contains("Смоленкс", main.App.Settings.OwnWords);

        // Ещё одна проверка: исправленное и своё слово молчат, пропущенное помнит только этот заход.
        editor.SpellCommand.Execute(null);
        body = await BodyAsync<SpellViewModel>(main);
        Assert.Equal(["возвращатся"], body.Rows.Select(r => r.Word));
        body.SkipCommand.Execute(null);
        Assert.False(body.HasRows);
        await AcceptAsync(window, main);
        Assert.Equal("Ошибок нет: всё написано верно.", editor.Status);

        editor.UndoCommand.Execute(null);
        Assert.Equal("Туман севодня не рассеется.", editor.Rows[0].Line.Text);

        // Свои слова видны и правятся списком.
        editor.OwnWordsCommand.Execute(null);
        var own = await BodyAsync<OwnWordsViewModel>(main);
        Settle();
        Shoot(window, "Spelling-own");
        Assert.Equal("Смоленкс", own.Text);
        own.Text = "Смоленкс\nУроборос";
        await AcceptAsync(window, main);
        Assert.Equal(["Смоленкс", "Уроборос"], main.App.Settings.OwnWords);
        Assert.Equal("Своих слов: 2", editor.Status);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Pictures_are_recognised_into_the_editor()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        main.Section = Section.Subtitles;
        var file = Path.Combine(Folder, "Картинки.mkv");
        Pictures.MakeFile(samples.RequireTools(), file, [.. Pictures.Sup(1000, 2000), .. Pictures.Sup(3000, 4000)]);
        var media = await main.App.Reader.ReadAsync(file, TestContext.Current.CancellationToken);
        var track = Assert.Single(media.Tracks, t => t.IsImageSubtitle);

        // Без Tesseract программа честно говорит, куда его положить.
        main.App.SetOcr(null);
        var refused = main.Subtitles.OpenTrackAsync(media, track);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.Contains("Tesseract", main.App.Dialog!.Message);
        main.App.Dialog.Finish("ok");
        await refused;
        Assert.Empty(main.Subtitles.Rows);

        // С движком картинки становятся строками с их временем.
        main.App.SetOcr(new TestOcr("Раз два", "Три четыре"));
        var work = main.Subtitles.OpenTrackAsync(media, track);
        await WaitAsync(() => main.Subtitles.Rows.Count > 0 || main.App.Dialog is not null);
        main.App.Dialog?.Finish("done");
        await work;
        Settle();
        Shoot(window, "Editor-ocr");

        Assert.Equal(["Раз два", "Три четыре"], main.Subtitles.Rows.Select(r => r.Line.Text));
        Assert.Equal([0.0, 2.0], main.Subtitles.Rows.Select(r => r.Line.Start.TotalSeconds));
        Assert.Equal("Распознано строк: 2 из 2 картинок", main.Subtitles.Status);
        await LeaveAsync(window, main);
    }

    [AvaloniaFact]
    public async Task Translation_is_put_into_the_editor()
    {
        var (window, main) = await OpenAsync(null);
        main.App.Dialog!.Finish("ok");
        main.Section = Section.Subtitles;
        await main.DropAsync([SaveSubtitles("Туман.srt")]);
        var editor = main.Subtitles;
        var times = editor.Rows.Select(r => (r.Line.Start, r.Line.End)).ToList();

        // Модели нет — программа говорит, какие файлы положить и куда. Модель из окружения
        // разработчика на это время убираем: иначе тест в песочнице повёл бы себя иначе.
        var saved = Environment.GetEnvironmentVariable(UMC.Core.Translation.TranslationModel.DirectoryVariable);
        Environment.SetEnvironmentVariable(UMC.Core.Translation.TranslationModel.DirectoryVariable, null);
        try
        {
            main.App.SetTranslator(null);
            editor.TranslateCommand.Execute(null);
            await WaitAsync(() => main.App.Dialog is not null);
            Assert.Contains("encoder_model_quantized.onnx", main.App.Dialog!.Message);
            Assert.Contains(Path.Combine(AppContext.BaseDirectory, "translate"), main.App.Dialog.Message);
            main.App.Dialog.Finish("ok");
            await WaitAsync(() => !editor.TranslateCommand.IsRunning);
            Assert.Equal("Туман сегодня не рассеется.", editor.Rows[0].Line.Text);
        }
        finally
        {
            Environment.SetEnvironmentVariable(UMC.Core.Translation.TranslationModel.DirectoryVariable, saved);
        }

        // С моделью строки становятся переводом, а время остаётся прежним.
        main.App.SetTranslator(new TestTranslator());
        editor.TranslateCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Settle();
        Shoot(window, "Editor-translate");
        main.App.Dialog?.Finish("done");
        await WaitAsync(() => !editor.TranslateCommand.IsRunning);
        Settle();

        Assert.Equal("The fog will not lift today.", editor.Rows[0].Line.Text);
        Assert.Equal(times, editor.Rows.Select(r => (r.Line.Start, r.Line.End)));
        // Перевод — черновик рядом с исходником: файл на диске не тронут, закрытие о нём спросит.
        Assert.Equal("Туман.en.srt", editor.Title.TrimStart('*'));
        Assert.True(editor.IsChanged);
        Assert.False(File.ReadAllText(Path.Combine(Folder, "Туман.srt")).Contains("fog", StringComparison.Ordinal));
        Assert.Equal("Переведено строк: 12. Это черновик — прочитайте перед сохранением.", editor.Status);

        // Отмена возвращает исходный текст вместе с именем файла.
        editor.UndoCommand.Execute(null);
        Assert.Equal("Туман.srt", editor.Title);
        Assert.Equal("Туман сегодня не рассеется.", editor.Rows[0].Line.Text);
        await LeaveAsync(window, main);
    }

    /// <summary>Ждёт диалог и отдаёт его содержимое.</summary>
    private static async Task<T> BodyAsync<T>(MainViewModel main)
    {
        await WaitAsync(() => main.App.Dialog is not null);
        Settle();
        return Assert.IsType<T>(main.App.Dialog!.Body);
    }

    /// <summary>Соглашается с диалогом клавишей Enter.</summary>
    private static async Task AcceptAsync(Window window, MainViewModel main)
    {
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitAsync(() => main.App.Dialog is null);
        Settle();
    }

    private static IEnumerable<double> Starts(SubtitlesViewModel editor) => editor.Rows.Select(r => r.Line.Start.TotalSeconds);

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.003;

    /// <summary>Закрывает окно, не сохраняя правок.</summary>
    private static async Task LeaveAsync(Window window, MainViewModel main)
    {
        window.Close();
        await WaitAsync(() => !window.IsVisible || main.App.Dialog is not null);
        main.App.Dialog?.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    private static (double Start, double End) Times(SubtitlesViewModel editor, int index) =>
        (editor.Rows[index].Line.Start.TotalSeconds, editor.Rows[index].Line.End.TotalSeconds);

    // Мышь попадает в точку экрана, а это около 7 мс.
    private static bool IsClose((double Start, double End) a, (double Start, double End) b) =>
        Math.Abs(a.Start - b.Start) < 0.02 && Math.Abs(a.End - b.End) < 0.02;

    private static T Find<T>(Window window, string name) where T : Control
    {
        Settle();
        return window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    }

    private static double Left(Window window, string name) => Find<Control>(window, name).TranslatePoint(default, window)!.Value.X;

    private static Point At(WaveView view, double seconds)
    {
        Settle();
        var wave = ((SubtitlesViewModel)view.DataContext!).Wave;
        return view.TranslatePoint(new Point(wave.X(seconds), view.Bounds.Height / 2), (Visual)TopLevel.GetTopLevel(view)!)!.Value;
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove((from + to) / 2);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    /// <summary>Системное окно выбора файла, где пользователь сразу соглашается на заданный путь.</summary>
    /// <remarks>Интерфейсы Avalonia запрещают свои реализации, поэтому они создаются на ходу.</remarks>
    public class Picker : DispatchProxy
    {
        private string _path = "";

        public FilePickerSaveOptions? Options { get; private set; }

        public IStorageProvider Provider => (IStorageProvider)(object)this;

        public static Picker Create(string path)
        {
            var picker = (Picker)(object)Create<IStorageProvider, Picker>();
            picker._path = path;
            return picker;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IStorageProvider.SaveFilePickerAsync):
                    Options = (FilePickerSaveOptions)args![0]!;
                    return Task.FromResult<IStorageFile?>(NewFile());
                case nameof(IStorageProvider.OpenFilePickerAsync):
                    return Task.FromResult<IReadOnlyList<IStorageFile>>([NewFile()]);
                case nameof(IStorageProvider.TryGetFolderFromPathAsync):
                    return Task.FromResult<IStorageFolder?>(null);
                case "get_Path":
                    return new Uri(_path);
                case "get_Name":
                    return Path.GetFileName(_path);
                default:
                    return null;
            }
        }

        private IStorageFile NewFile()
        {
            var file = Create<IStorageFile, Picker>();
            ((Picker)(object)file)._path = _path;
            return file;
        }
    }
}

/// <summary>Движок-заглушка: вместо распознавания отдаёт заранее известные строки.</summary>
/// <summary>Переводчик-заглушка: переводит по словарю вместо модели.</summary>
internal sealed class TestTranslator : UMC.Core.Translation.ITranslator
{
    private static readonly Dictionary<string, string> Answers = new(StringComparer.Ordinal)
    {
        ["Туман сегодня не рассеется."] = "The fog will not lift today.",
        ["Значит, пойдём по реке."] = "So we go along the river.",
        ["Ты видел огонь\nна том берегу?"] = "Did you see the fire\non the other bank?",
        ["Видел."] = "I did.",
        ["Там кто-то ждёт нас\nуже третью ночь."] = "Someone waits for us there\nfor the third night now.",
        ["Тогда не будем медлить."] = "Then let us not delay.",
        ["Фонарь погаси, как только\nуслышишь воду."] = "Put out the lantern as soon\nas you hear the water.",
        ["А если он нас заметит?"] = "And what if he notices us?",
        ["Он уже заметил."] = "He has noticed already.",
        ["Держись левой стороны тропы\nи не оборачивайся."] = "Keep to the left of the path\nand do not look back.",
        ["Слышишь ?"] = "Hear that?",
        ["Вода. Мы почти пришли."] = "Water. We are almost there.",
    };

    public string Name => "opus-mt-ru-en";

    public bool IsReady => true;

    public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default) =>
        Task.FromResult(Answers.GetValueOrDefault(text, "EN: " + text));
}

internal sealed class TestOcr(params string[] texts) : UMC.Core.Ocr.IOcrEngine
{
    private int _at;

    public string Name => "Тест";

    public bool IsReady => true;

    public Task<string> ReadAsync(UMC.Core.Ocr.OcrImage image, CancellationToken cancellationToken = default) =>
        Task.FromResult(texts[Math.Min(_at++, texts.Length - 1)]);
}
