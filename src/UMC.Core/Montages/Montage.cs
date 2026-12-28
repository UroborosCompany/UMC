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
    SmoothUp,
    SmoothDown,
    DoorsWideOpen,
    DoorsWideClose,
    DiagonalTopRight,
    DiagonalBottomLeft,
    DiagonalBottomRight,
    SliceRight,
    SliceUp,
    SliceDown,
    WipeTopLeft,
    WipeTopRight,
    WipeBottomLeft,
    WipeBottomRight,
    FadeFast,
    FadeSlow,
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
    Cinema,
    Bleach,
    Pastel,
    Matte,
    Punch,
    Dream,
    Comic,
    Sketch,
    FalseColor,
    NightVision,
    Summer,
    Ocean,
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

/// <summary>Цвет в тенях, полутонах или светах: его выбирают кружком.</summary>
/// <param name="X">От −100 (синий) до 100 (красный).</param>
/// <param name="Y">От −100 (пурпурный) до 100 (зелёный).</param>
public sealed record ColorWheel(int X = 0, int Y = 0)
{
    public static ColorWheel None { get; } = new();

    public bool IsNone => X == 0 && Y == 0;
}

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

    /// <summary>Экспозиция: от −100 (темнее) до 100 (светлее).</summary>
    public int Exposure { get; init; }

    /// <summary>Баланс белого: от −100 (холоднее) до 100 (теплее).</summary>
    public int Temperature { get; init; }

    /// <summary>Оттенок баланса белого: от −100 (пурпурный) до 100 (зелёный).</summary>
    public int Tint { get; init; }

    /// <summary>Поворот всех цветов, градусы от −180 до 180.</summary>
    public int Hue { get; init; }

    /// <summary>Цвет в тёмных, средних и светлых местах кадра.</summary>
    public ColorWheel Shadows { get; init; } = ColorWheel.None;

    public ColorWheel Midtones { get; init; } = ColorWheel.None;
    public ColorWheel Highlights { get; init; } = ColorWheel.None;

    /// <summary>Кривая яркости: тёмные места от −100 (глубже) до 100 (светлее).</summary>
    public int CurveShadows { get; init; }

    /// <summary>Кривая яркости: светлые места от −100 (темнее) до 100 (ярче).</summary>
    public int CurveLights { get; init; }

    /// <summary>Движение куска по ходу времени: сдвиг, размер, поворот и плотность.</summary>
    public Motion Motion { get; init; } = Motion.None;

    /// <summary>Затемнение краёв кадра: от 0 до 100.</summary>
    public int Vignette { get; init; }

    /// <summary>Плёночное зерно: от 0 до 100.</summary>
    public int Grain { get; init; }

    /// <summary>Таблица цвета: пусто – без неё, имя готовой из <see cref="LutTables"/> или путь к своему файлу .cube.</summary>
    public string Lut { get; init; } = "";

    /// <summary>Пять полос частот куска в децибелах: 100, 300, 1000, 3000 и 8000 Гц.</summary>
    public int EqLow { get; init; }
    public int EqLowMid { get; init; }
    public int EqMid { get; init; }
    public int EqHighMid { get; init; }
    public int EqHigh { get; init; }

    /// <summary>Убрать шум: от 0 до 100.</summary>
    public int AudioNoise { get; init; }

    /// <summary>Сгладить тихое и громкое.</summary>
    public bool IsAudioEvened { get; init; }

    /// <summary>Частоты куска по порядку: 100, 300, 1000, 3000 и 8000 Гц.</summary>
    public int[] Eq => [EqLow, EqLowMid, EqMid, EqHighMid, EqHigh];

    /// <summary>Частоты менялись.</summary>
    public bool IsEqChanged => EqLow != 0 || EqLowMid != 0 || EqMid != 0 || EqHighMid != 0 || EqHigh != 0;

    /// <summary>Звук куска менялся: шум, частоты или сглаживание.</summary>
    public bool IsSoundChanged => IsEqChanged || AudioNoise > 0 || IsAudioEvened;

    /// <summary>Взять частоты и очистку из другого набора.</summary>
    public ClipEffects WithSoundOf(ClipEffects other) => this with
    {
        EqLow = other.EqLow, EqLowMid = other.EqLowMid, EqMid = other.EqMid, EqHighMid = other.EqHighMid, EqHigh = other.EqHigh,
        AudioNoise = other.AudioNoise, IsAudioEvened = other.IsAudioEvened,
    };

    /// <summary>Плавное появление звука куска; ноль – сразу.</summary>
    public TimeSpan SoundFadeIn { get; init; }

    /// <summary>Плавный уход звука куска; ноль – сразу.</summary>
    public TimeSpan SoundFadeOut { get; init; }

    /// <summary>Цвет настроен не так, как в исходном видео.</summary>
    public bool IsColorChanged => Exposure != 0 || Temperature != 0 || Tint != 0 || Hue != 0
        || !Shadows.IsNone || !Midtones.IsNone || !Highlights.IsNone || CurveShadows != 0 || CurveLights != 0
        || Vignette != 0 || Grain != 0 || Lut.Length > 0;

    /// <summary>Взять цвет из другого набора, остальные настройки оставить как есть.</summary>
    public ClipEffects WithColorOf(ClipEffects other) => this with
    {
        Exposure = other.Exposure, Temperature = other.Temperature, Tint = other.Tint, Hue = other.Hue,
        Shadows = other.Shadows, Midtones = other.Midtones, Highlights = other.Highlights,
        CurveShadows = other.CurveShadows, CurveLights = other.CurveLights,
        Vignette = other.Vignette, Grain = other.Grain, Lut = other.Lut,
    };

    /// <summary>Кусок двигается по ходу времени.</summary>
    public bool IsMotionChanged => Motion.IsChanged;

    /// <summary>Движение как в исходном видео, остальное остаётся.</summary>
    public ClipEffects WithoutMotion() => this with { Motion = Motion.None };

    /// <summary>Всё, что относится к цвету куска, как в исходном видео.</summary>
    public ClipEffects WithoutColor() => this with
    {
        Exposure = 0, Temperature = 0, Tint = 0, Hue = 0,
        Shadows = ColorWheel.None, Midtones = ColorWheel.None, Highlights = ColorWheel.None,
        CurveShadows = 0, CurveLights = 0, Vignette = 0, Grain = 0, Lut = "",
    };
}

