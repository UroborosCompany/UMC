// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Как один кусок сменяется следующим.</summary>
public enum TransitionKind
{
    /// <summary>Сразу, без перехода.</summary>
    Cut,
    Fade,
    FadeBlack,
    FadeWhite,
    Dissolve,
    WipeLeft,
    WipeRight,
    SlideLeft,
    SlideRight,
    SlideUp,
    CircleOpen,
    CircleClose,
    Zoom,
    Pixelize,
    Radial,
    Blur,
    WipeUp,
    WipeDown,
    SlideDown,
    SmoothLeft,
    SmoothRight,
    Diagonal,
    DoorsOpen,
    DoorsClose,
    Frame,
    Distance,
    Gray,
    Squeeze,
    Wind,
    Cover,
    Reveal,
    Slices,
}

/// <summary>Что делать, если форма кадра куска не такая, как у ролика.</summary>
public enum FrameFit
{
    /// <summary>Весь кадр, по краям чёрные поля.</summary>
    Bars,

    /// <summary>Без полей, края кадра срезаются.</summary>
    Fill,

    /// <summary>Весь кадр, по краям он же, увеличенный и размытый.</summary>
    Blur,
}

public enum PictureStyle
{
    None,
    BlackAndWhite,
    Sepia,
    Warm,
    Cold,
    Vivid,
    Film,
    Vignette,
    Noir,
    TealOrange,
    Faded,
    Sunset,
    Night,
    Grain,
    OldMovie,
    Blur,
    Mosaic,
    ColorShift,
    Negative,
    Neon,
}

public enum CaptionPlace
{
    Bottom,
    Center,
    Top,
    BottomLeft,
    BottomRight,
    TopLeft,
    TopRight,
}

/// <param name="Size">Высота букв в процентах высоты кадра.</param>
/// <param name="Color">Цвет вида «FFFFFF».</param>
public sealed record MontageCaption(string Text, CaptionPlace Place = CaptionPlace.Bottom, int Size = 6, string Color = "FFFFFF")
{
    public string Font { get; init; } = "Arial";

    /// <summary>Тёмная подложка под буквами.</summary>
    public bool HasBox { get; init; }

    /// <summary>Плавно появляется и исчезает.</summary>
    public bool IsSmooth { get; init; }
}

/// <summary>Картинка поверх всего ролика.</summary>
/// <param name="Size">Ширина в процентах ширины кадра.</param>
/// <param name="Opacity">Непрозрачность в процентах.</param>
public sealed record Watermark(string Path, CaptionPlace Place = CaptionPlace.TopRight, int Size = 15, int Opacity = 80);

/// <summary>Изменения картинки и звука одного куска. Значения по умолчанию ничего не меняют.</summary>
public sealed record ClipEffects
{
    public static ClipEffects None { get; } = new();

    /// <summary>Поворот по часовой стрелке: 0, 90, 180 или 270.</summary>
    public int Turn { get; init; }

    /// <summary>Отразить слева направо.</summary>
    public bool Mirror { get; init; }

    /// <summary>Увеличение от 100 до 300 %: края кадра срезаются.</summary>
    public int Zoom { get; init; } = 100;

    /// <summary>От −100 до 100.</summary>
    public int Brightness { get; init; }

    /// <summary>От −100 до 100.</summary>
    public int Contrast { get; init; }

    /// <summary>От −100 (чёрно-белое) до 100.</summary>
    public int Saturation { get; init; }

    /// <summary>От 0 до 100.</summary>
    public int Sharpness { get; init; }

    /// <summary>Убрать шум: от 0 до 100.</summary>
    public int Denoise { get; init; }

    public PictureStyle Style { get; init; }
    public MontageCaption? Caption { get; init; }

    /// <summary>Громкость в процентах: 0 – без звука, 200 – вдвое громче.</summary>
    public int Volume { get; init; } = 100;
}

/// <summary>Кусок одного видео. Время – от начала исходного файла.</summary>
public sealed record MontageClip(MediaInfo Source, TimeSpan Start, TimeSpan End)
{
    /// <summary>Во сколько раз быстрее показывать: от 0,25 до 4.</summary>
    public double Speed { get; init; } = 1;

    public ClipEffects Effects { get; init; } = ClipEffects.None;

    /// <summary>Переход к следующему куску. У последнего не используется.</summary>
    public TransitionKind Transition { get; init; }

