// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Синхронизация субтитров по точкам: ответы посчитаны заранее.</summary>
public class SubtitleSyncTests
{
    private static readonly SubtitleContent Content = new(SubtitleKind.SubRip,
    [
        new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Раз"),
        new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "Два"),
        new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), "Три"),
        new(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(7), "Четыре"),
    ]);

    private static SyncPoint P(double subtitles, double video) => new(TimeSpan.FromSeconds(subtitles), TimeSpan.FromSeconds(video));

    [Fact]
    public void Without_points_nothing_moves() =>
        Assert.Equal(Content, Content.Anchor([]));

    [Fact]
    public void One_point_moves_everything()
    {
        var moved = Content.Anchor([P(10, 12)]);

        Assert.Equal([3, 4, 5, 8], moved.Lines.Select(l => l.Start.TotalSeconds));
        // Длительность строк при сдвиге остаётся прежней.
        Assert.All(moved.Lines, l => Assert.Equal(1, l.Duration.TotalSeconds));
    }

    [Fact]
    public void Two_points_stretch_the_whole_file()
    {
        // 1 с стало 2 с, 3 с стало 6 с: растяжение вдвое.
        var moved = Content.Anchor([P(3, 6), P(1, 2)]);

        Assert.Equal([2, 4, 6, 12], moved.Lines.Select(l => l.Start.TotalSeconds));
        Assert.Equal([4, 6, 8, 14], moved.Lines.Select(l => l.End.TotalSeconds));
    }

    [Fact]
    public void Two_points_make_a_plain_shift()
    {
        var moved = Content.Anchor([P(1, 3), P(3, 5)]);

        Assert.Equal([3, 4, 5, 8], moved.Lines.Select(l => l.Start.TotalSeconds));
        Assert.Equal(1, SubtitleSync.Factor([P(1, 3), P(3, 5)]));
    }

    [Fact]
    public void Three_points_work_piece_by_piece()
    {
        // Участки: 1→1 и 3→5 (вдвое), затем 3→5 и 5→9 (снова вдвое), дальше тем же наклоном.
        var points = new[] { P(1, 1), P(3, 5), P(5, 9) };
        Assert.Equal(3, SubtitleSync.Map(points, TimeSpan.FromSeconds(2)).TotalSeconds);
        Assert.Equal(7, SubtitleSync.Map(points, TimeSpan.FromSeconds(4)).TotalSeconds);
        Assert.Equal(11, SubtitleSync.Map(points, TimeSpan.FromSeconds(6)).TotalSeconds);

        // Время до первой точки продолжается наклоном первого участка.
        Assert.Equal(0, SubtitleSync.Map(points, TimeSpan.FromSeconds(0)).TotalSeconds);
    }

    [Fact]
    public void Video_cut_out_in_the_middle_is_glued_back()
    {
        // Из видео вырезали кусок: между 3 и 8 секундой субтитров осталось полсекунды видео.
        var points = new[] { P(1, 1), P(3, 3), P(8, 3.5) };
        var moved = Content.Anchor(points);
        Assert.Equal([1, 2, 3, 3.3], moved.Lines.Select(l => Math.Round(l.Start.TotalSeconds, 2)));
    }

    [Fact]
    public void Times_never_go_below_zero()
    {
        var moved = Content.Anchor([P(1, 0), P(3, 1)]);
        Assert.Equal(0, moved.Lines[0].Start.TotalSeconds);
        Assert.Equal(0.5, moved.Lines[1].Start.TotalSeconds);
    }

    [Fact]
    public void A_squashed_line_keeps_its_duration()
    {
        // Вырезано так, что вся строка приходится на одну секунду видео: она не схлопывается в точку.
        var content = new SubtitleContent(SubtitleKind.SubRip, [new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2.9), "Раз")]);
        var moved = content.Anchor([P(1, 1), P(3, 1)]);

        Assert.Equal(1, moved.Lines[0].Start.TotalSeconds, 3);
        Assert.Equal(0.9, moved.Lines[0].Duration.TotalSeconds, 3);
    }

    [Fact]
    public void Points_are_counted_in_order_and_without_repeats()
    {
        var points = new[] { P(3, 5), P(1, 1), P(3, 9) };

        Assert.Null(SubtitleSync.Check([P(1, 1), P(3, 5)]));
        Assert.Equal("нет ни одной точки", SubtitleSync.Check([]));
        Assert.NotNull(SubtitleSync.Check(points));
        Assert.Equal([1, 3], SubtitleSync.Clean(points).Select(p => p.InSubtitles.TotalSeconds));
        // Повторы не мешают считать: берётся первая точка на этом времени.
        Assert.Equal(5, SubtitleSync.Clean(points)[1].InVideo.TotalSeconds);
    }

    [Fact]
    public void Factor_shows_how_much_the_time_was_stretched()
    {
        Assert.Null(SubtitleSync.Factor([P(1, 5)]));
        Assert.Equal(1.5, SubtitleSync.Factor([P(2, 3), P(4, 6)]));
    }
}
