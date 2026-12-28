// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Стиль в списке с миниатюрой на настоящем кадре.</summary>
public sealed partial class StyleChoice(AssStyle style, IRelayCommand choose) : ObservableObject
{
    public AssStyle Style { get; } = style;
    public IRelayCommand Choose { get; } = choose;
    public string Name => Style.Name;

    /// <summary>Кадр видео; пока его нет, миниатюра просто тёмная.</summary>
    [ObservableProperty]
    public partial Bitmap? Frame { get; set; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    /// <summary>Набор из нашего файла, а не встроенный: его можно убрать.</summary>
    [ObservableProperty]
    public partial bool IsMine { get; set; }
}

/// <summary>Образец цвета в списке.</summary>
/// <param name="Hex">Цвет, как его принято писать: «#rrggbb».</param>
public sealed record StyleSwatch(string Hex, IBrush Brush, bool IsCurrent, IRelayCommand Choose);

/// <summary>Стиль субтитров: как выглядят буквы в плеере и в готовом файле.</summary>
public sealed partial class SubtitlesViewModel
{
    // Палитра для букв, обводки и тени: чёрное, белое, жёлтое, зелёное и остальные частые цвета.
    private Bitmap? _styleFrame;

    private static readonly string[] Palette =
    [
        "#ffffff", "#000000", "#ffe25c", "#45b883", "#e8b04a", "#e2564a", "#4a9be2", "#a8b3ad",
    ];

    /// <summary>Готовые наборы и стили из файлов: кино, новости, интервью, для соцсетей, караоке.</summary>
    public ObservableCollection<StyleChoice> Styles { get; } = [];

    /// <summary>Есть ли из чего выбирать: миниатюры показываются, когда открыто видео.</summary>
    public bool HasStyles => Styles.Count > 0;

    public Knob StyleSize { get; private set; } = null!;
    public Knob StyleOutline { get; private set; } = null!;
    public Knob StyleBlur { get; private set; } = null!;
    public Knob StyleShadow { get; private set; } = null!;
    public Knob StyleOpacity { get; private set; } = null!;
    public Knob StyleSpacing { get; private set; } = null!;
    public Knob StyleWidth { get; private set; } = null!;
    public Knob StyleMarginSide { get; private set; } = null!;
    public Knob StyleMarginEdge { get; private set; } = null!;

    /// <summary>Название стиля: у своих наборов — своё, у обычного — подпись.</summary>
    public string StyleName => Style?.Name ?? Strings.SubStyleUsual;

    public string StyleFont
    {
        get => Style?.Font ?? AssStyle.Basic.Font;
        set => Change(style => value.Trim() is { Length: > 0 } font ? style with { Font = font } : style);
    }

    public bool IsStyleBold
    {
        get => Style?.Bold ?? false;
        set => Change(style => style with { Bold = value });
    }

    public bool IsStyleItalic
    {
        get => Style?.Italic ?? false;
        set => Change(style => style with { Italic = value });
    }

    public bool IsStyleUnderline
    {
        get => Style?.Underline ?? false;
        set => Change(style => style with { Underline = value });
    }

    public bool IsStyleBoxed
    {
        get => Style?.Boxed ?? false;
        set => Change(style => style with { Boxed = value });
    }

    /// <summary>Идёт подсветка слов по мере произнесения.</summary>
    public bool IsKaraoke
    {
        get => Style?.Name == AssPresets.Karaoke.Name;
        set
        {
            if (value)
            {
                Use(AssPresets.Karaoke);
            }
            else if (Style?.Name == AssPresets.Karaoke.Name)
            {
                Use(AssPresets.News);
            }
        }
    }

    /// <summary>Место на кадре: 1–9, как на цифровых клавишах.</summary>
    public IReadOnlyList<PlaceChoice> StylePlaces => StyleChoices();

    /// <summary>Как переносятся длинные строки.</summary>
    public Picker WrapPicker { get; private set; } = null!;

    public IReadOnlyList<StyleSwatch> TextColours => Swatches(style => style.Primary, (style, color) => style with { Primary = color });

    public IReadOnlyList<StyleSwatch> OutlineColours => Swatches(style => style.Outline, (style, color) => style with { Outline = color });

    public IReadOnlyList<StyleSwatch> ShadowColours => Swatches(style => style.Shadow, (style, color) => style with { Shadow = color });

    /// <summary>Обычный вид: белые буквы с чёрной обводкой снизу.</summary>
    [RelayCommand]
    private void UseUsual() => Use(null);

    [RelayCommand]
    private void UseStyle(AssStyle? style) => Use(style);

