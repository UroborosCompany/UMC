// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.FFmpeg;
using UMC.Tests;
using Xunit;

[assembly: AssemblyFixture(typeof(SampleMedia))]

namespace UMC.Tests;

/// <summary>Создаёт короткие ролики через ffmpeg, чтобы не хранить видео в репозитории.</summary>
public sealed class SampleMedia : IDisposable
{
    private const string Subtitles = """
        [Script Info]
        ScriptType: v4.00+

        [V4+ Styles]
        Format: Name, Fontname, Fontsize
        Style: Default,Arial,20

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,Привет, мир!
        """;

    private readonly string _directory =
        Directory.CreateTempSubdirectory("UMC тест ").FullName;

    public SampleMedia()
    {
        if (FfmpegTools.Find() is not { } tools)
        {
            return;
        }

        Tools = tools;
        var ass = PathOf("титры.ass");
        File.WriteAllText(ass, Subtitles);

        // Шум нужен, чтобы видео не сжималось сильнее заданного битрейта.
        Series = PathOf("Серия 03 [1080p] & 100%.mkv");
        Run("-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=8,noise=alls=40:allf=t",
            "-f", "lavfi", "-i", "sine=440:d=8", "-i", ass,
            "-map", "0", "-map", "1", "-map", "1", "-map", "2",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "20", "-pix_fmt", "yuv420p",
            "-c:a:0", "flac", "-c:a:1", "aac", "-c:s", "ass",
            "-metadata:s:a:0", "language=rus", "-metadata:s:a:0", "title=Дубляж",
            "-metadata:s:a:1", "language=jpn", "-metadata:s:s:0", "language=rus", Series);

        OldAvi = PathOf("Лекция 12.avi");
        Run("-f", "lavfi", "-i", "testsrc2=s=321x241:r=25:d=4", "-f", "lavfi", "-i", "sine=440:d=4",
            "-c:v", "mpeg4", "-bf", "2", "-c:a", "libmp3lame", OldAvi);

        Surround = PathOf("Звук 5.1.mkv");
        Run("-f", "lavfi", "-i", "aevalsrc=0.1*sin(440*t)|0|0|0|0|0:c=5.1(side):d=2", "-c:a", "ac3", Surround);

        Hdr = PathOf("10 бит.mkv");
        Run("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2", "-c:v", "libx265", "-preset", "ultrafast",
            "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error", Hdr);

        Wmv = PathOf("Лекция 13.wmv");
        Run("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2", "-f", "lavfi", "-i", "sine=440:d=2",
            "-c:v", "wmv2", "-c:a", "wmav2", Wmv);

        // Цвета HDR10 только заявлены: для проверки пересчёта этого достаточно.
        Hdr10 = PathOf("HDR10.mkv");
        Run("-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc",
            "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error", Hdr10);

        Interlaced = PathOf("Эфир.ts");
        Run("-f", "lavfi", "-i", "testsrc2=s=720x576:r=50:d=2,interlace", "-f", "lavfi", "-i", "sine=440:d=2",
            "-c:v", "mpeg2video", "-flags", "+ilme+ildct", "-c:a", "mp2", Interlaced);

        var flat = PathOf("flat.mp4");
        var cover = PathOf("cover.jpg");
        Run("-f", "lavfi", "-i", "color=red:s=200x200", "-frames:v", "1", cover);
        Run("-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=1", "-f", "lavfi", "-i", "sine=440:d=1", "-i", cover,
            "-map", "0", "-map", "1", "-map", "2", "-c:v:0", "libx264", "-preset", "ultrafast", "-c:v:1", "copy",
            "-disposition:v:1", "attached_pic", flat);
        Phone = PathOf("С телефона.mp4");
        Run("-display_rotation", "90", "-i", flat, "-map", "0", "-c", "copy", Phone);

        // Имя проверяет экранирование пути в фильтре субтитров.
        Subtitled = PathOf("Тест [1], 'а'; %d=2.mkv");
        var russian = PathOf("ru.srt");
        var english = PathOf("en.srt");
        var images = PathOf("images.sup");
        File.WriteAllText(russian, "1\n00:00:00,000 --> 00:00:02,000\nПРИВЕТ, МИР\n");
        File.WriteAllText(english, "1\n00:00:00,000 --> 00:00:02,000\nHello\n");
        File.WriteAllBytes(images, PgsRectangle());
        Run("-f", "lavfi", "-i", "color=black:s=640x360:r=25:d=2", "-i", russian, "-i", english, "-i", images,
            "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-c:v", "libx264", "-preset", "ultrafast", "-c:s", "copy",
            "-metadata:s:s:0", "language=rus", "-metadata:s:s:1", "language=eng", Subtitled);
    }

