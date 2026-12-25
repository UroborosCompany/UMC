// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Почему куски нельзя просто скопировать. Текст подбирает интерфейс.</summary>
public enum ExactReason
{
    /// <summary>Можно скопировать.</summary>
    None,

    /// <summary>Так выбрал пользователь.</summary>
    Wanted,

    /// <summary>Эффекты, переходы или скорость.</summary>
    Effects,

    /// <summary>Несколько дорожек или пустые места между кусками.</summary>
    Layers,
    Codec,
    FrameSize,
    FrameRate,

    /// <summary>Глубина цвета, HDR, поворот, настройки кодировщика.</summary>
    Picture,

    /// <summary>Число звуковых дорожек, их кодек, частота или каналы.</summary>
    Audio,

    /// <summary>Выбранный формат файла такое видео или звук не принимает.</summary>
    Container,
}

/// <summary>Решает, можно ли скопировать куски без потерь, и составляет задание для очереди.</summary>
public sealed class MontagePlanner(EncoderSupport encoders, VideoDevice? preferred = null)
{
    private readonly ConversionPlanner _planner = new(encoders, preferred);

    /// <summary>Есть ли у файла картинка, которую можно резать.</summary>
    public static bool Accepts(MediaInfo media) =>
        media.Duration > TimeSpan.FromSeconds(0.2) && media.Tracks.Any(t => t is { Kind: TrackKind.Video, Width: > 0, Height: > 0 });

    /// <summary>Файл годится для звуковой дорожки.</summary>
    public static bool HasSound(MediaInfo media) =>
        media.Duration > TimeSpan.FromSeconds(0.2) && media.Tracks.Any(t => t is { Kind: TrackKind.Audio, IsForeign: false });

    /// <summary>Чем куски отличаются друг от друга, если склеить их копированием нельзя.</summary>
    public static ExactReason Difference(IReadOnlyList<MontageClip> clips, MontageAudio audio = MontageAudio.All)
    {
        var first = clips[0];
        foreach (var clip in clips.Skip(1).Where(c => c.Source.Path != first.Source.Path))
        {
            var (a, b) = (first.Video, clip.Video);
            var reason = a.Codec != b.Codec ? ExactReason.Codec
                : a.Width != b.Width || a.Height != b.Height || Math.Abs(a.PixelRatio - b.PixelRatio) > 0.001 ? ExactReason.FrameSize
                : Math.Abs((a.FrameRate ?? 0) - (b.FrameRate ?? 0)) > 0.02 ? ExactReason.FrameRate
                : a.BitDepth != b.BitDepth || a.IsHdr != b.IsHdr || a.IsInterlaced != b.IsInterlaced || a.Turn != b.Turn
                    || a.SetupHash != b.SetupHash ? ExactReason.Picture
                : Sounds(first, audio).SequenceEqual(Sounds(clip, audio)) ? ExactReason.None
                : ExactReason.Audio;
            if (reason != ExactReason.None)
            {
                return reason;
            }
        }

        return ExactReason.None;

        static IEnumerable<(string, int?, int?)> Sounds(MontageClip clip, MontageAudio audio) =>
            Chosen(clip, audio).Select(t => (t!.Codec, t.SampleRate, t.Channels));
    }

    /// <summary>Почему этот ролик придётся кодировать заново.</summary>
    public ExactReason WhyExact(Montage montage, MontageSettings settings) =>
        settings.IsExact ? ExactReason.Wanted
        : montage.IsLayered ? ExactReason.Layers
        : montage.HasEffects ? ExactReason.Effects
        : Difference(montage.Clips, settings.Audio) is not ExactReason.None and var reason ? reason
        : PlanCopy(montage, settings).CanStart ? ExactReason.None
        : ExactReason.Container;

    /// <summary>План для очереди. Если скопировать нельзя, видео кодируется заново.</summary>
    /// <param name="turn">Какая это по счёту задача: разные достаются разным видеокартам.</param>
    public ConversionPlan Plan(Montage montage, MontageSettings settings, int turn = 0)
    {
        if (WhyExact(montage, settings) == ExactReason.None)
        {
            return PlanCopy(montage, settings);
        }

        var format = MontageFormat.Of(montage, settings);
        var first = montage.Clips[0].Video;
        var isHdr = first.IsHdr && !montage.HasEffects && montage.Clips.All(c => c.Source.Path == montage.Clips[0].Source.Path);
        var video = first with
        {
            Width = format.Size.Width,
            Height = format.Size.Height,
            PixelRatio = 1,
            FrameRate = format.Rate,
            IsInterlaced = false,
            IsHdr = isHdr,
            BitDepth = montage.Clips.All(c => c.Video.BitDepth > 8) ? 10 : 8,
        };
        var source = Describe(montage, settings, video, withImages: false);
        var plan = _planner.Plan(
            source,
            new ConversionSettings { Container = settings.Container, Quality = settings.Quality },
            source.Tracks.Where(t => t.Kind is TrackKind.Video or TrackKind.Audio)
                .ToDictionary(t => t.Index, _ => new TrackChoice(true, TrackAction.Encode)),
            turn: turn);
        return plan with { Montage = montage, IsMontageCopied = false };
    }