    partial void OnStyleChanged(AssStyle? value)
    {
        Player.CaptionStyle = value;
        _app.Settings.SubtitleStyle = value?.Name;
        _app.SaveSettings();
        ShowStyle();
    }

    /// <summary>Ползунки и подписи показывают то, что в выбранном стиле.</summary>
    private void ShowStyle()
    {
        var style = Style ?? AssStyle.Basic;
        // В списке подсвечен тот набор, который сейчас выбран.
        foreach (var choice in Styles)
        {
            choice.IsCurrent = choice.Style.Name == Style?.Name;
        }

        StyleSize.Show(style.Size);
        StyleOutline.Show(style.OutlineWidth);
        StyleBlur.Show(style.Blur);
        StyleShadow.Show(style.ShadowOffset);
        StyleOpacity.Show(style.Opacity * 100);
        StyleSpacing.Show(style.Spacing);
        StyleWidth.Show(style.Width);
        StyleMarginSide.Show(style.MarginLeft);
        StyleMarginEdge.Show(style.MarginVertical);
        WrapPicker.Show(style.Wrap);
        foreach (var name in (string[])
                 [
                     nameof(StyleName), nameof(StyleFont), nameof(IsStyleBold), nameof(IsStyleItalic), nameof(IsStyleUnderline),
                     nameof(IsStyleBoxed), nameof(IsKaraoke), nameof(StylePlaces), nameof(WrapPicker),
                     nameof(TextColours), nameof(OutlineColours), nameof(ShadowColours),
                 ])
        {
            OnPropertyChanged(name);
        }
    }

    private void Use(AssStyle? style)
    {
        Style = style;
        OnPropertyChanged(nameof(HasStyles));

        _app.Show(style is null ? Strings.SubStyleUsual : Texts.Fill(Strings.SubStyleChosen, style.Name));
    }

    /// <summary>Берёт стили из чужого .ass: у файла хорошее оформление, а тайминги свои.</summary>
    [RelayCommand]
    private async Task TakeStyles()
    {
        if (_app.Storage is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.SubStyleTake,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Strings.SubStyleFileKind) { Patterns = ["*.ass", "*.ssa"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        await TakeStylesAsync(path);
    }

    /// <summary>Забирает стили из файла: они встают в список рядом с готовыми наборами.</summary>
    public async Task<int> TakeStylesAsync(string path)
    {
        var text = await File.ReadAllTextAsync(path);
        var taken = AssStyle.Read(text);
        var added = 0;
        foreach (var style in taken)
        {
            if (Styles.Any(c => c.Style.Name == style.Name))
            {
                continue;
            }

            Styles.Add(MakeChoice(style, isMine: true));
            added++;
        }

        if (added > 0)
        {
            Style = taken[0];
            await LoadFrames();
        }

        _app.Show(added > 0 ? Texts.Fill(Strings.SubStyleTaken, added) : Strings.SubStyleTakenNone);
        return added;
    }

    /// <summary>Сохраняет выбранный стиль в файл, чтобы взять его на другом проекте.</summary>
    [RelayCommand]
    private async Task SaveStyle()
    {
        if (_app.Storage is not { } storage)
        {
            return;
        }

        var style = Style ?? AssStyle.Basic with { Name = Strings.SubStyleUsual };
        var picked = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.SubStyleSave,
            SuggestedFileName = style.Name + ".ass",
            DefaultExtension = "ass",
            FileTypeChoices = [new FilePickerFileType(Strings.SubStyleFileKind) { Patterns = ["*.ass"] }],
        });
        if (picked?.TryGetLocalPath() is { } path)
        {
            await SaveStylesAsync(path);
        }
    }

    /// <summary>Пишет выбранный стиль в файл.</summary>
    public async Task SaveStylesAsync(string path)
    {
        var style = Style ?? AssStyle.Basic;
        await File.WriteAllTextAsync(path, AssWriter.StyleFile([style]));
        _app.Show(Texts.Fill(Strings.SubStyleSaved, Path.GetFileName(path)));
    }

    /// <summary>Миниатюры: один кадр из открытого видео на все стили.</summary>
    private async Task LoadFrames()
    {
        if (VideoPath is not { } path || _styleFrame is not null)
        {
            foreach (var choice in Styles)
            {
                choice.Frame ??= _styleFrame;
            }

            return;
        }

        try
        {
            var media = await _app.Reader.ReadAsync(path, CancellationToken.None);
            _styleFrame = await _app.FrameAsync(media, (media.Duration ?? TimeSpan.Zero) * 0.4, 320);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            _styleFrame = null;
        }

        foreach (var choice in Styles)
        {
            choice.Frame = _styleFrame;
        }
    }

