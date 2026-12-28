// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.App.Resources;
using UMC.App.ViewModels;
using UMC.Core;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.Services;

/// <summary>Числа, размеры, кодеки и языки в том виде, в каком их видит пользователь.</summary>
public static class Texts
{
    private static readonly Dictionary<(string Culture, string Code), string> LanguageNames = [];

    private static readonly string[] Languages =
    [
        "rus", "eng", "ukr", "bel", "kaz", "deu", "fra", "spa", "ita", "por", "pol", "ces", "slk", "bul", "srp", "hrv", "ron", "hun",
        "ell", "tur", "ara", "heb", "fas", "hin", "jpn", "kor", "zho", "vie", "tha", "ind", "swe", "nor", "dan", "fin", "nld", "est",
        "lav", "lit", "hye", "kat", "aze", "uzb",
    ];

    // В MKV встречаются старые «библиографические» коды языков, которых .NET не знает.
    private static readonly Dictionary<string, string> OldLanguageCodes = new()
    {
        ["alb"] = "sq",
        ["arm"] = "hy",
        ["baq"] = "eu",
        ["bur"] = "my",
        ["chi"] = "zh",
        ["cze"] = "cs",
        ["dut"] = "nl",
        ["fre"] = "fr",
        ["geo"] = "ka",
        ["ger"] = "de",
        ["gre"] = "el",
        ["ice"] = "is",
        ["mac"] = "mk",
        ["may"] = "ms",
        ["per"] = "fa",
        ["rum"] = "ro",
        ["slo"] = "sk",
        ["tib"] = "bo",
        ["wel"] = "cy",
    };

    public static string Fill(string format, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, format, values);

    public static string Number(double value) => Math.Round(value).ToString("N0", CultureInfo.CurrentCulture);

    public static string Size(double bytes)
    {
        var megabytes = bytes / 1048576;
        return megabytes >= 1000 ? Fill(Strings.SizeGb, (megabytes / 1024).ToString("0.00", CultureInfo.CurrentCulture))
            : megabytes < 0.1 ? Fill(Strings.SizeKb, Math.Ceiling(bytes / 1024).ToString("0", CultureInfo.CurrentCulture))
            : Fill(Strings.SizeMb, megabytes.ToString(megabytes >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture));
    }

    /// <summary>Время на шкале: 24:10 или 1:18:05.</summary>
    public static string Clock(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);

    /// <summary>Сколько что-то займёт: «1 мин 16 с».</summary>
    public static string Length(TimeSpan time)
    {
        var seconds = Math.Max(1, (int)Math.Round(time.TotalSeconds));
        var text = seconds switch
        {
            < 60 => Fill(Strings.Seconds, seconds),
            < 600 when seconds % 60 != 0 => Fill(Strings.MinutesSeconds, seconds / 60, seconds % 60),
            < 3600 => Fill(Strings.Minutes, Math.Min(59, (int)Math.Round(seconds / 60.0))),
            _ => Fill(Strings.HoursMinutes, seconds / 3600, seconds % 3600 / 60),
        };
        // Неразрывный пробел: число не должно отрываться от единицы.
        return text.Replace(' ', '\u00A0');
    }

    public static string Rate(double kbps) => kbps >= 1000
        ? Fill(Strings.RateMbit, (kbps / 1000).ToString("0.#", CultureInfo.CurrentCulture))
        : Fill(Strings.RateKbit, Math.Round(kbps));

    public static string Percent(double fraction) => $"{Math.Floor(fraction * 100)} %";

    /// <summary>«файл», «файла» или «файлов».</summary>
    public static string Files(int count) => Form(Strings.FilesForms, count);

    /// <summary>«Фильм.mkv» или «Фильм.mkv и ещё 2».</summary>
    public static string Names(IReadOnlyList<string> names) =>
        names.Count == 1 ? names[0] : Fill(Strings.ExistsMore, names[0], names.Count - 1);

    /// <param name="all">Формы через черту: «строка|строки|строк».</param>
    public static string Form(string all, int count)
    {
        var forms = all.Split('|');
        if (forms.Length == 2)
        {
            return forms[count == 1 ? 0 : 1];
        }

        var (tens, ones) = (count % 100, count % 10);
        return forms[tens is > 10 and < 20 ? 2 : ones == 1 ? 0 : ones is > 1 and < 5 ? 1 : 2];
    }

    public static string Name(Container container) => container switch
    {
        Container.WebM => "WebM",
        Container.ThreeGp => "3GP",
        Container.Opus => "Opus",
        _ => container.ToString().ToUpperInvariant(),
    };

    public static string Name(VideoCodec codec) => Codec(ContainerRules.SourceName(codec));

    public static string Name(AudioCodec codec) => Codec(ContainerRules.SourceName(codec));

