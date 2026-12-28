// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.FFmpeg;
using Xunit;

namespace UMC.Tests;

/// <summary>Свой файл с субтитрами-картинками: пишем поток PGS руками, кодировать его нечем.</summary>
public static class Pictures
{
    /// <summary>Собирает файл с дорожкой PGS: видео и наши картинки.</summary>
    public static void MakeFile(Core.FFmpeg.FfmpegTools tools, string file, byte[] sup)
    {
        var source = Path.ChangeExtension(file, ".sup");
        File.WriteAllBytes(source, sup);
        var start = new System.Diagnostics.ProcessStartInfo(tools.Ffmpeg)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var one in new[]
        {
            "-hide_banner", "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=black:s=320x240:r=5:d=5",
            "-f", "sup", "-i", source,
            "-map", "0:v", "-map", "1:s", "-c:v", "libx264", "-preset", "ultrafast", "-c:s", "copy",
            "-t", "5", file,
        })
        {
            start.ArgumentList.Add(one);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>Один субтитр: белая картинка 4×3 в 1 с и «убрать с экрана» в 2 с.</summary>
    public static byte[] Sup(int fromMs, int? toMs)
    {
        var one = new List<byte>();
        one.AddRange(Segment(fromMs, 0x16, Present(0, 1)));
        one.AddRange(Segment(fromMs, 0x17, Window()));
        one.AddRange(Segment(fromMs, 0x14, Palette()));
        one.AddRange(Segment(fromMs, 0x15, Picture()));
        one.AddRange(Segment(fromMs, 0x80, []));
        if (toMs is { } end)
        {
            one.AddRange(Segment(end, 0x16, Present(1, 0)));
            one.AddRange(Segment(end, 0x80, []));
        }

        return [.. one];
    }

    public static byte[] Segment(int timeMs, byte type, byte[] payload)
    {
        var stamp = (uint)(timeMs * 90L);
        var bytes = new List<byte> { (byte)'P', (byte)'G' };
        bytes.AddRange(Big(stamp, 4));
        bytes.AddRange(Big(stamp, 4));
        bytes.Add(type);
        bytes.AddRange(Big((uint)payload.Length, 2));
        bytes.AddRange(payload);
        return [.. bytes];
    }

    public static byte[] Present(int number, int objects)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Big(1920, 2));
        bytes.AddRange(Big(1080, 2));
        bytes.Add(16);
        bytes.AddRange(Big((uint)number, 2));
        bytes.Add(0);
        bytes.Add(0);
        bytes.Add(0);
        bytes.Add((byte)objects);
        if (objects > 0)
        {
            bytes.AddRange(Big(0, 2));
            bytes.Add(0);
            bytes.Add(0);
            bytes.AddRange(Big(100, 2));
            bytes.AddRange(Big(200, 2));
        }

        return [.. bytes];
    }

    public static byte[] Window() => [1, 0, .. Big(0, 2), .. Big(0, 2), .. Big(1920, 2), .. Big(1080, 2)];

    public static byte[] Palette() => [0, 0, 1, 235, 128, 128, 255, 2, 16, 128, 128, 255];

    /// <summary>Картинка 4×3 одного цвета: одна серия из двенадцати пикселей.</summary>
    public static byte[] Picture() =>
    [
        0, 0, 0, 0xC0, 0, 0, 16,
        .. Big(4, 2), .. Big(3, 2),
        0xC0 | 12, 1,
    ];

    public static byte[] Big(uint value, int size)
    {
        var bytes = new byte[size];
        for (var i = size - 1; i >= 0; i--)
        {
            bytes[i] = (byte)(value & 0xff);
            value >>= 8;
        }

        return bytes;
    }

}
