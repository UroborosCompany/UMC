// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;

namespace UMC.Core.Subtitles;

/// <summary>Цвет в том виде, в каком его понимает ASS: три числа от 0 до 255.</summary>
public readonly record struct AssColor(byte R, byte G, byte B)
{
    public static readonly AssColor White = new(255, 255, 255);
    public static readonly AssColor Black = new(0, 0, 0);

    /// <summary>Как цвет записан в файле: сначала прозрачность, потом синий, зелёный и красный.</summary>
    /// <param name="opacity">1 — совсем непрозрачный, 0 — невидимый.</param>
    public string ToAss(double opacity = 1) => $"&H{Alpha(opacity):X2}{B:X2}{G:X2}{R:X2}";

    /// <summary>Как цвет показывается человеку: «#rrggbb».</summary>
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Прозрачность в записи ASS: 00 — видно, FF — не видно совсем.</summary>
    public static byte Alpha(double opacity) =>
        (byte)Math.Round(Math.Clamp(1 - opacity, 0, 1) * 255, MidpointRounding.AwayFromZero);

    /// <summary>Первый байт записи ASS — прозрачность. У записи без неё цвет непрозрачный.</summary>
    public static byte AlphaOf(string? text)
    {
        var value = (text ?? "").Trim().Trim('&').TrimStart('H', 'h');
        return value.Length == 8 && byte.TryParse(value[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var alpha)
            ? alpha
            : (byte)0;
    }

    /// <summary>Разбирает «&amp;HAABBGGRR», «&amp;HBBGGRR», «#rrggbb» или «#rgb».</summary>
    /// <returns>null, если это не цвет.</returns>
    public static AssColor? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();
        if (value.StartsWith('#'))
        {
            var digits = value[1..];
            if (digits.Length == 3)
            {
                digits = string.Concat(digits.Select(c => new string(c, 2)));
            }

            return digits.Length == 6 && uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
                ? new AssColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
                : null;
        }

        // Цвет ASS записан задом наперёд: синий, зелёный, красный, и перед ними прозрачность.
        value = value.Trim('&', 'H', 'h');
        if (value.Length is not (6 or 8) ||
            !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bgr))
        {
            return null;
        }

        return new AssColor((byte)(bgr & 0xFF), (byte)((bgr >> 8) & 0xFF), (byte)((bgr >> 16) & 0xFF));
    }

    public override string ToString() => ToHex();
}

/// <summary>Как переносятся длинные строки.</summary>
public enum AssWrap
{
    /// <summary>Как лучше: сначала по словам, длинное слово — по буквам.</summary>
    Smart = 0,

    /// <summary>Только по словам: длинное слово выйдет за поля.</summary>
    Words = 1,

    /// <summary>Не переносить совсем.</summary>
    None = 2,
}

