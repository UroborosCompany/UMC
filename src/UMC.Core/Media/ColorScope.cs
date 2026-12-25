// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Media;

/// <summary>
/// Что видно на кадре: сколько в нём тёмного и светлого по всему кадру, каких цветов больше
/// и насколько они насыщенны. Считается по уменьшенной выборке, поэтому успевает за плеером.
/// </summary>
public sealed record ColorScope
{
    /// <summary>Ступени яркости в гистограмме.</summary>
    public const int Bins = 256;

    /// <summary>Столбцы формы волны: сколько их по ширине кадра.</summary>
    public const int Columns = 96;

    /// <summary>Ступени яркости в форме волны.</summary>
    public const int Rows = 128;

    /// <summary>Сетка оттенков и насыщенности по обеим осям.</summary>
    public const int Grid = 96;

    private static readonly ColorScope Nothing = new();

    /// <summary>Сколько точек попало в каждую клетку формы волны по яркости.</summary>
    public byte[] WaveLuma { get; init; } = new byte[Columns * Rows];

    /// <summary>То же по красному, зелёному и синему: так видно, какой цвет где светлее.</summary>
    public byte[] WaveRed { get; init; } = new byte[Columns * Rows];

    public byte[] WaveGreen { get; init; } = new byte[Columns * Rows];
    public byte[] WaveBlue { get; init; } = new byte[Columns * Rows];

    /// <summary>Сколько точек каждой яркости; 0 – чёрное, 255 – белое.</summary>
    public int[] Luma { get; init; } = new int[Bins];

    public int[] Red { get; init; } = new int[Bins];
    public int[] Green { get; init; } = new int[Bins];
    public int[] Blue { get; init; } = new int[Bins];

    /// <summary>Оттенки и насыщенность: по оси вправо-влево синее и красное, вверх-вниз зелёное и пурпурное.</summary>
    public byte[] Chroma { get; init; } = new byte[Grid * Grid];

    /// <summary>Кадр без данных: пока плеер ничего не показал.</summary>
    public static ColorScope Empty => Nothing;

    /// <summary>Прочитать кадр в BGRA.</summary>
    /// <param name="most">Сколько точек смотреть: остальные пропускаются через равные промежутки.</param>
    public static ColorScope Read(byte[] pixels, int width, int height, int most = 40000)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return Nothing;
        }

        var scope = new ColorScope();
        // Шаг по обеим осям сразу: так выборка равномерна по кадру, а не только по строкам.
        var step = Math.Max(1, (int)Math.Sqrt((width * (double)height) / Math.Max(1, most)));
        long count = 0;
        for (var y = 0; y < height; y += step)
        {
            for (var x = 0; x < width; x += step)
            {
                var at = (((y * width) + x) * 4);
                var (b, g, r) = (pixels[at], pixels[at + 1], pixels[at + 2]);
                var luma = ((r * 77) + (g * 150) + (b * 29)) >> 8;
                var column = Math.Min(Columns - 1, (int)((long)x * Columns / width));
                scope.Add(scope.WaveLuma, column, luma);
                scope.Add(scope.WaveRed, column, r);
                scope.Add(scope.WaveGreen, column, g);
                scope.Add(scope.WaveBlue, column, b);
                scope.Luma[luma]++;
                scope.Red[r]++;
                scope.Green[g]++;
                scope.Blue[b]++;

                // Те же оси, что у цветового кружка: влево синее, вправо красное, вверх зелёное, вниз пурпурное.
                var across = ((0.5 * r) - (0.419 * g) - (0.081 * b)) + 128;
                var up = 128 - (((-0.169 * r) - (0.331 * g) + (0.5 * b)));
                var spotX = Math.Clamp((int)(across * Grid / 256), 0, Grid - 1);
                var spotY = Math.Clamp((int)(up * Grid / 256), 0, Grid - 1);
                var chroma = (spotY * Grid) + spotX;
                if (scope.Chroma[chroma] < byte.MaxValue)
                {
                    scope.Chroma[chroma]++;
                }

                count++;
            }
        }

        return count == 0 ? Nothing : scope;
    }

    /// <summary>Самое большое число в гистограмме: по нему считается высота столбиков.</summary>
    public int Most => Math.Max(1, new[] { Luma, Red, Green, Blue }.Max(bins => bins.Max()));

    /// <summary>Прибавляет точку в клетку формы волны: по ширине кадра столбец, по яркости строка.</summary>
    private void Add(byte[] wave, int column, int value)
    {
        var row = Math.Min(Rows - 1, value * Rows / Bins);
        var cell = (row * Columns) + column;
        if (wave[cell] < byte.MaxValue)
        {
            wave[cell]++;
        }
    }
}
