// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Montages;

/// <summary>Как значение идёт от одной точки движения к следующей.</summary>
public enum MotionEase
{
    /// <summary>Плавно: медленно трогается и мягко останавливается.</summary>
    Smooth,

    /// <summary>Равномерно.</summary>
    Even,

    /// <summary>Скачком: значение меняется только в самой точке.</summary>
    Hold,
}

/// <summary>Точка движения: где и какое значение.</summary>
/// <param name="At">Секунды от начала куска.</param>
public readonly record struct MotionPoint(double At, double Value);

/// <summary>Одно движение: какое значение в начале и в каких местах оно меняется.</summary>
public sealed record MotionTrack
{
    /// <summary>Точки ближе этого сливаются в одну, секунд.</summary>
    public const double Step = 0.05;

    /// <summary>Значение, пока точек нет.</summary>
    public double Start { get; init; }

    /// <summary>Точки по порядку времени.</summary>
    public IReadOnlyList<MotionPoint> Points { get; init; } = [];

    /// <summary>Значение меняется по ходу куска.</summary>
    public bool IsMoved => Points.Count > 0;

    /// <summary>Значение в это время. Края держатся за ближнюю точку.</summary>
    public double At(double seconds, MotionEase ease)
    {
        if (Points.Count == 0)
        {
            return Start;
        }

        if (seconds <= Points[0].At)
        {
            return Points[0].Value;
        }

        if (seconds >= Points[^1].At)
        {
            return Points[^1].Value;
        }

        for (var i = 1; i < Points.Count; i++)
        {
            var (done, next) = (Points[i - 1], Points[i]);
            if (seconds > next.At)
            {
                continue;
            }

            var part = Math.Clamp((seconds - done.At) / Math.Max(0.0005, next.At - done.At), 0, 1);
            var ease2 = ease switch
            {
                MotionEase.Hold => 0,
                MotionEase.Even => part,
                _ => part * part * (3 - (2 * part)),
            };
            return done.Value + ((next.Value - done.Value) * ease2);
        }

        return Points[^1].Value;
    }

    /// <summary>Ближайшая точка раньше этого времени; null – такой нет.</summary>
    public double? Previous(double seconds) =>
        Points.Where(p => p.At < seconds - (Step / 2)).Select(p => (double?)p.At).LastOrDefault();

    /// <summary>Ближайшая точка позже этого времени; null – такой нет.</summary>
    public double? Next(double seconds) =>
        Points.Where(p => p.At > seconds + (Step / 2)).Select(p => (double?)p.At).FirstOrDefault();

    /// <summary>Есть ли точка ровно в это время.</summary>
    public bool Has(double seconds) => Points.Any(p => Math.Abs(p.At - seconds) < Step / 2);

    /// <summary>Ставит точку: прежняя на том же месте заменяется.</summary>
    public MotionTrack With(double at, double value)
    {
        var others = Points.Where(p => Math.Abs(p.At - at) >= Step / 2).ToList();
        others.Add(new MotionPoint(Math.Max(0, at), value));
        return this with { Points = [.. others.OrderBy(p => p.At)] };
    }

    /// <summary>Убирает точку в это время.</summary>
    public MotionTrack Without(double at) => this with { Points = [.. Points.Where(p => Math.Abs(p.At - at) >= Step / 2)] };

    /// <summary>Все точки убраны.</summary>
    public MotionTrack Cleared() => this with { Points = [] };

    public bool Equals(MotionTrack? other) => other is not null && Start.Equals(other.Start) && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => HashCode.Combine(Start, Points.Count);
}

/// <summary>
/// Движение куска по ходу времени: куда он сдвинут, какого размера, насколько повёрнут и насколько плотный.
/// Значение в начале – то, что стоит в настройках куска; точки меняют его по ходу.
/// </summary>
public sealed record Motion
{
    public static Motion None { get; } = new();

    /// <summary>Сдвиг вбок, проценты ширины кадра.</summary>
    public MotionTrack X { get; init; } = new();

    /// <summary>Сдвиг вниз, проценты высоты кадра.</summary>
    public MotionTrack Y { get; init; } = new();

    /// <summary>Размер, проценты.</summary>
    public MotionTrack Size { get; init; } = new() { Start = 100 };

    /// <summary>Поворот по часовой стрелке, градусы.</summary>
    public MotionTrack Rotate { get; init; } = new();

    /// <summary>Плотность, проценты.</summary>
    public MotionTrack Opacity { get; init; } = new() { Start = 100 };

    /// <summary>Как идут значения между точками.</summary>
    public MotionEase Ease { get; init; } = MotionEase.Smooth;

    /// <summary>Есть хоть одна точка движения.</summary>
    public bool HasKeys => X.IsMoved || Y.IsMoved || Size.IsMoved || Rotate.IsMoved || Opacity.IsMoved;

    /// <summary>Кусок сдвинут, уменьшен или повёрнут – даже без точек.</summary>
    public bool IsChanged => HasKeys || X.Start != 0 || Y.Start != 0 || Size.Start != 100 || Rotate.Start != 0 || Opacity.Start != 100;

    /// <summary>Все точки убраны, значения в начале остались.</summary>
    public Motion Cleared() => this with { X = X.Cleared(), Y = Y.Cleared(), Size = Size.Cleared(), Rotate = Rotate.Cleared(), Opacity = Opacity.Cleared() };
}

/// <summary>
/// Вырезание однотонного фона: зелёного или синего. Всё, что похоже на выбранный цвет, становится прозрачным,
/// и снизу видно то, что лежит под куском.
/// </summary>
public sealed record ChromaKey
{
    public static ChromaKey Off { get; } = new();

    public bool IsOn { get; init; }

    /// <summary>Цвет фона вида «00B140».</summary>
    public string Color { get; init; } = "00B140";

    /// <summary>Сколько оттенков вокруг цвета фона считать фоном: от 0 до 100.</summary>
    public int Tolerance { get; init; } = 34;

    /// <summary>Насколько мягким делать край: от 0 до 100.</summary>
    public int Softness { get; init; } = 22;

    /// <summary>Убрать зелёный или синий отсвет с того, что осталось: от 0 до 100.</summary>
    public int Spill { get; init; } = 70;

    public bool Equals(ChromaKey? other) => other is not null && IsOn == other.IsOn && Color == other.Color
        && Tolerance == other.Tolerance && Softness == other.Softness && Spill == other.Spill;

    public override int GetHashCode() => HashCode.Combine(IsOn, Color, Tolerance, Softness, Spill);
}