    private ConversionPlan PlanCopy(Montage montage, MontageSettings settings)
    {
        var source = Describe(montage, settings, montage.Clips[0].Video, withImages: true);
        return _planner.Plan(source, new ConversionSettings { Container = settings.Container, Mode = ConversionMode.Lossless }) with
        {
            Montage = montage,
            IsMontageCopied = true,
        };
    }

    /// <summary>Готовый ролик так, будто это обычный файл: по нему считают время и размер, его показывает очередь.</summary>
    private static MediaInfo Describe(Montage montage, MontageSettings settings, MediaTrack video, bool withImages)
    {
        List<MediaTrack> tracks = [video];
        for (var i = 0; ; i++)
        {
            var found = montage.Clips.Select(c => Chosen(c, settings.Audio).ElementAtOrDefault(i)).OfType<MediaTrack>().FirstOrDefault();
            if (found is null)
            {
                break;
            }

            tracks.Add(found);
        }

        // Музыку можно положить и под немое видео.
        if (tracks.Count == 1 && settings.Audio != MontageAudio.None
            && montage.Layers.Where(l => l.IsHeard).SelectMany(l => l.Items).SelectMany(i => Chosen(i.Clip!, MontageAudio.Main)).FirstOrDefault() is { } sound)
        {
            tracks.Add(sound with { Language = null, Title = null, IsDefault = true });
        }

        if (settings.KeepSubtitles)
        {
            var isOneFile = montage.Clips.Select(c => c.Source.Path).Distinct().Count() == 1;
            foreach (var number in KeptSubtitles(montage, withImages))
            {
                var all = montage.Clips.Select(c => c.Subtitles.ElementAtOrDefault(number)).ToList();
                var found = all.OfType<MediaTrack>().First();
                var isStyled = isOneFile && all.All(t => t is null or { Codec: "ass" or "ssa" });
                tracks.Add(found.IsTextSubtitle ? found with { Codec = isStyled ? "ass" : "subrip" } : found);
            }
        }

        var length = montage.Length;
        return new MediaInfo
        {
            Path = montage.Clips[0].Source.Path,
            Format = montage.Clips[0].Source.Format,
            Size = (long)montage.Clips.Sum(c => c.Source.Size * Math.Min(1, (c.End - c.Start) / (c.Source.Duration ?? c.End))),
            Duration = length,
            Tracks = [.. tracks.Select((t, i) => t with { Index = i, Duration = t.Kind is TrackKind.Video or TrackKind.Audio ? length : null })],
        };
    }

    /// <summary>
    /// Какие по счёту дорожки субтитров войдут в ролик. Текст можно собрать заново, а картинки только скопировать,
    /// поэтому они должны быть одинаковыми в каждом куске.
    /// </summary>
    internal static IReadOnlyList<int> KeptSubtitles(Montage montage, bool withImages) =>
    [
        .. Enumerable.Range(0, montage.Clips.Max(c => c.Subtitles.Count())).Where(number =>
        {
            var all = montage.Clips.Select(c => c.Subtitles.ElementAtOrDefault(number)).ToList();
            return all.All(t => t is null || t.IsTextSubtitle) || (withImages && all.All(t => t is not null && t.Codec == all[0]?.Codec));
        }),
    ];

    internal static IEnumerable<MediaTrack?> Chosen(MontageClip clip, MontageAudio audio) => audio switch
    {
        MontageAudio.All => clip.Audio,
        MontageAudio.Main => (clip.Audio.FirstOrDefault(t => t.IsDefault) ?? clip.Audio.FirstOrDefault()) is { } main ? [main] : [],
        _ => [],
    };
}

/// <summary>Общие для всех кусков размер кадра и частота.</summary>
public readonly record struct MontageFormat(FrameSize Size, double Rate)
{
    public static MontageFormat Of(Montage montage, MontageSettings settings)
    {
        var clip = montage.Clips[0];
        var video = clip.Video;
        var (width, height) = ((video.Width ?? 1280) * video.PixelRatio, (double)(video.Height ?? 720));
        if (clip.Applied.Turn % 180 != 0)
        {
            (width, height) = (height, width);
        }

        return new MontageFormat(
            settings.Size ?? new FrameSize(Even(width), Even(height)),
            MontageGraph.ExactRate(Math.Clamp(settings.FrameRate ?? video.FrameRate ?? 25, 1, 120)));
    }

    internal static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
}
