// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Монтаж целиком: ролик, список файлов и настройки.</summary>
public sealed record MontageProject(Montage Montage, MontageSettings Settings)
{
    /// <summary>Файлы из списка слева. Там могут быть и те, что ещё не поставили на дорожки.</summary>
    public IReadOnlyList<MediaInfo> Files { get; init; } = [];

    /// <summary>Работа шла в расширенном режиме.</summary>
    public bool IsExtended { get; init; }

    /// <summary>Каждый кусок сохраняется отдельным файлом.</summary>
    public bool IsSeparate { get; init; }

    /// <summary>Выбранная высота кадра; null – как у первого куска.</summary>
    public int? Lines { get; init; }

    /// <summary>Выбранное отношение ширины к высоте; null – как у первого куска.</summary>
    public double? Shape { get; init; }

    /// <summary>Где стоял указатель, в секундах.</summary>
    public double Position { get; init; }

    /// <summary>Файл проекта, которому принадлежит автоматически сохранённая копия.</summary>
    public string? Owner { get; init; }
}

/// <summary>Почему проект не открылся.</summary>
public enum ProjectError
{
    /// <summary>Это не проект UMC, или файл повреждён.</summary>
    Damaged,

    /// <summary>Проект сохранён более новой версией программы.</summary>
    Newer,
}

public sealed class ProjectException(ProjectError reason, Exception? inner = null) : Exception($"Cannot open project: {reason}", inner)
{
    public ProjectError Reason { get; } = reason;
}

/// <summary>
/// Файл проекта .umcp: обычный JSON. Сами видео в него не входят, хранятся только пути к ним: полный и от папки проекта,
/// поэтому папку с проектом и видео можно перенести целиком.
/// </summary>
public static partial class ProjectFile
{
    public const string Extension = ".umcp";
    private const int Version = 1;
    private const string Mark = "UMC";

