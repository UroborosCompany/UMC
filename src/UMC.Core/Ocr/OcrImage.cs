// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Ocr;

/// <summary>Серая картинка для распознавания: 0 — чёрное, 255 — белое.</summary>
/// <param name="Gray">По строке на каждую строку картинки, слева направо.</param>
public sealed record OcrImage(int Width, int Height, byte[] Gray)
{
    /// <summary>Тёмное — это буквы, светлое — фон: так распознаётся легче всего.</summary>
    public byte[] ToPgm()
    {
        // Формат PGM (P5) понимают все движки распознавания, и он не требует сжатия.
        var head = System.Text.Encoding.ASCII.GetBytes($"P5\n{Width} {Height}\n255\n");
        var bytes = new byte[head.Length + Gray.Length];
        head.CopyTo(bytes, 0);
        Gray.CopyTo(bytes, head.Length);
        return bytes;
    }

    public static OcrImage FromPgm(byte[] data)
    {
        var (width, height, start) = Head(data);
        var gray = new byte[width * height];
        Array.Copy(data, start, gray, 0, Math.Min(gray.Length, data.Length - start));
        return new OcrImage(width, height, gray);
    }

    /// <summary>Переворачивает: где было светлое, станет тёмное.</summary>
    public OcrImage Invert()
    {
        var flipped = new byte[Gray.Length];
        for (var i = 0; i < Gray.Length; i++)
        {
            flipped[i] = (byte)(255 - Gray[i]);
        }

        return this with { Gray = flipped };
    }

    /// <summary>Обрезает поля вокруг букв.</summary>
    /// <param name="ink">Всё, что темнее этого, считается буквами.</param>
    public OcrImage Crop(int ink = 200)
    {
        var (left, top, right, bottom) = Bounds(ink);
        if (left < 0)
        {
            return this with { Width = 0, Height = 0, Gray = [] };
        }

        var width = right - left + 1;
        var height = bottom - top + 1;
        var gray = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            Array.Copy(Gray, ((top + y) * Width) + left, gray, y * width, width);
        }

        return new OcrImage(width, height, gray);
    }

    /// <summary>Увеличивает в целое число раз: мелкий шрифт распознаётся заметно лучше.</summary>
    public OcrImage Scale(int factor)
    {
        if (factor <= 1 || Width == 0 || Height == 0)
        {
            return this;
        }

        var width = Width * factor;
        var gray = new byte[width * Height * factor];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var value = Gray[(y * Width) + x];
                for (var dy = 0; dy < factor; dy++)
                {
                    var row = ((y * factor) + dy) * width;
                    for (var dx = 0; dx < factor; dx++)
                    {
                        gray[row + (x * factor) + dx] = value;
                    }
                }
            }
        }

        return new OcrImage(width, Height * factor, gray);
    }

    /// <summary>Нет ни одной буквы: пустые кадры распознавать незачем.</summary>
    public bool IsBlank(int ink = 200) => Bounds(ink).Left < 0;

    /// <summary>Оставляет только чёрное и белое: обводку и тени так проще отбросить.</summary>
    public OcrImage Binarize(int ink = 200)
    {
        var gray = new byte[Gray.Length];
        for (var i = 0; i < Gray.Length; i++)
        {
            gray[i] = Gray[i] < ink ? (byte)0 : (byte)255;
        }

        return this with { Gray = gray };
    }

    private (int Left, int Top, int Right, int Bottom) Bounds(int ink)
    {
        int left = Width, top = Height, right = -1, bottom = -1;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                if (Gray[(y * Width) + x] >= ink)
                {
                    continue;
                }

                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }

        return (right < 0 ? -1 : left, top, right, bottom);
    }

    private static (int Width, int Height, int Start) Head(byte[] data)
    {
        // Заголовок: «P5\n<ширина> <высота>\n255\n».
        var i = 0;
        while (i < data.Length && !char.IsWhiteSpace((char)data[i]))
        {
            i++;
        }

        var numbers = new List<int>();
        while (i < data.Length && numbers.Count < 3)
        {
            var one = (char)data[i];
            if (one == '#')
            {
                while (i < data.Length && data[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (!char.IsAsciiDigit(one))
            {
                i++;
                continue;
            }

            var value = 0;
            while (i < data.Length && char.IsAsciiDigit((char)data[i]))
            {
                value = (value * 10) + (data[i] - '0');
                i++;
            }

            numbers.Add(value);
        }

        // После последнего числа идёт ровно один знак-разделитель.
        if (i < data.Length && char.IsWhiteSpace((char)data[i]))
        {
            i++;
        }

        return numbers.Count == 3 ? (numbers[0], numbers[1], i) : (0, 0, data.Length);
    }
}
