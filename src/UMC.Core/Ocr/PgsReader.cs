// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Ocr;

/// <summary>Кадр субтитров-картинок: когда показывается и что на нём написано картинкой.</summary>
/// <param name="Start">Когда появляется.</param>
/// <param name="End">Когда исчезает.</param>
/// <param name="Image">Текст чёрным по белому, обрезанный по буквам.</param>
public sealed record PictureFrame(TimeSpan Start, TimeSpan End, OcrImage Image);

/// <summary>Разбор дорожки PGS (Blu-ray): поток .sup превращается в картинки с их временем.</summary>
/// <remarks>
/// Каждый «набор показа» состоит из кусков: палитра, картинки, положение. Картинки сжаты
/// длинами серий, палитра задаёт яркость и прозрачность каждого цвета. Пустой набор показа
/// означает «убрать с экрана» — так и находится конец строки.
/// </remarks>
public static class PgsReader
{
    private const byte PaletteSegment = 0x14;
    private const byte ObjectSegment = 0x15;
    private const byte PresentSegment = 0x16;
    private const byte EndSegment = 0x80;

    /// <summary>Читает поток .sup по порядку; картинки не держатся в памяти все сразу.</summary>
    /// <param name="stream">Поток .sup.</param>
    /// <param name="lastEnd">Чем закончить последнюю строку, если в файле нет «убрать с экрана».</param>
    public static IEnumerable<PictureFrame> Read(Stream stream, TimeSpan? lastEnd = null)
    {
        var objects = new Dictionary<int, Bitmap>();
        var palette = new Palette();
        var present = new Present();
        var open = new List<PictureFrame>();
        TimeSpan? start = null;
        OcrImage? shown = null;
        var lastTime = TimeSpan.Zero;

        foreach (var segment in Segments(stream))
        {
            lastTime = segment.Time;
            switch (segment.Type)
            {
                case PaletteSegment:
                    palette.Read(segment.Data);
                    break;
                case ObjectSegment:
                    if (Bitmap.Read(segment.Data) is { } bitmap)
                    {
                        objects[bitmap.Id] = bitmap;
                    }

                    break;
                case PresentSegment:
                    present = Present.Read(segment.Data);
                    present.Time = segment.Time;
                    break;
                case EndSegment:
                    if (present.Time is null)
                    {
                        break;
                    }

                    if (present.Count == 0)
                    {
                        // «Убрать с экрана»: строка закончилась.
                        if (shown is not null && start is { } from)
                        {
                            open.Add(new PictureFrame(from, present.Time.Value, shown));
                        }

                        (start, shown) = (null, null);
                        break;
                    }

                    var image = Compose(present, objects, palette);
                    if (image is null)
                    {
                        break;
                    }

                    if (shown is not null && start is { } began && Different(shown, image))
                    {
                        // На экране уже другая строка: прежняя закончилась здесь.
                        open.Add(new PictureFrame(began, present.Time.Value, shown));
                        start = present.Time;
                    }

                    start ??= present.Time;
                    shown = image;
                    break;
            }
        }

        if (shown is not null && start is { } lastStart)
        {
            var end = lastEnd is { } known && known > lastStart ? known : lastStart + TimeSpan.FromSeconds(3);
            open.Add(new PictureFrame(lastStart, end, shown));
        }

        foreach (var frame in open)
        {
            yield return frame;
        }
    }

    /// <summary>Наборы показа по порядку: время, тип и содержимое куска.</summary>
    private static IEnumerable<Segment> Segments(Stream stream)
    {
        var head = new byte[13];
        while (true)
        {
            if (!Fill(stream, head, head.Length) || head[0] != 'P' || head[1] != 'G')
            {
                yield break;
            }

            var time = Stamp(head.AsSpan(2, 4));
            var size = (head[11] << 8) | head[12];
            var data = new byte[size];
            if (size > 0 && !Fill(stream, data, size))
            {
                yield break;
            }

            yield return new Segment(time, head[10], data);
        }
    }

    private static bool Fill(Stream stream, byte[] buffer, int count)
    {
        var read = 0;
        while (read < count)
        {
            var one = stream.Read(buffer, read, count - read);
            if (one <= 0)
            {
                return false;
            }

            read += one;
        }

        return true;
    }

    /// <summary>Время метки: 32 бита, где старшие 4 байта — 90 кГц.</summary>
    private static TimeSpan Stamp(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        for (var i = 0; i < 4; i++)
        {
            value = (value << 8) | bytes[i];
        }

        return TimeSpan.FromSeconds(value / 90000.0);
    }