    public TimeSpan TransitionLength { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Пустое место перед куском. Бывает только в расширенном режиме.</summary>
    public TimeSpan Gap { get; init; }

    /// <summary>Пометка для себя: что это за кусок и с чем его склеить. В готовый файл не попадает.</summary>
    public string Note { get; init; } = "";

    /// <summary>Цвет пометки вида «FFB74D»: одним цветом удобно отмечать то, что пойдёт вместе.</summary>
    public string NoteColor { get; init; } = MontageMark.DefaultColor;

    /// <summary>Сколько кусок занимает в ролике.</summary>
    public TimeSpan Length => (End - Start) / Speed;

    public MediaTrack Video => Source.Tracks.First(t => t.Kind == TrackKind.Video);
    public IEnumerable<MediaTrack> Audio => Source.Tracks.Where(t => t is { Kind: TrackKind.Audio, IsForeign: false });
    internal IEnumerable<MediaTrack> Subtitles => Source.Tracks.Where(t => t is { Kind: TrackKind.Subtitle, IsForeign: false });

    /// <summary>Картинка или звук меняются, скопировать кусок как есть нельзя.</summary>
    public bool IsChanged => Speed != 1 || Effects != ClipEffects.None;

    /// <summary>Тот же кусок без пометки: на картинку и звук она не влияет.</summary>
    internal MontageClip Plain => this with { Note = "", NoteColor = "" };
}

/// <summary>Ролик из одного или нескольких кусков. Не меняется: каждая правка создаёт новый, а прежний остаётся для отмены.</summary>
public sealed partial record Montage(IReadOnlyList<MontageClip> Clips)
{
    public static Montage Empty { get; } = new([]);

    /// <summary>Появление из чёрного в начале; ноль – сразу.</summary>
    public TimeSpan FadeIn { get; init; }

    /// <summary>Уход в чёрное в конце; ноль – сразу.</summary>
    public TimeSpan FadeOut { get; init; }

    public Watermark? Watermark { get; init; }

    /// <summary>Привести громкость всего ролика к обычной для видеосервисов.</summary>
    public bool EvenLoudness { get; init; }

    public FrameFit Fit { get; init; }

    /// <summary>Длина главной дорожки.</summary>
    public TimeSpan MainLength => Clips.Count == 0 ? TimeSpan.Zero : StartOf(Clips.Count - 1) + Clips[^1].Length;

    /// <summary>Есть то, ради чего видео придётся кодировать заново.</summary>
    public bool HasEffects => FadeIn > TimeSpan.Zero || FadeOut > TimeSpan.Zero || Watermark is not null || EvenLoudness || IsLayered
        || Clips.Any(c => c.IsChanged) || Enumerable.Range(0, Clips.Count).Any(i => Overlap(i) > TimeSpan.Zero);

    public IEnumerable<string> Files => Sources.SelectMany(s => s.Files).Concat(Watermark is { } mark ? [mark.Path] : []).Distinct();

    /// <summary>Сколько времени кусок виден вместе со следующим. Переход не длиннее половины каждого из них.</summary>
    public TimeSpan Overlap(int index)
    {
        if (index < 0 || index >= Clips.Count - 1 || Clips[index].Transition == TransitionKind.Cut || Clips[index + 1].Gap > TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var most = (Clips[index].Length < Clips[index + 1].Length ? Clips[index].Length : Clips[index + 1].Length) / 2;
        return Clips[index].TransitionLength < most ? Clips[index].TransitionLength : most;
    }

    /// <summary>С какого места ролика начинается кусок.</summary>
    public TimeSpan StartOf(int index)
    {
        var start = TimeSpan.Zero;
        for (var i = 0; i < index; i++)
        {
            start += Clips[i].Gap + Clips[i].Length - Overlap(i);
        }

        return start + Clips[index].Gap;
    }

    /// <summary>Что показывается в этом месте ролика. Во время перехода – тот кусок, который виден лучше.</summary>
    /// <returns>Номер куска и время в его исходном файле.</returns>
    public (int Index, TimeSpan Time) At(TimeSpan position)
    {
        var start = TimeSpan.Zero;
        for (var i = 0; ; i++)
        {
            var clip = Clips[i];
            var overlap = Overlap(i);
            start += clip.Gap;
            if (i == Clips.Count - 1 || position < start + clip.Length - (overlap / 2))
            {
                var time = clip.Start + ((position - start) * clip.Speed);
                return (i, time < clip.Start ? clip.Start : time > clip.End ? clip.End : time);
            }

            start += clip.Length - overlap;
        }
    }

    public Montage With(int index, MontageClip clip) => this with { Clips = [.. Clips.Select((c, i) => i == index ? clip : c)] };
}

/// <summary>Звук ролика: дорожка с этим номером берётся из каждого куска, а где её нет, там тишина.</summary>
public enum MontageAudio
{
    All,
    Main,
    None,
}

/// <summary>Каким должен получиться файл.</summary>
public sealed record MontageSettings
{
    public Container Container { get; init; } = Container.Mp4;

    /// <summary>Резать по кадру и кодировать заново, даже если можно скопировать.</summary>
    public bool IsExact { get; init; }

    public int Quality { get; init; } = 21;

    /// <summary>null – как у первого куска.</summary>
    public FrameSize? Size { get; init; }

    /// <summary>null – как у первого куска.</summary>
    public double? FrameRate { get; init; }

    public MontageAudio Audio { get; init; }
    public bool KeepSubtitles { get; init; } = true;
}