    public static string Name(VideoDevice device) => device switch
    {
        VideoDevice.Nvidia => "NVIDIA",
        VideoDevice.Amd => "AMD",
        VideoDevice.Intel => "Intel",
        _ => Strings.Processor,
    };

    /// <summary>Для чего нужен формат.</summary>
    public static string Hint(Container container) => container switch
    {
        Container.Mp4 => Strings.FormatMp4Hint,
        Container.Mkv => Strings.FormatMkvHint,
        Container.Mov => Strings.FormatMovHint,
        Container.WebM => Strings.FormatWebMHint,
        Container.Avi => Strings.FormatAviHint,
        Container.Ts => Strings.FormatTsHint,
        Container.M4v => Strings.FormatM4vHint,
        Container.Wmv => Strings.FormatWmvHint,
        Container.Mpg => Strings.FormatMpgHint,
        Container.Vob => Strings.FormatVobHint,
        Container.M2ts => Strings.FormatM2tsHint,
        Container.Flv => Strings.FormatFlvHint,
        Container.F4v => Strings.FormatF4vHint,
        Container.ThreeGp => Strings.Format3gpHint,
        Container.Ogv => Strings.FormatOgvHint,
        Container.Gif => Strings.FormatGifHint,
        Container.Mp3 => Strings.FormatMp3Hint,
        Container.M4a => Strings.FormatM4aHint,
        Container.Flac => Strings.FormatFlacHint,
        Container.Wav => Strings.FormatWavHint,
        Container.Ogg => Strings.FormatOggHint,
        Container.Opus => Strings.FormatOpusHint,
        Container.Wma => Strings.FormatWmaHint,
        _ => Strings.FormatAc3Hint,
    };

    /// <summary>Привычное название кодека вместо имени из FFmpeg.</summary>
    public static string Codec(string name) => name switch
    {
        "h264" => "H.264",
        "hevc" => "H.265",
        "vc1" => "VC-1",
        "wmv1" or "wmv2" or "wmv3" => "WMV",
        "mpeg4" or "msmpeg4v3" or "msmpeg4v2" => "MPEG-4",
        "mpeg2video" => "MPEG-2",
        "mpeg1video" => "MPEG-1",
        "dvvideo" => "DV",
        "prores" => "ProRes",
        "theora" => "Theora",
        "ac3" => "AC-3",
        "eac3" => "E-AC-3",
        "opus" => "Opus",
        "vorbis" => "Vorbis",
        "wmav1" or "wmav2" or "wmapro" or "wmalossless" => "WMA",
        "truehd" => "TrueHD",
        "subrip" => "SRT",
        "ssa" => "ASS",
        "webvtt" => "WebVTT",
        "mov_text" or "text" => Strings.TextFormat,
        "hdmv_pgs_subtitle" => "PGS",
        "dvd_subtitle" => "VobSub",
        "dvb_subtitle" => "DVB",
        _ when name.StartsWith("pcm_", StringComparison.Ordinal) => "PCM",
        _ => name.ToUpperInvariant(),
    };

    /// <summary>Вид файла по расширению: MKV, WebM…</summary>
    public static string FileKind(string path)
    {
        var extension = Path.GetExtension(path).TrimStart('.');
        return extension.Equals("webm", StringComparison.OrdinalIgnoreCase) ? "WebM" : extension.ToUpperInvariant();
    }

    /// <summary>1080p, 4K… Широкое кино 1920×800 — тоже 1080p.</summary>
    public static string Resolution(int width, int height)
    {
        var lines = Math.Max(Math.Min(width, height), Math.Max(width, height) * 9 / 16.0);
        int[] known = [2160, 1440, 1080, 720];
        var near = Array.Find(known, k => Math.Abs(lines - k) <= k * 0.06);
        return near == 2160 ? "4K" : $"{(near > 0 ? near : Math.Min(width, height))}p";
    }

    public static string Channels(int? count) => count switch
    {
        null => "",
        6 => "5.1",
        8 => "7.1",
        _ => $"{count}.0",
    };

    public static string FrameRate(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>«русский», «английский»; null, если язык не указан.</summary>
    public static string? Language(string? code)
    {
        if (code is null or "" or "und" or "mis" or "zxx")
        {
            return null;
        }

        if (!LanguageNames.TryGetValue((CultureInfo.CurrentUICulture.Name, code), out var name))
        {
            var wanted = OldLanguageCodes.GetValueOrDefault(code, code);
            var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures).FirstOrDefault(c =>
                c.TwoLetterISOLanguageName == wanted || c.ThreeLetterISOLanguageName == wanted || c.Name == wanted);
            LanguageNames[(CultureInfo.CurrentUICulture.Name, code)] = name = culture?.DisplayName is { Length: > 0 } found
                ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? found.ToLower(CultureInfo.CurrentCulture) : found
                : code;
        }

        return name;
    }

