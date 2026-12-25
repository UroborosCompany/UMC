// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Montages;

/// <summary>Движение и вырезание фона в графе ffmpeg: сдвиг, размер, поворот и плотность считаются выражениями от времени.</summary>
internal static partial class MontageGraph
{
    /// <summary>
    /// Значение дорожки движения как выражение ffmpeg. Время t считается от начала куска, поэтому к нему прибавляется
    /// <paramref name="offset"/> – сколько куска прошло к началу отрезка.
    /// </summary>
    /// <param name="start">Значение, пока точек нет.</param>
    internal static string MotionText(MotionTrack track, MotionEase ease, double start, double offset)
    {
        if (!track.IsMoved)
        {
            return Number(start);
        }

        var time = offset > 0.0005 ? $"t+{Number(offset)}" : "t";
        var points = track.Points;
        var text = Number(points[^1].Value);
        for (var i = points.Count - 1; i > 0; i--)
        {
            var (done, next) = (points[i - 1], points[i]);
            var part = $"(({time}-{Number(done.At)})/{Number(Math.Max(0.0005, next.At - done.At))})";
            var going = ease switch
            {
                MotionEase.Hold => "0",
                MotionEase.Even => part,
                _ => $"({part}*{part}*(3-2*{part}))",
            };
            var value = $"{Number(done.Value)}+({Number(next.Value - done.Value)})*{going}";
            text = $"if(lt({time},{Number(next.At)}),{value},{text})";
        }

        return $"if(lt({time},{Number(points[0].At)}),{Number(points[0].Value)},{text})";
    }

    /// <summary>До какого угла повёрнут кусок: поворот на 180° занимает столько же места, сколько на 0°.</summary>
    private static (double Width, double Height) TurnBox(int width, int height, MotionTrack track, double start)
    {
        var (least, most) = (Math.Min(start, 0), Math.Max(start, 0));
        foreach (var point in track.Points)
        {
            least = Math.Min(least, point.Value);
            most = Math.Max(most, point.Value);
        }

        var (boxWidth, boxHeight) = ((double)width, (double)height);
        for (var angle = least; angle <= most; angle += 1)
        {
            var rad = angle * Math.PI / 180;
            boxWidth = Math.Max(boxWidth, Math.Abs(width * Math.Cos(rad)) + Math.Abs(height * Math.Sin(rad)));
            boxHeight = Math.Max(boxHeight, Math.Abs(width * Math.Sin(rad)) + Math.Abs(height * Math.Cos(rad)));
        }

        return (Even(boxWidth), Even(boxHeight));

        static double Even(double value) => Math.Ceiling(value / 2) * 2;
    }

    /// <summary>Поворот вокруг середины: углы остаются прозрачными, чтобы снизу было видно нижнюю дорожку.</summary>
    internal static string TurnTo(string angle, int width, int height, MotionTrack track, double start)
    {
        var box = TurnBox(width, height, track, start);
        return $"rotate=a='({angle})*PI/180':ow={Number(box.Width)}:oh={Number(box.Height)}:c=black@0";
    }

    /// <summary>Размер по ходу времени: считается на каждом кадре.</summary>
    internal static string Stretch(string size) =>
        $"scale=w='trunc(iw*({size})/200)*2':h='trunc(ih*({size})/200)*2':eval=frame";

    /// <summary>Размер, который не меняется.</summary>
    internal static string StretchTo(double size) =>
        $"scale=w=trunc(iw*{Number(size / 200.0)})*2:h=trunc(ih*{Number(size / 200.0)})*2";

    /// <summary>Плотность: считается на каждом кадре, поэтому медленнее обычной.</summary>
    internal static string Shade(string opacity) =>
        $"format=rgba,geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='alpha(X,Y)*min(1,max(0,({opacity})/100))'";

    /// <summary>Кладёт картинку по сдвигу и размеру, не меняя её вида.</summary>
    internal static string Place(string x, string y) =>
        $"overlay=x='(W-w)/2+W*({x})/100':y='(H-h)/2+H*({y})/100':format=auto";

    /// <summary>Вырезание фона: похожее на цвет фона становится прозрачным.</summary>
    internal static IEnumerable<string> Key(ChromaKey key)
    {
        // Больше 0,16 ffmpeg начинает вырезать и белое, поэтому захват растёт медленно.
        var similarity = Math.Clamp(0.02 + (key.Tolerance * 0.0013), 0.01, 0.2);
        var blend = Math.Clamp(0.005 + (key.Softness * 0.0025), 0.001, 0.35);
        yield return $"chromakey=color=0x{key.Color}:similarity={Number(similarity)}:blend={Number(blend)}";

        if (key.Spill > 0)
        {
            var sort = IsBlue(key.Color) ? "blue" : "green";
            yield return $"despill=type={sort}:mix={Number(key.Spill / 100.0)}";
        }
    }

    /// <summary>Вырезают синий фон, а не зелёный.</summary>
    internal static bool IsBlue(string color)
    {
        var hex = color.Replace("#", "", StringComparison.Ordinal);
        return hex.Length >= 6 && Hex(hex[4..6]) > Hex(hex[2..4]);

        static int Hex(string pair) => int.TryParse(pair, System.Globalization.NumberStyles.HexNumber, null, out var value) ? value : 0;
    }
}