    /// <summary>Записывает проект. Прежний файл заменяется, только когда новый записан полностью.</summary>
    public static async Task SaveAsync(MontageProject project, string path, CancellationToken cancellationToken = default)
    {
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path)!;
        var files = project.Files.Concat(project.Montage.Sources).Select(m => m.Path)
            .Concat(project.Montage.Watermark is { } mark ? [mark.Path] : []).Concat(project.Montage.LutFiles).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => new Entry(p, Path.GetRelativePath(folder, p))).ToList();
        var text = JsonSerializer.Serialize(new Content(Mark, Version, files, project), Options(null));
        Directory.CreateDirectory(folder);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, text, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Открывает проект.</summary>
    /// <param name="read">Читает файлы; вместо тех, что не открылись, – null.</param>
    /// <param name="find">Спрашивает, где теперь лежат пропавшие файлы: прежний путь → новый. Чего нет в ответе, то убирается из ролика.</param>
    /// <returns>Проект и файлы, которых в нём больше нет.</returns>
    public static async Task<(MontageProject Project, IReadOnlyList<string> Lost)> LoadAsync(
        string path,
        Func<IReadOnlyList<string>, Task<IReadOnlyList<MediaInfo?>>> read,
        Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>>? find = null,
        CancellationToken cancellationToken = default)
    {
        path = Path.GetFullPath(path);
        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        Header header;
        try
        {
            header = JsonSerializer.Deserialize<Header>(text, Options(null)) ?? throw new ProjectException(ProjectError.Damaged);
        }
        catch (JsonException e)
        {
            throw new ProjectException(ProjectError.Damaged, e);
        }

        if (header.Program != Mark || header.Files is null)
        {
            throw new ProjectException(ProjectError.Damaged);
        }

        if (header.Version > Version)
        {
            throw new ProjectException(ProjectError.Newer);
        }

        var folder = Path.GetDirectoryName(path)!;
        var places = header.Files.Where(f => !string.IsNullOrWhiteSpace(f?.Path)).DistinctBy(f => f.Path).ToDictionary(f => f.Path, f => Locate(f, folder));
        if (places.Where(p => p.Value is null).Select(p => p.Key).ToList() is { Count: > 0 } missing && find is not null)
        {
            foreach (var (was, now) in await find(missing).ConfigureAwait(false))
            {
                places[was] = now;
            }
        }

        // Картинку-знак как видео не читаем: проверяем только, что она на месте. Таблицу цвета прочитать и нельзя.
        var found = places.Where(p => p.Value is not null).Where(p => !IsTable(p.Value!)).ToList();
        var media = await read([.. found.Select(p => p.Value!)]).ConfigureAwait(false);
        var sources = found.Zip(media).Where(p => p.Second is not null).ToDictionary(p => p.First.Key, p => p.Second!);

        static bool IsTable(string path) => path.EndsWith(".cube", StringComparison.OrdinalIgnoreCase);

        MontageProject project;
        try
        {
            project = JsonSerializer.Deserialize<Content>(text, Options(sources))?.Project ?? throw new ProjectException(ProjectError.Damaged);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or NotSupportedException or OverflowException)
        {
            throw new ProjectException(ProjectError.Damaged, e);
        }

        var isMarkLost = false;
        var montage = Checked(project.Montage);
        if (montage.Watermark is { } picture)
        {
            var place = places.GetValueOrDefault(picture.Path) ?? (File.Exists(picture.Path) ? picture.Path : null);
            isMarkLost = place is null;
            montage = montage with { Watermark = place is null ? null : picture with { Path = place } };
        }

        // Свои таблицы цвета могли переехать вместе с проектом.
        List<string> lost = [.. project.Files.Concat(montage.Sources).Where(IsLost).Select(m => m.Path).Distinct()];
        var lostTables = new List<string>();
        montage = montage with
        {
            Clips = [.. montage.Clips.Select(Table)],
            Layers = [.. montage.Layers.Select(l => l with { Items = [.. l.Items.Select(i => i.Clip is null ? i : i with { Clip = Table(i.Clip) })] })],
        };
        lost.AddRange(lostTables);

        MontageClip Table(MontageClip clip)
        {
            var lut = clip.Effects.Lut;
            if (lut.Length == 0 || LutTables.IsBuiltIn(lut))
            {
                return clip;
            }

            var place = places.GetValueOrDefault(lut) ?? (File.Exists(lut) ? lut : null);
            if (place is null)
            {
                lostTables.Add(lut);
            }

            return clip with { Effects = clip.Effects with { Lut = place ?? "" } };
        }

        if (isMarkLost)
        {
            lost.Add(project.Montage.Watermark!.Path);
        }

        for (var i = montage.Clips.Count - 1; i >= 0; i--)
        {
            if (IsLost(montage.Clips[i].Source))
            {
                montage = montage.Take(i, isClosed: false);
            }
        }

        montage = montage with
        {
            Layers = [.. montage.Layers.Select(l => l with { Items = [.. l.Items.Where(i => i.Clip is null || !IsLost(i.Clip.Source))] })],
        };
        return (project with { Montage = montage, Files = [.. project.Files.Where(f => !IsLost(f)).DistinctBy(f => f.Path)] }, lost);
    }

    private static bool IsLost(MediaInfo media) => media.Tracks.Count == 0;

    private static string? Locate(Entry file, string folder)
    {
        if (File.Exists(file.Path))
        {
            return file.Path;
        }

        // Проект перенесли вместе с видео, возможно, с другого компьютера.
        var near = string.IsNullOrWhiteSpace(file.Near) ? "" : file.Near.Replace('\\', Path.DirectorySeparatorChar);
        foreach (var candidate in new[] { near, file.Path.Split('/', '\\')[^1] }.Where(c => c.Length > 0))
        {
            var path = Path.GetFullPath(Path.Combine(folder, candidate));
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Приводит числа к допустимым: файл могли поправить вручную.</summary>
    private static Montage Checked(Montage montage)
    {
        var id = 0;
        return montage with
        {
            Clips = [.. montage.Clips.Where(c => IsUsable(c, TrackKind.Video)).Select(Clip)],
            FadeIn = Range(montage.FadeIn, 0, 60),
            FadeOut = Range(montage.FadeOut, 0, 60),
            Watermark = montage.Watermark is { } mark ? mark with { Size = Math.Clamp(mark.Size, 1, 100), Opacity = Math.Clamp(mark.Opacity, 0, 100) } : null,
            Marks = [.. montage.Marks.Select(m => m with { At = Range(m.At, 0, 360000), Note = m.Note ?? "", Color = Color(m.Color, MontageMark.DefaultColor) }).OrderBy(m => m.At)],
            // Номера раздаём заново: по ним программа отличает куски друг от друга.
            Layers =
            [
                .. montage.Layers.Select(l => l with
                {
                    Id = ++id,
                    Name = l.Name ?? "",
                    Items =
                    [
                        .. (l.Items ?? []).Where(i => l.Kind == LayerKind.Text ? i.Text is not null
                                : i.Clip is not null && IsUsable(i.Clip, l.Kind == LayerKind.Video ? TrackKind.Video : TrackKind.Audio))
                            .Select(i => i with
                            {
                                Id = ++id,
                                At = Range(i.At, 0, 360000),
                                TextLength = Range(i.TextLength, 0.1, 36000),
                                FadeIn = Range(i.FadeIn, 0, 60),
                                FadeOut = Range(i.FadeOut, 0, 60),
                                Clip = i.Clip is null ? null : Clip(i.Clip),
                                Text = i.Text is null ? null : Caption(i.Text),
                                Frame = i.Frame is not { } f ? ItemFrame.Full
                                    : new ItemFrame(Math.Clamp(f.Size, 5, 400), Math.Clamp(f.X, -200, 200), Math.Clamp(f.Y, -200, 200), Math.Clamp(f.Opacity, 0, 100), Math.Clamp(f.Rotate, -180, 180)),
                            }).OrderBy(i => i.At),
                    ],
                }),
            ],
        };

        static bool IsUsable(MontageClip clip, TrackKind kind) => clip.Source is { } source && clip.Start >= TimeSpan.Zero && clip.End > clip.Start
            && (IsLost(source) || source.Tracks.Any(t => t.Kind == kind));

        static MontageClip Clip(MontageClip clip)
        {
            var effects = clip.Effects ?? ClipEffects.None;
            // Видео могли заменить более коротким.
            var end = clip.Source.Duration is { } length && length < clip.End ? length : clip.End;
            return clip with
            {
                End = end > clip.Start ? end : clip.Start + TimeSpan.FromSeconds(0.2),
                Speed = double.IsFinite(clip.Speed) ? Math.Clamp(clip.Speed, 0.25, 4) : 1,
                Gap = Range(clip.Gap, 0, 360000),
                TransitionLength = Range(clip.TransitionLength, 0.1, 60),
                Note = clip.Note ?? "",
                NoteColor = Color(clip.NoteColor, MontageMark.DefaultColor),
                IsEffectsOff = clip.IsEffectsOff,
                EffectStack = Stack(clip.EffectStack),
                Effects = Fixed(effects),
            };
        }

        // Стопка эффектов: чужие виды отбрасываются, настройки каждого проверяются, длина ограничена.
        static EffectStack Stack(EffectStack? stack)
        {
            var items = (stack?.Items ?? []).Where(i => i is not null && Enum.IsDefined(i.Kind)).Take(64)
                .Select(i => i with { Settings = Fixed(i.Settings ?? ClipEffects.None) }).ToList();
            return items.Count == 0 ? EffectStack.Empty : new EffectStack(items);
        }

        // Значения настроек в разумных пределах: испорченный файл проекта не должен ломать рендер.
        static ClipEffects Fixed(ClipEffects effects) => effects with
        {
            Turn = effects.Turn is 90 or 180 or 270 ? effects.Turn : 0,
            Zoom = Math.Clamp(effects.Zoom, 100, 1000),
            Brightness = Math.Clamp(effects.Brightness, -100, 100),
            Contrast = Math.Clamp(effects.Contrast, -100, 100),
            Saturation = Math.Clamp(effects.Saturation, -100, 100),
            Sharpness = Math.Clamp(effects.Sharpness, 0, 100),
            Denoise = Math.Clamp(effects.Denoise, 0, 100),
            Volume = Math.Clamp(effects.Volume, 0, 200),
            Caption = effects.Caption is { } caption ? Caption(caption) : null,
            Exposure = Math.Clamp(effects.Exposure, -100, 100),
            Temperature = Math.Clamp(effects.Temperature, -100, 100),
            Tint = Math.Clamp(effects.Tint, -100, 100),
            Hue = Math.Clamp(effects.Hue, -180, 180),
            Shadows = Wheel(effects.Shadows),
            Midtones = Wheel(effects.Midtones),
            Highlights = Wheel(effects.Highlights),
            CurveShadows = Math.Clamp(effects.CurveShadows, -100, 100),
            CurveLights = Math.Clamp(effects.CurveLights, -100, 100),
            Vignette = Math.Clamp(effects.Vignette, 0, 100),
            Grain = Math.Clamp(effects.Grain, 0, 100),
            Lut = effects.Lut ?? "",
            SoundFadeIn = Range(effects.SoundFadeIn, 0, 60),
            SoundFadeOut = Range(effects.SoundFadeOut, 0, 60),
        };

        // Шрифт и цвет попадают в описание стиля, и лишний знак сломал бы его.
        static MontageCaption Caption(MontageCaption caption) => caption with
        {
            Text = caption.Text ?? "",
            Size = Math.Clamp(caption.Size, 1, 50),
            Color = Color(caption.Color, "FFFFFF"),
            Font = FontName().IsMatch(caption.Font ?? "") ? caption.Font! : "Arial",
        };

        static string Color(string? color, string usual) => ColorName().IsMatch(color ?? "") ? color! : usual;

        static ColorWheel Wheel(ColorWheel? wheel) => wheel is null ? ColorWheel.None
            : new ColorWheel(Math.Clamp(wheel.X, -100, 100), Math.Clamp(wheel.Y, -100, 100));

        static TimeSpan Range(TimeSpan time, double from, double to) => TimeSpan.FromSeconds(Math.Clamp(time.TotalSeconds, from, to));
    }

    private static JsonSerializerOptions Options(IReadOnlyDictionary<string, MediaInfo>? sources) => new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new SourceConverter(sources) },
    };

    [GeneratedRegex("^[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorName();

    [GeneratedRegex(@"^[\p{L}\p{N} _\-]{1,60}$")]
    private static partial Regex FontName();

    /// <param name="Near">Путь от папки проекта.</param>
    private sealed record Entry(string Path, string? Near);

    private sealed record Header(string? Program, int Version, IReadOnlyList<Entry>? Files);

    private sealed record Content(string Program, int Version, IReadOnlyList<Entry> Files, MontageProject Project);

    /// <summary>Вместо сведений о видео в проекте лежит путь: сами сведения читаются из файла заново.</summary>
    private sealed class SourceConverter(IReadOnlyDictionary<string, MediaInfo>? sources) : JsonConverter<MediaInfo>
    {
        public override MediaInfo Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var path = reader.GetString() ?? throw new JsonException();
            return sources?.GetValueOrDefault(path) ?? new MediaInfo { Path = path, Format = "", Size = 0, Tracks = [] };
        }

        public override void Write(Utf8JsonWriter writer, MediaInfo value, JsonSerializerOptions options) => writer.WriteStringValue(value.Path);
    }
}
