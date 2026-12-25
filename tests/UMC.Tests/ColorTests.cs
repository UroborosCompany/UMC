// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Globalization;
using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;
using UMC.Core.Montages;
using Xunit;

namespace UMC.Tests;

/// <summary>Цвет куска, таблицы цвета, новые стили и переходы, плавный звук и выключенные на время эффекты.</summary>
public sealed class ColorTests(NumberedClips clips) : IClassFixture<NumberedClips>
{
    private static readonly MontagePlanner Planner = new(EncoderSupport.CpuOnly);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Colour_settings_change_the_frame()
    {
        var media = await SolidAsync("0x806040");
        var montage = new Montage([Clip(media, 0, 2)]);
        var usual = await AverageAsync(montage);

        // Экспозиция: светлее и темнее.
        var brighter = await AverageAsync(With(montage, new ClipEffects { Exposure = 60 }));
        var darker = await AverageAsync(With(montage, new ClipEffects { Exposure = -60 }));
        Assert.True(Light(brighter) > Light(usual) + 20, $"экспозиция вверх: {usual} → {brighter}");
        Assert.True(Light(darker) < Light(usual) - 20, $"экспозиция вниз: {usual} → {darker}");

        // Баланс белого: теплее – больше красного, холоднее – больше синего.
        var warm = await AverageAsync(With(montage, new ClipEffects { Temperature = 80 }));
        var cold = await AverageAsync(With(montage, new ClipEffects { Temperature = -80 }));
        Assert.True(warm.R - warm.B > usual.R - usual.B + 15, $"теплее: {usual} → {warm}");
        Assert.True(cold.B - cold.R > usual.B - usual.R + 15, $"холоднее: {usual} → {cold}");

        // Оттенок и поворот цветов меняют сам цвет, а не яркость.
        var green = await AverageAsync(With(montage, new ClipEffects { Tint = 90 }));
        Assert.True(green.G > usual.G + 10, $"зелёный: {usual} → {green}");
        var turned = await AverageAsync(With(montage, new ClipEffects { Hue = 120 }));
        Assert.True(Math.Abs(turned.R - usual.R) + Math.Abs(turned.G - usual.G) + Math.Abs(turned.B - usual.B) > 25, $"поворот цветов: {usual} → {turned}");

        // Кружки: тени, полутона и света окрашивают кадр в свой цвет.
        var red = await AverageAsync(With(montage, new ClipEffects { Midtones = new ColorWheel(90, 0) }));
        var blue = await AverageAsync(With(montage, new ClipEffects { Midtones = new ColorWheel(-90, 0) }));
        Assert.True(red.R > usual.R + 8 && blue.B > usual.B + 8, $"кружки: {usual} → {red} и {blue}");

        // Виньетка затемняет края, но не середину, а зерно добавляет шум.
        var edged = await AverageAsync(With(montage, new ClipEffects { Vignette = 90 }), corners: true);
        Assert.True(Light(edged) < Light(usual) - 10, $"виньетка: {usual} → {edged}");
        var noisy = await SpreadAsync(With(montage, new ClipEffects { Grain = 80 }));
        Assert.True(noisy > Spread(await PixelsAsync(montage)) + 2, "зерно не появилось");

        // Кривая яркости и таблица тоже меняют кадр.
        var lifted = await AverageAsync(With(montage, new ClipEffects { CurveShadows = 90, CurveLights = 90 }));
        Assert.True(Light(lifted) > Light(usual) + 10, $"кривая: {usual} → {lifted}");
        var table = await AverageAsync(With(montage, new ClipEffects { Lut = "cold" }));
        Assert.True(table.B > usual.B + 5, $"таблица «холодная»: {usual} → {table}");
        Assert.True(await SpreadAsync(With(montage, new ClipEffects { Lut = "punch" })) > 0);
    }