    private FfmpegTools? Tools { get; }

    /// <summary>H.264, FLAC (rus), AAC (jpn), ASS (rus); 8 секунд.</summary>
    public string Series { get; } = "";

    /// <summary>MPEG-4 с B-кадрами и нечётными сторонами, MP3; 4 секунды.</summary>
    public string OldAvi { get; } = "";

    /// <summary>AC-3 с раскладкой 5.1(side).</summary>
    public string Surround { get; } = "";

    /// <summary>H.265, 10 бит.</summary>
    public string Hdr { get; } = "";

    /// <summary>WMV2 и WMA: MP4 их не принимает.</summary>
    public string Wmv { get; } = "";

    /// <summary>H.265, 10 бит, HDR10.</summary>
    public string Hdr10 { get; } = "";

    /// <summary>Чересстрочный MPEG-2 и MP2.</summary>
    public string Interlaced { get; } = "";

    /// <summary>H.264 720p, снято вертикально, и обложка.</summary>
    public string Phone { get; } = "";

    /// <summary>Чёрное видео и три дорожки субтитров: русский SRT, английский SRT и картинки PGS (белый прямоугольник вверху).</summary>
    public string Subtitled { get; } = "";

    /// <summary>FFmpeg для теста. Без него тест пропускается, но на сервере сборки падает.</summary>
    public FfmpegTools RequireTools()
    {
        if (Tools is null && Environment.GetEnvironmentVariable("CI") is null)
        {
            Assert.Skip($"FFmpeg не найден. Запустите scripts/Get-FFmpeg.ps1 или задайте {FfmpegTools.DirectoryVariable}.");
        }

        Assert.NotNull(Tools);
        return Tools;
    }

    /// <summary>Новая пустая папка для результатов одного теста.</summary>
    public string NewFolder() => Directory.CreateDirectory(PathOf(Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Dispose() => Delete(_directory);

    /// <summary>Удаляет папку теста. Windows не удаляет файл, пока ffmpeg достаёт из него последний кадр.</summary>
    public static void Delete(string folder)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }

    private string PathOf(string name) => Path.Combine(_directory, name);

    /// <summary>Субтитры Blu-ray: белый прямоугольник 200×40 в точке 100, 20 на две секунды. FFmpeg такие делать не умеет.</summary>
    private static byte[] PgsRectangle()
    {
        List<byte> file = [];
        byte[] window = [1, 0, 0, 100, 0, 20, 0, 200, 0, 40];
        // Строка из 200 точек цвета 1 и конец строки.
        var picture = Enumerable.Repeat<byte[]>([0, 0xC0, 200, 1, 0, 0], 40).SelectMany(line => line).ToArray();
        var length = picture.Length + 4;

        Segment(0, 0x16, [2, 128, 1, 104, 0x10, 0, 0, 0x80, 0, 0, 1, 0, 0, 0, 0, 0, 100, 0, 20]);
        Segment(0, 0x17, window);
        Segment(0, 0x14, [0, 0, 1, 235, 128, 128, 255]);
        Segment(0, 0x15, [0, 0, 0, 0xC0, 0, (byte)(length >> 8), (byte)length, 0, 200, 0, 40, .. picture]);
        Segment(0, 0x80, []);
        Segment(180_000, 0x16, [2, 128, 1, 104, 0x10, 0, 1, 0, 0, 0, 0]);
        Segment(180_000, 0x17, window);
        Segment(180_000, 0x80, []);
        return [.. file];

        void Segment(int time, byte kind, byte[] data) => file.AddRange(
        [
            (byte)'P', (byte)'G', (byte)(time >> 24), (byte)(time >> 16), (byte)(time >> 8), (byte)time, 0, 0, 0, 0,
            kind, (byte)(data.Length >> 8), (byte)data.Length, .. data,
        ]);
    }

    private void Run(params string[] arguments)
    {
        using var process = Process.Start(Tools!.Ffmpeg, ["-v", "error", "-nostdin", "-y", .. arguments]);
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