    /// <summary>Собирает картинки одного набора на белом фоне: текст чёрный, обводка пропадает.</summary>
    private static OcrImage? Compose(Present present, Dictionary<int, Bitmap> objects, Palette palette)
    {
        var placed = new List<(int X, int Y, Bitmap Bitmap)>();
        foreach (var one in present.Objects)
        {
            if (objects.TryGetValue(one.Id, out var bitmap) && bitmap.Width > 0 && bitmap.Height > 0)
            {
                placed.Add((one.X, one.Y, bitmap));
            }
        }

        if (placed.Count == 0)
        {
            return null;
        }

        var width = placed.Max(p => p.X + p.Bitmap.Width);
        var height = placed.Max(p => p.Y + p.Bitmap.Height);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
        {
            return null;
        }

        // Белый фон, а на него — то, что видит зритель, только наоборот: белый текст станет тёмным.
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)255);
        foreach (var (x0, y0, bitmap) in placed)
        {
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var index = bitmap.Colors[(y * bitmap.Width) + x];
                    var color = palette[index];
                    if (color.Alpha == 0)
                    {
                        continue;
                    }

                    gray[((y0 + y) * width) + x0 + x] = (byte)(255 - color.Luminance);
                }
            }
        }

        var image = new OcrImage(width, height, gray).Crop();
        return image.Width == 0 ? null : image;
    }

    /// <summary>Другая ли это строка: палитра меняется часто, а буквы — нет.</summary>
    private static bool Different(OcrImage one, OcrImage two)
    {
        if (Math.Abs(one.Width - two.Width) > one.Width / 4 + 8 || Math.Abs(one.Height - two.Height) > one.Height / 4 + 8)
        {
            return true;
        }

        var width = Math.Min(one.Width, two.Width);
        var height = Math.Min(one.Height, two.Height);
        var diff = 0;
        var total = width * height;
        if (total == 0)
        {
            return true;
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (one.Gray[(y * one.Width) + x] != two.Gray[(y * two.Width) + x])
                {
                    diff++;
                }
            }
        }

        return diff * 4 > total;
    }

    private sealed record Segment(TimeSpan Time, byte Type, byte[] Data);

    /// <summary>Набор показа: где какие картинки стоят и когда.</summary>
    private sealed class Present
    {
        public TimeSpan? Time { get; set; }

        public List<(int Id, int X, int Y)> Objects { get; } = [];

        public int Count => Objects.Count;

        public static Present Read(byte[] data)
        {
            var one = new Present();
            if (data.Length < 11)
            {
                return one;
            }

            var count = data[10];
            for (var i = 0; i < count; i++)
            {
                var at = 11 + (i * 8);
                if (at + 8 > data.Length)
                {
                    break;
                }

                var id = (data[at] << 8) | data[at + 1];
                var x = (data[at + 4] << 8) | data[at + 5];
                var y = (data[at + 6] << 8) | data[at + 7];
                one.Objects.Add((id, x, y));
            }

            return one;
        }
    }

    private sealed class Palette
    {
        // По умолчанию цвет прозрачный: пока палитры нет, показывать нечего.
        private readonly Color[] _colors = [.. Enumerable.Repeat(new Color(0, 0), 256)];

        public Color this[byte index] => _colors[index];

        public void Read(byte[] data)
        {
            for (var at = 2; at + 5 <= data.Length; at += 5)
            {
                var index = data[at];
                _colors[index] = new Color(data[at + 1], data[at + 4]);
            }
        }
    }

    private readonly record struct Color(byte Luminance, byte Alpha);

    /// <summary>Одна картинка: номер, размер и цвета по пикселям.</summary>
    private sealed class Bitmap
    {
        public int Id { get; private init; }

        public int Width { get; private init; }

        public int Height { get; private init; }

        public byte[] Colors { get; private init; } = [];

        /// <summary>Разбирает кусок с картинкой вместе со сжатием длинами серий.</summary>
        public static Bitmap? Read(byte[] data)
        {
            if (data.Length < 4)
            {
                return null;
            }

            var id = (data[0] << 8) | data[1];
            var length = (data[4] << 16) | (data[5] << 8) | data[6];
            if (length == 0 || data.Length < 11)
            {
                // Пустой кусок — это стирание картинки, а не новая.
                return null;
            }

            var width = (data[7] << 8) | data[8];
            var height = (data[9] << 8) | data[10];
            if (width == 0 || height == 0 || width > 4096 || height > 4096)
            {
                return null;
            }

            var colors = new byte[width * height];
            Unpack(data.AsSpan(11), colors, width, height);
            return new Bitmap { Id = id, Width = width, Height = height, Colors = colors };
        }

        private static void Unpack(ReadOnlySpan<byte> data, byte[] colors, int width, int height)
        {
            var at = 0;
            var x = 0;
            var y = 0;

            void Put(byte color)
            {
                if (y < height && x < width)
                {
                    colors[(y * width) + x] = color;
                }

                if (++x >= width)
                {
                    x = 0;
                    y++;
                }
            }

            while (at < data.Length && y < height)
            {
                var one = data[at++];
                int run;
                byte color;
                switch (one >> 6)
                {
                    case 0:
                        Put((byte)(one & 0x3f));
                        continue;
                    case 1:
                        color = (byte)(one & 0x3f);
                        Put(color);
                        if (at < data.Length)
                        {
                            Put(data[at++]);
                        }

                        continue;
                    case 2:
                        color = (byte)(one & 0x3f);
                        Put(color);
                        for (var i = 0; i < 2 && at < data.Length; i++)
                        {
                            Put(data[at++]);
                        }

                        continue;
                    default:
                        run = one & 0x3f;
                        if (run == 0 && at + 1 < data.Length)
                        {
                            run = (data[at] << 8) | data[at + 1];
                            at += 2;
                        }

                        if (at >= data.Length)
                        {
                            return;
                        }

                        color = data[at++];
                        for (var i = 0; i < run; i++)
                        {
                            Put(color);
                        }

                        continue;
                }
            }
        }
    }
}
