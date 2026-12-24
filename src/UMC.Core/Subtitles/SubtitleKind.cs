// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using Nikse.SubtitleEdit.Core.SubtitleFormats;

namespace UMC.Core.Subtitles;

/// <summary>Формат субтитров, в котором можно и открыть, и сохранить файл.</summary>
public sealed class SubtitleKind
{
    private static readonly Dictionary<Type, SubtitleKind> ByType;

    static SubtitleKind()
    {
        // Двоичным форматам нужны кодировки DOS, а в .NET их сначала подключают.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // EBU STL и телетекст двоичные: текста у них нет, поэтому сохранить в них нельзя.
        ByType = SubtitleFormat.AllSubtitleFormats
            .Where(f => f is not (Ebu or DvbTeletext))
            .Select(f => new SubtitleKind(f))
            .ToDictionary(k => k.Format.GetType());
        SubRip = ByType[typeof(SubRip)];
        Ass = ByType[typeof(AdvancedSubStationAlpha)];
        Ssa = ByType[typeof(SubStationAlpha)];
        WebVtt = ByType[typeof(WebVTT)];
        Ttml = ByType[typeof(TimedText10)];
        MicroDvd = ByType[typeof(MicroDvd)];
        Sami = ByType[typeof(Sami)];
        Common = [SubRip, Ass, WebVtt, Ttml, MicroDvd, Sami];
        All =
        [
            .. Common,
            .. ByType.Values.Except(Common).Where(k => !k.IsNameless).OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase),
        ];
        Extensions = SubtitleFormat.AllSubtitleFormats
            .Concat(SubtitleFormat.GetBinaryFormats(false))
            .Concat(SubtitleFormat.GetTextOtherFormats())
            .SelectMany(f => f.AlternateExtensions.Append(f.Extension))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private SubtitleKind(SubtitleFormat format)
    {
        Format = format;
        // Сравниваем сам тип: от TimedText10 унаследованы EBU-TT, IMSC и другие.
        var type = format.GetType();
        Name = type == typeof(AdvancedSubStationAlpha) ? "Advanced SubStation Alpha"
            : type == typeof(SubStationAlpha) ? "SubStation Alpha"
            : type == typeof(TimedText10) ? "Timed Text (TTML)"
            : format.Name;
        Extension = type == typeof(TimedText10) ? ".ttml" : format.Extension;
    }

    public static SubtitleKind SubRip { get; }
    public static SubtitleKind Ass { get; }
    public static SubtitleKind Ssa { get; }
    public static SubtitleKind WebVtt { get; }
    public static SubtitleKind Ttml { get; }
    public static SubtitleKind MicroDvd { get; }
    public static SubtitleKind Sami { get; }

    /// <summary>Самые нужные форматы.</summary>
    public static IReadOnlyList<SubtitleKind> Common { get; }

    /// <summary>Все форматы с названием: сначала самые нужные, затем по алфавиту.</summary>
    public static IReadOnlyList<SubtitleKind> All { get; }

    /// <summary>Расширения файлов, в которых бывают субтитры, с точкой.</summary>
    public static IReadOnlySet<string> Extensions { get; }

    public string Name { get; }

    /// <summary>Расширение с точкой.</summary>
    public string Extension { get; }

    /// <summary>Время записано номерами кадров: без частоты кадров его не узнать.</summary>
    public bool IsFrameBased => Format.IsFrameBased;

    internal SubtitleFormat Format { get; }

    /// <summary>Внутри есть стили и теги ASS: шрифты, цвета, положение.</summary>
    public bool HasAssTags => this == Ass || this == Ssa;

    /// <summary>Строку можно поставить на одно из девяти мест картинки.</summary>
    public bool HoldsZone => HoldsPoint || this == WebVtt || this == Ttml;

    /// <summary>Строку можно поставить в любую точку картинки.</summary>
    public bool HoldsPoint => this == SubRip || HasAssTags;

    // Форматы, у которых нет названия, libse только читает: «Unknown 41».
    private bool IsNameless => Name.StartsWith("Unknown ", StringComparison.Ordinal);

    public override string ToString() => Name;

    /// <summary>
    /// Разборщик без следов прошлой работы. Некоторые форматы libse помнят последнюю строку
    /// предыдущего файла и вставляют её в следующий.
    /// </summary>
    internal SubtitleFormat NewFormat() => Fresh(Format);

    internal static SubtitleFormat Fresh(SubtitleFormat format) => (SubtitleFormat)Activator.CreateInstance(format.GetType())!;

    /// <returns>null, если сохранить в таком формате нельзя.</returns>
    internal static SubtitleKind? Of(SubtitleFormat format) => ByType.GetValueOrDefault(format.GetType());
}
