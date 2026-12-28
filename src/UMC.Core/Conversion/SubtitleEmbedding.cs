// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.Core.Conversion;

/// <summary>Составляет план «добавить свои субтитры в видео».</summary>
public static class SubtitleEmbedding
{
    /// <summary>Субтитры становятся новой дорожкой, всё остальное копируется.</summary>
    /// <param name="name">Имя субтитров для показа в очереди.</param>
    /// <param name="language">Код языка из трёх букв; null — не указан.</param>
    /// <param name="isDefault">Плеер включит эту дорожку сам.</param>
    public static ConversionPlan AsTrack(MediaInfo media, SubtitleContent content, string name, string? language, bool isDefault)
    {
        var plan = Plan(ContainerOf(media));

        // В MKV помещается почти всё. Берём его, если в прежнем формате пропала бы хоть одна дорожка.
        return plan.CanStart && !plan.Tracks.Any(t =>
            t.Decision == TrackDecision.Drop && t.Source.Kind is TrackKind.Video or TrackKind.Audio or TrackKind.Subtitle)
                ? plan
                : Plan(Container.Mkv);

        ConversionPlan Plan(Container container)
        {
            var source = media.With(Prepare(content, name, keepStyles: container == Container.Mkv), language);
            var settings = new ConversionSettings { Container = container, Mode = ConversionMode.Lossless };
            return new ConversionPlanner(EncoderSupport.CpuOnly).Plan(source, settings) with
            {
                DefaultSubtitle = isDefault ? source.Tracks[^1].Index : null,
            };
        }
    }

    /// <summary>Субтитры рисуются на кадрах, видео перекодируется в MP4.</summary>
    /// <param name="fontSize">Размер букв, если высота кадра — 288; null — обычный. Стили ASS важнее.</param>
    /// <param name="device">null — выберет планировщик.</param>
    /// <param name="style">Наш стиль из редактора; null — взять стиль из файла.</param>
    /// <param name="karaoke">Подсвечивать слова по мере произнесения.</param>
    public static ConversionPlan Burned(
        MediaInfo media,
        SubtitleContent content,
        string name,
        int? fontSize,
        ConversionPlanner planner,
        VideoDevice? device,
        AssStyle? style = null,
        bool karaoke = false)
    {
        var added = style is null ? Prepare(content, name, keepStyles: true) : Styled(content, name, style, karaoke);
        var source = media.With(added.HasStyles ? added : added with { FontSize = fontSize }, language: null);
        var choices = new Dictionary<int, TrackChoice> { [source.Tracks[^1].Index] = new(Action: TrackAction.Burn) };
        return planner.Plan(source, new ConversionSettings { Device = device }, choices);
    }

    /// <summary>Субтитры с нашим стилем: файл собираем сами, поэтому в готовом видео ровно то, что в редакторе.</summary>
    public static AddedSubtitle Styled(SubtitleContent content, string name, AssStyle style, bool karaoke = false) =>
        new(name, AssWriter.Build(content.Lines, AssStyle.Read(content.Header ?? ""), style, karaoke: karaoke), HasStyles: true);

    /// <param name="keepStyles">Сохранить стили ASS, если они есть.</param>
    public static AddedSubtitle Prepare(SubtitleContent content, string name, bool keepStyles)
    {
        var hasStyles = keepStyles && content.Kind.HasAssTags;
        return new AddedSubtitle(name, content.ConvertTo(hasStyles ? SubtitleKind.Ass : SubtitleKind.SubRip).ToText(name), hasStyles);
    }

    private static Container ContainerOf(MediaInfo media) => Path.GetExtension(media.Path).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => Container.Mp4,
        ".mov" => Container.Mov,
        ".webm" => Container.WebM,
        _ => Container.Mkv,
    };
}