    private StyleChoice MakeChoice(AssStyle style, bool isMine) => new(
        style,
        new RelayCommand(() => Use(style)))
    {
        Frame = _styleFrame,
        IsCurrent = style.Name == Style?.Name,
        IsMine = isMine,
    };

    private void BuildStyles()
    {
        _styleFrame = null;
        Styles.Clear();
        foreach (var preset in AssPresets.All)
        {
            Styles.Add(MakeChoice(preset, isMine: false));
        }

        // Список собирается молча: при запуске программы сообщать не о чем.
        OnPropertyChanged(nameof(HasStyles));
        ShowStyle();
    }

    private void Change(Func<AssStyle, AssStyle> change)
    {
        var style = change(Style ?? AssStyle.Basic);
        if (style != Style)
        {
            Style = style;
        }
    }

    /// <summary>Ползунки и поля: каждое движение сразу видно в плеере.</summary>
    private void CreateStyle()
    {
        StyleSize = new Knob(Strings.SubStyleSize, 8, 96, 1, v => v.ToString("0", CultureInfo.CurrentCulture),
            v => Change(style => style with { Size = v }));
        StyleOutline = new Knob(Strings.SubStyleOutline, 0, 8, 0.2, v => v.ToString("0.0", CultureInfo.CurrentCulture),
            v => Change(style => style with { OutlineWidth = v }));
        StyleBlur = new Knob(Strings.SubStyleBlur, 0, 8, 0.5, v => v.ToString("0.0", CultureInfo.CurrentCulture),
            v => Change(style => style with { Blur = v }))
        {
            Hint = Strings.SubStyleBlurHint,
        };
        StyleShadow = new Knob(Strings.SubStyleShadow, 0, 12, 0.5, v => v.ToString("0.0", CultureInfo.CurrentCulture),
            v => Change(style => style with { ShadowOffset = v }));
        StyleOpacity = new Knob(Strings.SubStyleOpacity, 10, 100, 5, v => v.ToString("0", CultureInfo.CurrentCulture) + "%",
            v => Change(style => style with { Opacity = v / 100 }));
        StyleSpacing = new Knob(Strings.SubStyleSpacing, -5, 10, 0.5, v => v.ToString("0.0", CultureInfo.CurrentCulture),
            v => Change(style => style with { Spacing = v }))
        {
            Hint = Strings.SubStyleSpacingHint,
        };
        StyleWidth = new Knob(Strings.SubStyleWidth, 50, 150, 5, v => v.ToString("0", CultureInfo.CurrentCulture) + "%",
            v => Change(style => style with { Width = v }))
        {
            Hint = Strings.SubStyleWidthHint,
        };
        StyleMarginSide = new Knob(Strings.SubStyleMarginSide, 0, 96, 2, v => v.ToString("0", CultureInfo.CurrentCulture),
            v => Change(style => style with { MarginLeft = (int)v, MarginRight = (int)v }))
        {
            Hint = Strings.SubStyleMarginSideHint,
        };
        StyleMarginEdge = new Knob(Strings.SubStyleMarginEdge, 0, 96, 2, v => v.ToString("0", CultureInfo.CurrentCulture),
            v => Change(style => style with { MarginVertical = (int)v }))
        {
            Hint = Strings.SubStyleMarginEdgeHint,
        };
        WrapPicker = new Picker(
            [
                new Choice(AssWrap.Smart, Strings.SubStyleWrapSmart),
                new Choice(AssWrap.Words, Strings.SubStyleWrapWords),
                new Choice(AssWrap.None, Strings.SubStyleWrapNone),
            ],
            AssWrap.Smart,
            v => Change(style => style with { Wrap = (AssWrap)v! }));

        // Список стилей собираем последним: ему нужны готовые ползунки и список переносов.
        BuildStyles();
    }

    private IReadOnlyList<PlaceChoice> StyleChoices()
    {
        var zone = Style?.Alignment ?? AssStyle.Basic.Alignment;
        return
        [
            .. Zones.Select(number => new PlaceChoice(
                number,
                Strings.ResourceManager.GetString($"Place{number}", Strings.Culture)!,
                number == zone,
                new RelayCommand(() => Change(style => style with { Alignment = number })))),
        ];
    }

    private IReadOnlyList<StyleSwatch> Swatches(
        Func<AssStyle, AssColor> read,
        Func<AssStyle, AssColor, AssStyle> write)
    {
        var current = read(Style ?? AssStyle.Basic);
        return
        [
            .. Palette.Select(hex =>
            {
                var color = AssColor.Parse(hex)!.Value;
                var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
                return new StyleSwatch(hex, brush, color == current, new RelayCommand(() => Change(style => write(style, color))));
            }),
        ];
    }
}