    [Fact]
    public async Task Own_table_is_applied()
    {
        var folder = clips.NewFolder();
        var path = Path.Combine(folder, "разворот.cube");
        await File.WriteAllTextAsync(path, InvertingCube(), Token);
        var media = await SolidAsync("0xC04020");
        var montage = new Montage([Clip(media, 0, 2)]);

        var usual = await AverageAsync(montage);
        var turned = await AverageAsync(With(montage, new ClipEffects { Lut = path }));
        Assert.True(Math.Abs(turned.R - (255 - usual.R)) < 12 && Math.Abs(turned.B - (255 - usual.B)) < 12, $"своя таблица: {usual} → {turned}");

        // Чужой файл в списке файлов ролика: без него готовый ролик не собрать.
        Assert.Contains(path, montage.With(0, montage.Clips[0] with { Effects = new ClipEffects { Lut = path } }).Files);
        Assert.True(LutTables.Exists(path));
        Assert.False(LutTables.Exists(Path.Combine(folder, "нет.cube")));
    }

    [Fact]
    public void Scope_reads_the_frame()
    {
        // Чёрный кадр: весь в левом краю гистограммы и внизу формы волны.
        var black = ColorScope.Read(Colour(16, 16, 0, 0, 0), 16, 16);
        Assert.Equal(256, black.Luma[0]);
        Assert.Equal(0, black.Luma[255]);
        Assert.True(black.WaveLuma[0] > 0);
        Assert.Equal(0, Array.FindLastIndex(black.WaveLuma, v => v > 0) / ColorScope.Columns);

        // Белый кадр: всё наоборот.
        var white = ColorScope.Read(Colour(16, 16, 255, 255, 255), 16, 16);
        Assert.Equal(256, white.Luma[255]);
        Assert.Equal(ColorScope.Rows - 1, Array.FindLastIndex(white.WaveLuma, v => v > 0) / ColorScope.Columns);

        // Красный кадр: красного в нём много, зелёного и синего нет, а оттенок уходит вправо.
        var red = ColorScope.Read(Colour(16, 16, 220, 20, 20), 16, 16);
        Assert.Equal(256, red.Red[220]);
        Assert.Equal(256, red.Green[20]);
        Assert.True(red.Chroma.Select((v, i) => (v, x: i % ColorScope.Grid)).Where(p => p.v > 0).Max(p => p.x) > ColorScope.Grid * 3 / 4);
        // Разница между красным и синим видна и в форме волны по цветам.
        Assert.NotEqual(
            Array.FindLastIndex(red.WaveRed, v => v > 0) / ColorScope.Columns,
            Array.FindLastIndex(red.WaveBlue, v => v > 0) / ColorScope.Columns);

        // Кадр, в котором слева тёмное, а справа светлое: у формы волны разные края.
        var gradient = Colour(32, 8, 255, 255, 255);
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                for (var i = 0; i < 4; i++)
                {
                    gradient[(((y * 32) + x) * 4) + i] = 0;
                }
            }
        }

        var half = ColorScope.Read(gradient, 32, 8);
        var left = Enumerable.Range(0, ColorScope.Rows).Sum(r => half.WaveLuma[(r * ColorScope.Columns)]);
        var right = Enumerable.Range(0, ColorScope.Rows).Sum(r => half.WaveLuma[(r * ColorScope.Columns) + ColorScope.Columns - 1]);
        Assert.True(left > right);
        // Пустой кадр ничего не ломает.
        Assert.Same(ColorScope.Empty, ColorScope.Read([], 0, 0));
    }

    [Fact]
    public void Built_in_tables_are_written_once()
    {
        Assert.Equal(8, LutTables.Keys.Count);
        foreach (var key in LutTables.Keys)
        {
            var path = LutTables.PathFor(key);
            Assert.True(File.Exists(path), key);
            Assert.Equal(path, LutTables.PathFor(key));
            var lines = File.ReadAllLines(path);
            // Заголовок, название, размер, две строки границ, затем 17 × 17 × 17 точек.
            Assert.Equal(5 + (17 * 17 * 17), lines.Length);
            Assert.Equal("LUT_3D_SIZE 17", lines[2]);
            Assert.StartsWith("# UMC " + key, lines[0]);
        }

        Assert.True(LutTables.IsBuiltIn("cinema"));
        Assert.False(LutTables.IsBuiltIn("нет"));
        Assert.False(LutTables.IsBuiltIn("папка/cinema.cube"));
        Assert.Throws<ArgumentException>(() => LutTables.Text("нет"));
        Assert.Equal("", LutTables.PathFor("нет"));
    }

    [Fact]
    public async Task Every_style_is_drawn()
    {
        var media = await PatternAsync();
        var montage = new Montage([Clip(media, 0, 2)]);
        var format = MontageFormat.Of(montage, new MontageSettings());

        var sheet = await new MontagePreviews(clips.Tools).StylesAsync(montage, format, 0, TimeSpan.FromSeconds(1), Token);

        Assert.NotNull(sheet);
        var styles = Enum.GetValues<PictureStyle>();
        Assert.Equal(styles.Length, sheet.Count);
        Assert.Equal(MontagePreviews.Width * MontagePreviews.Height * 4 * styles.Length, sheet.Frames[0].Length);

        // Каждая миниатюра отличается от кадра без стиля: значит, ffmpeg понял все новые фильтры.
        var usual = Tile(sheet, 0);
        foreach (var (style, i) in styles.Select((s, i) => (s, i)).Where(p => p.i > 0))
        {
            Assert.True(Difference(usual, Tile(sheet, i)) > 1.5, $"стиль {style} ничего не изменил");
        }
    }

    [Fact]
    public async Task Every_transition_is_drawn()
    {
        var (first, second) = (await PatternAsync(), await PatternAsync(1.5));
        var montage = new Montage([Clip(first, 0, 2), Clip(second, 0, 2)]);
        var format = MontageFormat.Of(montage, new MontageSettings());

        var sheet = await new MontagePreviews(clips.Tools).TransitionsAsync(montage, format, 0, Token);

        Assert.NotNull(sheet);
        var kinds = Enum.GetValues<TransitionKind>();
        Assert.Equal(kinds.Length, sheet.Count);
        Assert.Equal(MontagePreviews.Rate, sheet.Frames.Count);
        // В середине перехода кадр не такой, как в его начале.
        var half = sheet.Frames[sheet.Frames.Count / 2];
        foreach (var (kind, i) in kinds.Select((k, i) => (k, i)).Where(p => p.i > 0))
        {
            Assert.True(Difference(Tile(sheet.Frames[0], i, kinds.Length), Tile(half, i, kinds.Length)) > 0.2, $"переход {kind} не виден");
        }
    }

    [Fact]
    public void New_transitions_have_their_own_names()
    {
        var names = Enum.GetValues<TransitionKind>().Where(k => k != TransitionKind.Cut).Select(MontageGraph.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal(47, names.Count);
        Assert.Contains("horzopen", names);
        Assert.Contains("wipebr", names);
        Assert.Contains("fadeslow", names);
    }

    [Fact]
    public async Task Switched_off_effects_keep_the_settings()
    {
        var media = await SolidAsync("0x806040");
        var montage = new Montage([Clip(media, 0, 2)]);
        var effects = new ClipEffects { Brightness = 80, Exposure = 40, Lut = "cinema" };
        var changed = montage.With(0, montage.Clips[0] with { Effects = effects });

        Assert.Equal(ExactReason.Effects, Planner.WhyExact(changed, new MontageSettings()));
        var off = changed.With(0, changed.Clips[0] with { IsEffectsOff = true });
        Assert.Equal(ExactReason.None, Planner.WhyExact(off, new MontageSettings()));
        Assert.False(off.Clips[0].IsChanged);
        Assert.Equal(effects, off.Clips[0].Effects);
        Assert.Equal(ClipEffects.None, off.Clips[0].Applied);

        // Громкость выключенные эффекты не трогают: звук остаётся таким, каким его сделали.
        var quiet = montage.With(0, montage.Clips[0] with { Effects = effects with { Volume = 60 }, IsEffectsOff = true });
        Assert.Equal(60, quiet.Clips[0].Applied.Volume);
        Assert.True(quiet.Clips[0].IsChanged);
        // Картинка такая же, как без эффектов.
        Assert.Equal(await AverageAsync(montage), await AverageAsync(off));
    }

    [Fact]
    public async Task Colour_is_kept_in_the_project_file()
    {
        var folder = clips.NewFolder();
        var path = Path.Combine(folder, "Проект.umcp");
        var table = Path.Combine(folder, "мой.cube");
        await File.WriteAllTextAsync(table, InvertingCube(), Token);
        var media = await ReadAsync(clips.First);
        var effects = new ClipEffects
        {
            Exposure = 25, Temperature = -30, Tint = 12, Hue = 40,
            Shadows = new ColorWheel(-20, 10), Midtones = new ColorWheel(30, -15), Highlights = new ColorWheel(5, 50),
            CurveShadows = -25, CurveLights = 35, Vignette = 40, Grain = 15, Lut = "cinema",
            SoundFadeIn = TimeSpan.FromSeconds(1.5), SoundFadeOut = TimeSpan.FromSeconds(2),
        };
        var montage = new Montage([Clip(media, 0, 2) with { Effects = effects }, Clip(media, 3, 5) with { Effects = new ClipEffects { Lut = table }, IsEffectsOff = true }]);

        await ProjectFile.SaveAsync(new MontageProject(montage, new MontageSettings()), path, Token);
        var (project, lost) = await ProjectFile.LoadAsync(path, ReadAllAsync, cancellationToken: Token);

        Assert.Empty(lost);
        Assert.Equal(effects, project.Montage.Clips[0].Effects);
        Assert.Equal(table, project.Montage.Clips[1].Effects.Lut);
        Assert.True(project.Montage.Clips[1].IsEffectsOff);
        Assert.False(project.Montage.Clips[0].IsEffectsOff);

        // Таблицу убрали: программа скажет об этом и соберёт ролик без неё.
        File.Delete(table);
        (project, lost) = await ProjectFile.LoadAsync(path, ReadAllAsync, cancellationToken: Token);
        Assert.Equal([table], lost);
        Assert.Equal("", project.Montage.Clips[1].Effects.Lut);
        Assert.Equal(effects, project.Montage.Clips[0].Effects);

        // Готовая таблица в списке файлов ролика не нужна, своя – нужна.
        Assert.Equal([table], montage.LutFiles);
        Assert.DoesNotContain("cinema", montage.Files);
    }

    [Fact]
    public async Task Sound_fades_are_applied()
    {
        var media = await ToneAsync();
        var montage = new Montage([Clip(media, 0, 4) with { Effects = new ClipEffects { SoundFadeIn = TimeSpan.FromSeconds(1), SoundFadeOut = TimeSpan.FromSeconds(1) } }]);

        var sound = new MontageSound("mono", [montage.Clips[0].Audio.First()]);
        var graph = MontageGraph.Build(montage, MontageGraph.Split(montage, 25)[0], 0, 25, new MontagePicture(new FrameSize(64, 48), "yuv420p"), [sound]);
        Assert.Contains("afade=t=in:st=0:d=1", graph.Graph);
        Assert.Contains("afade=t=out:st=3:d=1", graph.Graph);

        // То же слышно и в готовом файле: сначала тихо, в середине громко, в конце снова тихо.
        var levels = await LevelsAsync(montage);
        Assert.True(levels[0] < levels[levels.Count / 2] - 12, $"начало: {string.Join(' ', levels.Take(4))}");
        Assert.True(levels[^1] < levels[levels.Count / 2] - 12, $"конец: {string.Join(' ', levels.TakeLast(4))}");
    }

    // ——— помощники ———

    /// <summary>Кадр одного цвета в BGRA.</summary>
    private static byte[] Colour(int width, int height, byte r, byte g, byte b)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (b, g, r, 255);
        }

        return pixels;
    }

    private static Montage With(Montage montage, ClipEffects effects) => montage.With(0, montage.Clips[0] with { Effects = effects });

    private static MontageClip Clip(MediaInfo media, double start, double end) => new(media, S(start), S(end));
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private Task<MediaInfo> ReadAsync(string file) => new MediaReader(clips.Tools).ReadAsync(file, Token);

    private async Task<IReadOnlyList<MediaInfo?>> ReadAllAsync(IReadOnlyList<string> files)
    {
        List<MediaInfo?> found = [];
        foreach (var file in files)
        {
            found.Add(File.Exists(file) ? await ReadAsync(file) : null);
        }

        return found;
    }

    /// <summary>Ролик одного цвета: на нём видно, что сделал каждый фильтр.</summary>
    private async Task<MediaInfo> SolidAsync(string colour)
    {
        var path = Path.Combine(clips.NewFolder(), "цвет.mp4");
        clips.Run("-f", "lavfi", "-i", $"color=c={colour}:s=320x240:r=25:d=2,format=yuv420p", "-c:v", "libx264", "-preset", "ultrafast", "-qp", "6", path);
        return await ReadAsync(path);
    }

    /// <summary>Цветная картинка для миниатюр: на серой половина стилей ничего бы не изменила.</summary>
    private async Task<MediaInfo> PatternAsync(double shift = 0)
    {
        var path = Path.Combine(clips.NewFolder(), "узор.mp4");
        clips.Run("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2" + (shift > 0 ? ",setpts=PTS+" + shift.ToString("0.###", CultureInfo.InvariantCulture) + "/TB" : "") + ",format=yuv420p",
            "-c:v", "libx264", "-preset", "ultrafast", "-qp", "6", path);
        return await ReadAsync(path);
    }

    private async Task<MediaInfo> ToneAsync()
    {
        var path = Path.Combine(clips.NewFolder(), "тон.mp4");
        clips.Run("-f", "lavfi", "-i", "color=c=gray:s=320x240:r=25:d=4,format=yuv420p", "-f", "lavfi", "-i", "sine=440:r=48000:d=4",
            "-c:v", "libx264", "-preset", "ultrafast", "-qp", "6", "-c:a", "aac", "-shortest", path);
        return await ReadAsync(path);
    }

    private static int Light((int R, int G, int B) colour) => colour.R + colour.G + colour.B;

    /// <summary>Средний цвет кадра ролика; <paramref name="corners"/> – только по углам.</summary>
    private async Task<(int R, int G, int B)> AverageAsync(Montage montage, bool corners = false)
    {
        var pixels = await PixelsAsync(montage);
        var size = new FrameSize(64, 48);
        long r = 0, g = 0, b = 0, count = 0;
        for (var y = 0; y < size.Height; y++)
        {
            for (var x = 0; x < size.Width; x++)
            {
                var isCorner = (x < 10 || x >= size.Width - 10) && (y < 8 || y >= size.Height - 8);
                if (corners != isCorner)
                {
                    continue;
                }

                var at = ((y * size.Width) + x) * 4;
                (b, g, r) = (b + pixels[at], g + pixels[at + 1], r + pixels[at + 2]);
                count++;
            }
        }

        return ((int)(r / count), (int)(g / count), (int)(b / count));
    }

    private async Task<double> SpreadAsync(Montage montage) => Spread(await PixelsAsync(montage));

    /// <summary>Насколько сильно соседние точки отличаются друг от друга: так видно зерно.</summary>
    private static double Spread(byte[] pixels)
    {
        double sum = 0;
        for (var i = 4; i < pixels.Length; i += 4)
        {
            sum += Math.Abs(pixels[i + 1] - pixels[i - 3]);
        }

        return sum / (pixels.Length / 4);
    }

    /// <summary>Один кадр ролика 64×48 в виде BGRA: его строит тот же граф, что и готовый файл.</summary>
    private async Task<byte[]> PixelsAsync(Montage montage)
    {
        var size = new FrameSize(64, 48);
        var (inputs, graph) = MontageGraph.Build(montage, MontageGraph.Split(montage, 25)[0], 0, 25, new MontagePicture(size, "bgra", IsPreview: true), []);
        using var process = Process.Start(new ProcessStartInfo(
            clips.Tools.Ffmpeg,
            ["-v", "error", "-nostdin", .. inputs, "-filter_complex", graph, "-map", "[v]", "-frames:v", "1", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        using var bytes = new MemoryStream();
        var errors = process.StandardError.ReadToEndAsync(Token);
        await process.StandardOutput.BaseStream.CopyToAsync(bytes, Token);
        await process.WaitForExitAsync(Token);
        Assert.True(process.ExitCode == 0 && bytes.Length == size.Width * size.Height * 4, errors.Result);
        return bytes.ToArray();
    }

    private async Task<List<double>> LevelsAsync(Montage montage)
    {
        var folder = clips.NewFolder();
        var output = Path.Combine(folder, "Звук.mp4");
        await new MediaConverter(clips.Tools).RunAsync(Planner.Plan(montage, new MontageSettings { Quality = 12 }).ToJob(output), null, null, Token);
        using var process = Process.Start(new ProcessStartInfo(clips.Tools.Ffmpeg,
            ["-v", "error", "-i", output, "-map", "0:a:0", "-af", "aresample=48000,asetnsamples=4800,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level:file=-", "-f", "null", "-"])
        {
            RedirectStandardOutput = true,
        })!;
        return [.. process.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains("RMS_level=")).Select(l => l.Split('=')[1].Trim())
            .Select(v => v == "-inf" ? -200 : double.Parse(v, CultureInfo.InvariantCulture))];
    }

    /// <summary>Миниатюра номер <paramref name="index"/> из тех, что лежат друг под другом.</summary>
    private static byte[] Tile(PreviewSheet sheet, int index) => Tile(sheet.Frames[0], index, sheet.Count);

    private static byte[] Tile(byte[] frame, int index, int count)
    {
        var size = MontagePreviews.Width * MontagePreviews.Height * 4;
        Assert.Equal(size * count, frame.Length);
        return frame[(index * size)..((index + 1) * size)];
    }

    private static double Difference(byte[] first, byte[] second)
    {
        double sum = 0;
        for (var i = 0; i < first.Length; i += 4)
        {
            sum += Math.Abs(first[i] - second[i]) + Math.Abs(first[i + 1] - second[i + 1]) + Math.Abs(first[i + 2] - second[i + 2]);
        }

        return sum / (first.Length / 4 * 3);
    }

    /// <summary>Таблица, которая меняет каждый цвет на обратный.</summary>
    private static string InvertingCube()
    {
        const int Size = 17;
        var lines = new List<string> { "TITLE \"invert\"", $"LUT_3D_SIZE {Size}", "DOMAIN_MIN 0 0 0", "DOMAIN_MAX 1 1 1" };
        string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
        for (var b = 0; b < Size; b++)
        {
            for (var g = 0; g < Size; g++)
            {
                for (var r = 0; r < Size; r++)
                {
                    lines.Add($"{Number(1 - (r / (double)(Size - 1)))} {Number(1 - (g / (double)(Size - 1)))} {Number(1 - (b / (double)(Size - 1)))}");
                }
            }
        }

        return string.Join('\n', lines) + "\n";
    }
}