    /// <summary>Выбор языка дорожки.</summary>
    /// <param name="code">Код из трёх букв; null — не указан.</param>
    public static Picker LanguagePicker(string? code)
    {
        // У одного языка бывает два кода: «fre» и «fra». Сравниваем названия.
        var known = Languages.FirstOrDefault(l => Language(l) == Language(code)) ?? (Language(code) is null ? null : code);
        return new Picker(
            [
                new Choice(null, Strings.LanguageNone),
                .. Languages.Append(known).OfType<string>().Distinct()
                    .Select(l => new Choice(l, Capital(Language(l) ?? l)))
                    .OrderBy(c => c.Text, StringComparer.CurrentCulture),
            ],
            known);
    }

    public static string Capital(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    /// <summary>Что в дорожке: «1920×1080, 24 к/с» или «AAC 5.1, 384 кбит/с».</summary>
    public static string Details(MediaTrack track) => track.Kind switch
    {
        TrackKind.Video => Join(
            track.Width is null ? null : $"{track.Width}×{track.Height}",
            track.FrameRate is { } rate ? Fill(Strings.Fps, FrameRate(rate)) : null,
            track.IsHdr ? "HDR" : null),
        TrackKind.Audio => Join(
            $"{Codec(track.Codec)} {Channels(track.Channels)}".Trim(),
            track.BitRate is { } bits ? Fill(Strings.RateKbit, Math.Round(bits / 1000.0)) : null,
            track.Title),
        _ => Join(Codec(track.Codec), track.Title),
    };

    public static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Время с миллисекундами, как в субтитрах: 00:00:01,120.</summary>
    public static string TimeCode(TimeSpan time) =>
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{time.Milliseconds:000}";

    /// <summary>Сдвиг времени со знаком: +00:00:01,120 или −00:00:00,500.</summary>
    public static string Signed(TimeSpan time) => (time < TimeSpan.Zero ? "−" : "+") + TimeCode(time.Duration());

    /// <summary>Место в видео: 00:21,600 или 1:18:05,040.</summary>
    public static string Position(TimeSpan time) =>
        Clock(time) + $"{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{time.Milliseconds:000}";

    /// <summary>Понимает «1:02:03,5», «2:03.5» и просто секунды.</summary>
    /// <returns>null, если это не время.</returns>
    public static TimeSpan? ParseTime(string text)
    {
        var parts = text.Trim().Replace(',', '.').Split(':');
        var seconds = 0.0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            seconds = (seconds * 60) + value;
        }

        return parts.Length <= 3 && seconds < 360000 ? TimeSpan.FromSeconds(seconds) : null;
    }

    /// <summary>«Windows-1251, кириллица».</summary>
    public static string Encoding(TextEncoding encoding) => $"{encoding.Name}, " + encoding.Encoding.CodePage switch
    {
        1251 or 866 or 20866 or 21866 or 10007 => Strings.LangCyrillic,
        1252 => Strings.LangWestern,
        1250 => Strings.LangCentral,
        1253 => Strings.LangGreek,
        1254 => Strings.LangTurkish,
        1255 => Strings.LangHebrew,
        1256 => Strings.LangArabic,
        1257 => Strings.LangBaltic,
        1258 => Strings.LangVietnamese,
        874 => Strings.LangThai,
        54936 => Strings.LangChinese,
        950 => Strings.LangTaiwan,
        932 or 51932 => Strings.LangJapanese,
        51949 or 949 => Strings.LangKorean,
        _ => Strings.LangAny,
    };

    /// <summary>Почему не открылся или не сохранился файл субтитров.</summary>
    public static string Error(Exception error) => error switch
    {
        SubtitleException { Error: SubtitleError.Pictures } => Strings.SubErrorPictures,
        SubtitleException { Error: SubtitleError.TooLarge } => Strings.SubErrorTooLarge,
        SubtitleException => Strings.SubErrorUnknown,
        FileNotFoundException or DirectoryNotFoundException => Strings.ErrorInputNotFound,
        UnauthorizedAccessException => Strings.ErrorAccessDenied,
        _ when FileErrors.IsDiskFull(error) => Strings.ErrorDiskFull,
        _ when FileErrors.IsBusy(error) => Strings.ErrorFileBusy,
        _ => error.Message,
    };

    public static string Error(ConversionError error) => error switch
    {
        ConversionError.InputNotFound => Strings.ErrorInputNotFound,
        ConversionError.InputDamaged => Strings.ErrorInputDamaged,
        ConversionError.OutputIsInput => Strings.ErrorOutputIsInput,
        ConversionError.OutputExists => Strings.ErrorOutputExists,
        ConversionError.AccessDenied => Strings.ErrorAccessDenied,
        ConversionError.DiskFull => Strings.ErrorDiskFull,
        ConversionError.EncoderFailed => Strings.ErrorEncoderFailed,
        ConversionError.TrackNotSupported => Strings.ErrorTrackNotSupported,
        _ => Strings.ErrorUnknown,
    };
}