/// <summary>Кусок одного видео. Время – от начала исходного файла.</summary>
public sealed record MontageClip(MediaInfo Source, TimeSpan Start, TimeSpan End)
{
    /// <summary>Во сколько раз быстрее показывать: от 0,25 до 4.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>Настройки куска одним набором: то, что читает рендер и предпросмотр.</summary>
    public ClipEffects Effects { get; init; } = ClipEffects.None;

    /// <summary>Эффекты куска стопкой: сколько угодно, по порядку, каждый можно выключить.</summary>
    public EffectStack EffectStack { get; init; } = EffectStack.Empty;

    /// <summary>Поставить стопку эффектов; общий набор настроек собирается из неё сразу.</summary>
    public MontageClip WithStack(EffectStack stack) => this with { EffectStack = stack ?? EffectStack.Empty, Effects = (stack ?? EffectStack.Empty).Merge() };

    /// <summary>
    /// Правка настроек куска: изменённые группы попадают в стопку, набор для рендера
    /// собирается заново из включённых эффектов.
    /// </summary>
    public MontageClip WithEffects(ClipEffects settings) => WithEffects(Effects, settings);

    /// <summary>
    /// Правка настроек из другого места: <paramref name="before"/> — что было,
    /// <paramref name="after"/> — что стало. Изменившиеся группы догоняют стопку.
    /// </summary>
    public MontageClip WithEffects(ClipEffects before, ClipEffects after)
    {
        var stack = EffectStack.Sync(before, after);
        return this with { EffectStack = stack, Effects = stack.Merge() };
    }

    /// <summary>Эффекты куска выключены на время: видно исходную картинку, но настройки не потеряны.</summary>
    public bool IsEffectsOff { get; init; }

    /// <summary>
    /// Звук куска отделён на свою дорожку: сам кусок молчит, звук идёт с отдельной дорожки.
    /// Настройки звука при этом остаются в куске — вернуть их можно, убрав отметку.
    /// </summary>
    public bool IsSoundDetached { get; init; }

    /// <summary>Что на самом деле применяется: выключенные эффекты не трогают ничего, кроме громкости.</summary>
    internal ClipEffects Applied
    {
        get
        {
            var effects = IsEffectsOff ? ClipEffects.None with { Volume = Effects.Volume } : Effects;
            // Отделённый звук молчит при любых настройках: он играет с отдельной дорожки.
            return IsSoundDetached ? effects with { Volume = 0 } : effects;
        }
    }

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
    public bool IsChanged => Speed != 1 || Applied != ClipEffects.None;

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

    public IEnumerable<string> Files => Sources.SelectMany(s => s.Files).Concat(Watermark is { } mark ? [mark.Path] : [])
        .Concat(Sources.Select(s => s.Path)).Concat(LutFiles).Distinct();

    /// <summary>Свои таблицы цвета: их тоже нельзя потерять, поэтому они едут вместе с проектом и задачей.</summary>
    public IEnumerable<string> LutFiles => Clips.Concat(Layers.SelectMany(l => l.Items).Select(i => i.Clip).OfType<MontageClip>())
        .Select(c => c.Effects.Lut).Where(l => l.Length > 0 && !LutTables.IsBuiltIn(l)).Distinct(StringComparer.OrdinalIgnoreCase);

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
