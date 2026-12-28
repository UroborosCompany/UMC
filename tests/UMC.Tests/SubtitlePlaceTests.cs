// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using UMC.App.Controls;
using UMC.App.Services;
using UMC.App.Views;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Положение текста субтитров на картинке.</summary>
public sealed class SubtitlePlaceTests(SampleMedia samples) : WindowTests
{
    [Theory]
    [InlineData("Привет", 2, null, null)]
    [InlineData(@"{\an8}Привет", 8, null, null)]
    [InlineData(@"{\an7}{\pos(10,20.5)}Привет", 7, 10.0, 20.5)]
    [InlineData(@"{\i1\an3\pos(1, 2)}Привет", 3, 1.0, 2.0)]
    public void Place_is_read_from_the_text(string text, int zone, double? x, double? y) =>
        Assert.Equal(new SubtitlePlace(zone, x, y), SubtitlePlace.Of(text));

    [Fact]
    public void New_place_replaces_the_old_one()
    {
        Assert.Equal(@"{\an8}Да", new SubtitlePlace(8).Put(@"{\an4}{\pos(1,2)}Да", SubtitleKind.SubRip));
        Assert.Equal("<i>Да</i>", SubtitlePlace.Usual.Put(@"{\an8}<i>Да</i>", SubtitleKind.SubRip));
        Assert.Equal(@"{\an2}{\pos(192,40)}Да", new SubtitlePlace(2, 192, 40).Put("Да", SubtitleKind.SubRip));
    }

    [AvaloniaFact]
    public async Task Text_moves_on_the_picture()
    {
        var (window, main) = await OpenAsync(samples.RequireTools());
        var editor = main.Subtitles;
        main.Section = Section.Subtitles;
        await main.DropAsync([samples.Series]);
        var path = SaveSubtitles("Титры.srt");
        await editor.OpenAsync(path);
        await WaitAsync(() => editor.Player.Frame is not null);
        editor.Select(1);
        Settle();
        Assert.Equal("Значит, <i>пойдём</i> по реке.", editor.Caption);

        // Кнопки девяти мест.
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PlaceButton");
        button.Flyout!.ShowAt(button);
        Settle();
        Shoot(window, "Editor-place");
        editor.Places[0].Choose.Execute(null);
        Assert.Equal(@"{\an7}Значит, <i>пойдём</i> по реке.", editor.LineText);
        Assert.True(editor.Places[0].IsCurrent);
        button.Flyout.Hide();
        editor.UndoCommand.Execute(null);
        Assert.Equal("Значит, <i>пойдём</i> по реке.", editor.LineText);

        // Перетаскивание: вся дорога мыши – одно действие.
        var screen = window.GetVisualDescendants().OfType<SubtitlesView>().Single().GetVisualDescendants().OfType<VideoScreen>().Single();
        Settle();
        Shoot(window, "Editor-place-before");
        var width = screen.Bounds.Width;
        var height = Math.Min(screen.Bounds.Height, width * 9 / 16);
        var top = (screen.Bounds.Height - height) / 2;
        Point At(double x, double y) => screen.TranslatePoint(new Point(width * x, top + (height * y)), window)!.Value;
        Drag(At(0.5, 0.905), At(0.5, 0.7), At(0.5, 0.5));
        var place = SubtitlePlace.Of(editor.LineText);
        // Точка считается по краю букв, а их размер задаёт стиль: пара точек разницы — нормально.
        Assert.Equal(2, place.Zone);
        Assert.InRange(place.X!.Value, 186, 198);
        Assert.InRange(place.Y!.Value, 140, 170);
        Assert.False(editor.Player.IsPlaying);
        Settle();
        Shoot(window, "Editor-place-after");

        // Ко всем строкам, затем в файл и обратно.
        editor.SpreadPlaceCommand.Execute(null);
        await editor.SaveCommand.ExecuteAsync(null);
        var saved = SubtitleFiles.Read(path).Content.Lines;
        Assert.All(saved, l => Assert.Equal(place, SubtitlePlace.Of(l.Text)));
        editor.UndoCommand.Execute(null);
        editor.UndoCommand.Execute(null);
        Assert.Equal("Значит, <i>пойдём</i> по реке.", editor.LineText);

        // Щелчок по тексту запускает видео, как и по самому видео.
        Settle();
        window.MouseDown(At(0.42, 0.905), MouseButton.Left);
        window.MouseUp(At(0.42, 0.905), MouseButton.Left);
        Assert.True(editor.Player.IsPlaying);
        editor.Player.Pause();

        // В WebVTT точек нет: берётся ближайшее из девяти мест.
        editor.Format.Selected = editor.Format.Find(SubtitleKind.WebVtt);
        editor.Select(1);
        Settle();
        Drag(At(0.5, 0.905), At(0.5, 0.6), At(0.5, 0.1));
        Assert.Equal(new SubtitlePlace(8), SubtitlePlace.Of(editor.LineText));

        // SBV места не хранит, и кнопка не нажимается.
        editor.Format.Selected = editor.Format.Choices.First(c => c.Value is SubtitleKind { HoldsZone: false, IsFrameBased: false });
        Settle();
        Assert.False(editor.CanPlace);
        Assert.False(button.IsEffectivelyEnabled);

        void Drag(params Point[] way)
        {
            window.MouseDown(way[0], MouseButton.Left);
            foreach (var point in way[1..])
            {
                window.MouseMove(point);
                Settle();
            }

            window.MouseUp(way[^1], MouseButton.Left);
        }
    }
}