/// <summary>Как выглядит строка субтитров в формате ASS.</summary>
/// <param name="Name">Название стиля. По нему строка и выбирает оформление.</param>
/// <param name="Font">Гарнитура: имя шрифта, как в системе.</param>
/// <param name="Size">Размер букв в точках при высоте кадра 288.</param>
/// <param name="Spacing">Межбуквенное расстояние в точках: больше — буквы реже.</param>
/// <param name="Width">Ширина букв в процентах: 100 — обычная, 90 — уже, 110 — шире.</param>
/// <param name="Primary">Цвет самих букв.</param>
/// <param name="Secondary">Цвет непропетого в караоке.</param>
/// <param name="Outline">Цвет обводки.</param>
/// <param name="Shadow">Цвет тени, а у стиля в рамке — цвет самой рамки.</param>
/// <param name="OutlineWidth">Толщина обводки в точках; 0 — без обводки.</param>
/// <param name="Blur">Размытие обводки в точках; 0 — резкая.</param>
/// <param name="ShadowOffset">Сдвиг тени в точках; 0 — без тени.</param>
/// <param name="Opacity">Непрозрачность букв: 1 — видно, 0 — не видно.</param>
/// <param name="Alignment">Место на кадре числами 1–9, как на цифровой клавиатуре: 2 — снизу по центру, 8 — сверху по центру.</param>
/// <param name="MarginLeft">Поле слева в точках при высоте кадра 288.</param>
/// <param name="MarginRight">Поле справа.</param>
/// <param name="MarginVertical">Поле от края, к которому прижат текст.</param>
/// <param name="Boxed">Буквы стоят в полупрозрачной рамке, как в интервью.</param>
/// <param name="Wrap">Как переносятся длинные строки.</param>
public sealed record AssStyle(
    string Name = "Default",
    string Font = "Arial",
    double Size = 24,
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    double Spacing = 0,
    double Width = 100,
    AssColor Primary = default,
    AssColor Secondary = default,
    AssColor Outline = default,
    AssColor Shadow = default,
    double OutlineWidth = 2,
    double Blur = 0,
    double ShadowOffset = 1,
    double Opacity = 1,
    int Alignment = 2,
    int MarginLeft = 20,
    int MarginRight = 20,
    int MarginVertical = 20,
    bool Boxed = false,
    AssWrap Wrap = AssWrap.Smart)
{
    /// <summary>Всё по умолчанию: белые буквы с чёрной обводкой снизу по центру.</summary>
    public static AssStyle Basic { get; } = new(Primary: AssColor.White, Secondary: AssColor.White, Outline: AssColor.Black, Shadow: AssColor.Black);

    /// <summary>Строка для раздела стилей: «Style: Default,Arial,24,…».</summary>
    public string ToLine()
    {
        var fields = new List<string>
        {
            Name.Replace(',', ' '),
            Font.Replace(',', ' '),
            Number(Size),
            Primary.ToAss(Opacity),
            Secondary.ToAss(Opacity),
            Outline.ToAss(),
            Shadow.ToAss(Boxed ? 0.45 : 0.6),
            Bold ? "-1" : "0",
            Italic ? "-1" : "0",
            Underline ? "-1" : "0",
            "0",
            Number(Width),
            "100",
            Number(Spacing),
            "0",
            Boxed ? "3" : "1",
            Number(OutlineWidth),
            Number(ShadowOffset),
            Math.Clamp(Alignment, 1, 9).ToString(CultureInfo.InvariantCulture),
            MarginLeft.ToString(CultureInfo.InvariantCulture),
            MarginRight.ToString(CultureInfo.InvariantCulture),
            MarginVertical.ToString(CultureInfo.InvariantCulture),
            "1",
        };
        return "Style: " + string.Join(',', fields);
    }

    /// <summary>Разбирает строку «Style: …» из файла.</summary>
    /// <returns>null, если строка не про стиль или в ней не хватает полей.</returns>
    public static AssStyle? Parse(string? line)
    {
        if (line is null)
        {
            return null;
        }

        var text = line.Trim();
        var colon = text.IndexOf(':');
        if (colon < 0 || !text[..colon].Trim().Equals("Style", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var fields = text[(colon + 1)..].Split(',');
        if (fields.Length < 19)
        {
            return null;
        }

        return new AssStyle(
            Name: Field(0).Length > 0 ? Field(0) : "Default",
            Font: Field(1).Length > 0 ? Field(1) : "Arial",
            Size: NumberAt(2, 24),
            Primary: AssColor.Parse(fields[3]) ?? AssColor.White,
            // Прозрачность букв живёт в первом байте цвета: FF — не видно совсем.
            Opacity: 1 - AssColor.AlphaOf(fields[3]) / 255d,
            Secondary: AssColor.Parse(fields[4]) ?? AssColor.White,
            Outline: AssColor.Parse(fields[5]) ?? AssColor.Black,
            Shadow: AssColor.Parse(fields[6]) ?? AssColor.Black,
            Bold: IsOn(fields[7]),
            Italic: IsOn(fields[8]),
            Underline: IsOn(fields[9]),
            Width: NumberAt(11, 100),
            Spacing: NumberAt(13, 0),
            Boxed: fields[15] == "3",
            OutlineWidth: NumberAt(16, 2),
            ShadowOffset: NumberAt(17, 1),
            Alignment: (int)NumberAt(18, 2),
            MarginLeft: (int)NumberAt(19, 20),
            MarginRight: (int)NumberAt(20, 20),
            MarginVertical: (int)NumberAt(21, 20));

        string Field(int index) => index < fields.Length ? fields[index].Trim() : "";

        double NumberAt(int index, double fallback) =>
            index < fields.Length && double.TryParse(fields[index].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : fallback;
    }

    /// <summary>Стили из файла. Если их там нет — один обычный.</summary>
    public static IReadOnlyList<AssStyle> Read(string ass)
    {
        List<AssStyle> styles = [];
        foreach (var line in ass.ReplaceLineEndings("\n").Split('\n'))
        {
            if (Parse(line) is { } style)
            {
                styles.Add(style);
            }
        }

        return styles.Count > 0 ? styles : [Basic];
    }

    public override string ToString() => Name;

    /// <summary>Число так, как его понимает ASS: с точкой, без лишних нулей.</summary>
    internal static string Number(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static bool IsOn(string field) =>
        field.Trim() is var value && value is not ("" or "0") && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

}

/// <summary>Готовые наборы стилей — по одному на каждый случай.</summary>
public static class AssPresets
{
    /// <summary>«Кино»: светлые буквы без жирности, тонкая обводка, чуть выше низа кадра.</summary>
    public static AssStyle Cinema { get; } = AssStyle.Basic with
    {
        Name = "Кино",
        Font = "PT Sans",
        Size = 26,
        Spacing = 0.6,
        Primary = new AssColor(244, 240, 230),
        OutlineWidth = 2.4,
        ShadowOffset = 1.2,
        MarginVertical = 32,
    };

    /// <summary>«Новости»: жирные буквы снизу, обводка потолще — читается на любом фоне.</summary>
    public static AssStyle News { get; } = AssStyle.Basic with
    {
        Name = "Новости",
        Font = "Arial",
        Size = 22,
        Bold = true,
        OutlineWidth = 2.8,
        ShadowOffset = 0,
        MarginVertical = 22,
    };

    /// <summary>«Интервью»: буквы в полупрозрачной рамке, без обводки.</summary>
    public static AssStyle Interview { get; } = AssStyle.Basic with
    {
        Name = "Интервью",
        Font = "Georgia",
        Size = 21,
        Primary = new AssColor(255, 255, 255),
        Outline = AssColor.Black,
        OutlineWidth = 0,
        ShadowOffset = 4,
        Boxed = true,
        MarginVertical = 26,
    };

    /// <summary>«Для соцсетей»: крупные жёлтые буквы сверху по центру — там, где их не закрывают кнопки.</summary>
    public static AssStyle Social { get; } = AssStyle.Basic with
    {
        Name = "Для соцсетей",
        Font = "Arial Black",
        Size = 30,
        Bold = true,
        Primary = new AssColor(255, 226, 92),
        OutlineWidth = 3.4,
        ShadowOffset = 0,
        Alignment = 8,
        MarginVertical = 34,
    };

    /// <summary>«Караоке»: непропетое — белое, пропетое — зелёное, толстая обводка.</summary>
    public static AssStyle Karaoke { get; } = AssStyle.Basic with
    {
        Name = "Караоке",
        Font = "Arial",
        Size = 28,
        Bold = true,
        Primary = new AssColor(69, 184, 131),
        Secondary = AssColor.White,
        OutlineWidth = 3,
        ShadowOffset = 1.5,
        MarginVertical = 30,
    };

    /// <summary>Все наборы по порядку, как на экране.</summary>
    public static IReadOnlyList<AssStyle> All { get; } = [Cinema, News, Interview, Social, Karaoke];
}

/// <summary>Файл ASS целиком: заголовок, стили и строки.</summary>
public static class AssWriter
{
    /// <summary>Высота кадра, к которой относятся размеры и отступы стиля. Так у всех файлов ASS.</summary>
    public const int Height = 288;

    /// <summary>Ширина кадра, к которой относятся размеры и отступы стиля.</summary>
    public const int Width = 384;

    private const string StyleFormat =
        "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, " +
        "Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, " +
        "Alignment, MarginL, MarginR, MarginV, Encoding";

    private const string EventFormat = "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text";

    /// <summary>Собирает файл целиком.</summary>
    /// <param name="styles">Все стили файла; строки ссылаются на них по названию.</param>
    /// <param name="chosen">Какой стиль поставить строкам без своего.</param>
    /// <param name="title">Название внутри файла.</param>
    /// <param name="karaoke">Разложить строки по слогам для подсветки.</param>
    public static string Build(
        IEnumerable<SubtitleLine> lines,
        IEnumerable<AssStyle> styles,
        AssStyle? chosen = null,
        string title = "UrosMovieCore",
        bool karaoke = false)
    {
        var list = styles.ToList();
        if (list.Count == 0)
        {
            list.Add(chosen ?? AssStyle.Basic);
        }

        chosen ??= list[0];
        if (!list.Contains(chosen))
        {
            list.Insert(0, chosen);
        }

        var wrap = (int)chosen.Wrap;
        var text = new StringBuilder();
        text.AppendLine("[Script Info]");
        text.AppendLine($"Title: {title.ReplaceLineEndings(" ")}");
        text.AppendLine("ScriptType: v4.00+");
        text.AppendLine($"WrapStyle: {wrap}");
        text.AppendLine($"PlayResX: {Width}");
        text.AppendLine($"PlayResY: {Height}");
        text.AppendLine("ScaledBorderAndShadow: yes");
        text.AppendLine();
        text.AppendLine("[V4+ Styles]");
        text.AppendLine(StyleFormat);
        foreach (var style in list)
        {
            text.AppendLine(style.ToLine());
        }

        text.AppendLine();
        text.AppendLine("[Events]");
        text.AppendLine(EventFormat);
        foreach (var line in lines)
        {
            text.AppendLine(Event(line, chosen, karaoke));
        }

        return text.ToString();
    }

    /// <summary>Файл только со стилями, без строк: так делятся оформлением между проектами.</summary>
    public static string StyleFile(IEnumerable<AssStyle> styles, string title = "UrosMovieCore") =>
        Build([], styles, chosen: null, title);

    /// <summary>Время так, как его пишут в ASS: часы, минуты, секунды и сотые.</summary>
    public static string Clock(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        var hours = (int)time.TotalHours;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{hours}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 10:00}");
    }

    /// <summary>Текст строки в том виде, в каком его понимает ASS: переносы строки — «\N», разметку не трогаем.</summary>
    public static string Escape(string text) => text.ReplaceLineEndings("\n").Replace("\n", "\\N", StringComparison.Ordinal);

    /// <summary>Раскладывает строку по словам, чтобы подсвечивать её по мере произнесения.</summary>
    /// <param name="text">Текст без разметки.</param>
    /// <param name="duration">Сколько строка на экране.</param>
    public static string Sing(string text, TimeSpan duration)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return text;
        }

        // Время в теге считается сотыми: делим поровну, остаток отдаём последнему слову.
        var total = Math.Max(1, (int)Math.Round(duration.TotalMilliseconds / 10, MidpointRounding.AwayFromZero));
        var each = Math.Max(1, total / words.Length);
        var sung = new StringBuilder();
        for (var i = 0; i < words.Length; i++)
        {
            var share = i == words.Length - 1 ? Math.Max(1, total - each * (words.Length - 1)) : each;
            if (i > 0)
            {
                sung.Append(' ');
            }

            sung.Append("{\\k").Append(share.ToString(CultureInfo.InvariantCulture)).Append('}').Append(words[i]);
        }

        return sung.ToString();
    }

    private static string Event(SubtitleLine line, AssStyle style, bool karaoke)
    {
        var text = line.Text;
        text = karaoke && !text.Contains("\\k", StringComparison.Ordinal)
            ? Sing(SubtitleLine.Tags().Replace(text, ""), line.Duration)
            : Escape(text);

        // Размытие обводки в стиле не задаётся — оно живёт в теге строки.
        if (style.Blur > 0)
        {
            text = $"{{\\blur{AssStyle.Number(style.Blur)}}}{text}";
        }

        var effect = "";
        return $"Dialogue: 0,{Clock(line.Start)},{Clock(line.End)},{style.Name.Replace(',', ' ')},,0,0,0,{effect},{text}";
    }
}
