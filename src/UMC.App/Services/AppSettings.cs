// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.Montages;

namespace UMC.App.Services;

public enum AppTheme
{
    Dark,
    Light,

    /// <summary>Как в Windows.</summary>
    Auto,
}

public enum ExistingFile
{
    /// <summary>Добавить номер к имени.</summary>
    Number,
    Ask,
    Replace,
}

public enum AfterQueue
{
    Nothing,
    OpenFolder,
    Sleep,
    Shutdown,
}

/// <summary>Каким графиком показывать яркость кадра.</summary>
public enum ScopeView
{
    /// <summary>Волна: яркость по времени.</summary>
    Wave,

    /// <summary>Столбики: сколько пикселей каждой яркости.</summary>
    Bars,

    /// <summary>Круг: то же по кругу, роза яркости.</summary>
    Rose,

    /// <summary>Кольцо: та же роза одной замкнутой кривой.</summary>
    Ring,
}

/// <summary>Расположение панелей редактора субтитров.</summary>
public enum EditorLayout
{
    VideoRight,
    VideoLeft,
    NoWave,
    NoVideo,
}

public sealed class DeviceSettings
{
    public bool IsOn { get; set; } = true;

    /// <summary>Сколько задач дать устройству одновременно.</summary>
    public int Jobs { get; set; } = 1;
}

/// <summary>Свой набор эффектов монтажа, названный пользователем.</summary>
public sealed class EffectPreset
{
    public string Name { get; set; } = "";

    public ClipEffects Effects { get; set; } = ClipEffects.None;

    public double Speed { get; set; } = 1;
}

/// <summary>Настройки программы. Хранятся в settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>«ru» или «en»; null — по языку Windows: русский для русской, иначе английский.</summary>
    public string? Language { get; set; }

    public AppTheme Theme { get; set; }

    /// <summary>Папка для готовых файлов; null — рядом с исходным.</summary>
    public string? OutputFolder { get; set; }

    public ExistingFile IfExists { get; set; }
    public bool NotifyWhenFinished { get; set; } = true;

    /// <summary>Спрашивать GitHub о новой версии при каждом запуске.</summary>
    public bool CheckForUpdates { get; set; } = true;

    public Dictionary<VideoDevice, DeviceSettings> Devices { get; set; } = [];

    /// <summary>Какую видеокарту брать первой; null — ту, что свободна.</summary>
    public VideoDevice? PreferredCard { get; set; }

    public bool FallBackToCpu { get; set; } = true;

    /// <summary>Скорости, измеренные на этом компьютере. По ним считается время.</summary>
    public Dictionary<string, double> MeasuredSpeeds { get; set; } = [];

    // Правила для редактора субтитров.
    public double ShortestLineSeconds { get; set; } = 1;
    public int CharsPerSecond { get; set; } = 20;
    public int CharsPerLine { get; set; } = 42;

    /// <summary>Имя кодировки; null — как в исходном файле.</summary>
    public string? SubtitleEncoding { get; set; } = "UTF-8";

    public EditorLayout EditorLayout { get; set; }

    /// <summary>Доля ширины у таблицы, в процентах.</summary>
    public double EditorTableWidth { get; set; } = 50;

    /// <summary>Высота звуковой волны; null — по высоте окна.</summary>
    public double? EditorWaveHeight { get; set; }

    public int PlayerVolume { get; set; } = 70;

    // Орфография.
    /// <summary>Свои слова: имена, названия, термины — их проверка пропускает.</summary>
    public List<string> OwnWords { get; set; } = [];

    /// <summary>Папка со словарями .aff и .dic; null — папка dict рядом с программой.</summary>
    public string? DictionaryFolder { get; set; }

    // Субтитры-картинки.
    /// <summary>Языки распознавания Tesseract: «rus+eng» — русский и английский сразу.</summary>
    public string OcrLanguages { get; set; } = "rus+eng";

    // Перевод.
    /// <summary>Папка выбранной модели перевода; null — папка translate рядом с программой.</summary>
    public string? TranslateFolder { get; set; }

    // Монтаж.
    /// <summary>Расширенный режим: несколько дорожек.</summary>
    public bool MontageExtended { get; set; }

    /// <summary>Куски липнут к указателю, меткам и соседям.</summary>
    public bool MontageMagnet { get; set; } = true;

    /// <summary>Правка главной дорожки двигает всё, что стоит дальше.</summary>
    public bool MontageRipple { get; set; } = true;

    public bool MontageFiles { get; set; } = true;

    /// <summary>Делать лёгкие копии видео больше Full HD.</summary>
    public bool MontageLight { get; set; } = true;

    /// <summary>Сколько строк в кадре просмотра; null – программа решает сама.</summary>
    public int? MontageViewLines { get; set; }

    /// <summary>Высота дорожек; null – по их числу.</summary>
    public double? MontageHeight { get; set; }

    /// <summary>Свои пресеты эффектов монтажа.</summary>
    public List<EffectPreset> MontagePresets { get; set; } = [];

    /// <summary>Вид графиков в «Информации»: волна, столбики, круг или кольцо.</summary>
    public ScopeView MontageScopeView { get; set; } = ScopeView.Wave;

    /// <summary>Метки заперты: их нельзя ни убрать, ни переименовать.</summary>
    public bool MontageMarksLocked { get; set; }

    /// <summary>Стиль субтитров в редакторе: название набора, обычный — пусто.</summary>
    public string? SubtitleStyle { get; set; }

    public DeviceSettings For(VideoDevice device)
    {
        if (!Devices.TryGetValue(device, out var found))
        {
            Devices[device] = found = new DeviceSettings();
        }

        return found;
    }

    public CultureInfo Culture() => new(
        (Language ?? CultureInfo.InstalledUICulture.TwoLetterISOLanguageName) == "ru"
            ? "ru-RU"
            : "en-US");
}
