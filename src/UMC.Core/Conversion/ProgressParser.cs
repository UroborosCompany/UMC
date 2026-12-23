// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;

namespace UMC.Core.Conversion;

/// <summary>Собирает ход работы из строк «ключ=значение», которые ffmpeg пишет по параметру -progress.</summary>
/// <param name="duration">Ожидаемая длительность результата, если известна.</param>
public sealed class ProgressParser(TimeSpan? duration)
{
    private double? _speed;
    private long? _size;
    private long? _frame;
    private double? _framesPerSecond;

    public TimeSpan Position { get; private set; }

    /// <returns>Состояние, когда пришёл весь блок строк, иначе null.</returns>
    public ConversionProgress? Add(string line)
    {
        var separator = line.IndexOf('=');
        if (separator < 0)
        {
            return null;
        }

        var value = line.AsSpan(separator + 1).Trim();
        switch (line.AsSpan(0, separator))
        {
            case "out_time_us" when long.TryParse(value, CultureInfo.InvariantCulture, out var microseconds) && microseconds > 0:
                Position = TimeSpan.FromMicroseconds(microseconds);
                break;

            case "speed":
                _speed = double.TryParse(value.TrimEnd('x'), CultureInfo.InvariantCulture, out var speed) && speed > 0
                    ? speed
                    : null;
                break;

            case "frame":
                _frame = long.TryParse(value, CultureInfo.InvariantCulture, out var frame) && frame > 0 ? frame : null;
                break;

            case "fps":
                _framesPerSecond = double.TryParse(value, CultureInfo.InvariantCulture, out var rate) && rate > 0 ? rate : null;
                break;

            case "total_size":
                _size = long.TryParse(value, CultureInfo.InvariantCulture, out var size) ? size : null;
                break;

            // Последняя строка каждого блока.
            case "progress":
                return Snapshot();
        }

        return null;
    }

    private ConversionProgress Snapshot()
    {
        if (duration is not { } total || total <= TimeSpan.Zero)
        {
            return new ConversionProgress(Position, null, _speed, null, _size)
            {
                Frame = _frame,
                FramesPerSecond = _framesPerSecond,
            };
        }

        var left = total > Position ? total - Position : TimeSpan.Zero;
        return new ConversionProgress(
            Position,
            Math.Min(1, Position / total),
            _speed,
            _speed is { } speed ? left / speed : null,
            _size)
        {
            Frame = _frame,
            FramesPerSecond = _framesPerSecond,
        };
    }
}
