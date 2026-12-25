// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Text.RegularExpressions;
using UMC.Core.FFmpeg;

namespace UMC.Core.Media;

/// <summary>Запись голоса с микрофона: ffmpeg слушает устройство и пишет файл без сжатия.</summary>
public sealed partial class VoiceRecorder(FfmpegTools tools) : IDisposable
{
    private Process? _process;

    public bool IsRecording => _process is { HasExited: false };

    /// <summary>Микрофоны в списке устройств ffmpeg: строки вида «"Микрофон (Realtek)" (audio)».</summary>
    public static IReadOnlyList<string> Devices(string output) =>
        [.. Device().Matches(output).Select(m => m.Groups[1].Value).Distinct()];

    /// <summary>Аргументы перечисления устройств записи: ffmpeg перечисляет их вместо записи.</summary>
    public static IReadOnlyList<string> ListArguments => ["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"];

    /// <summary>Аргументы записи: без сжатия, чтобы голос не портился.</summary>
    public static IReadOnlyList<string> Arguments(string? device, string path, bool isWindows) =>
        isWindows
            ? ["-hide_banner", "-v", "error", "-f", "dshow", "-i", $"audio={device ?? ""}", "-c:a", "pcm_s16le", "-y", FfmpegTools.FileUrl(path)]
            : ["-hide_banner", "-v", "error", "-f", "alsa", "-i", device ?? "default", "-c:a", "pcm_s16le", "-y", FfmpegTools.FileUrl(path)];

    /// <summary>Микрофоны этого компьютера. Пусто – записывать не с чего.</summary>
    public async Task<IReadOnlyList<string>> FindAsync(CancellationToken cancellationToken)
    {
        // Устройства записи есть только в Windows: в других системах они называются иначе.
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return Devices(await RunAsync(ListArguments, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Начинает запись в файл. Прошлую запись нужно остановить.</summary>
    /// <param name="device">Название микрофона из <see cref="Devices"/>.</param>
    public void Start(string path, string? device = null)
    {
        if (IsRecording)
        {
            throw new InvalidOperationException("Запись уже идёт.");
        }

        var start = new ProcessStartInfo(tools.Ffmpeg, Arguments(device, path, OperatingSystem.IsWindows()))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        _process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить запись.");
    }

    /// <summary>Останавливает запись и дожидается файла.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_process is not { } process)
        {
            return;
        }

        try
        {
            // ffmpeg заканчивает файл по «q»: так запись не обрывается на середине кадра.
            await process.StandardInput.WriteLineAsync("q".AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
        }
        finally
        {
            process.Dispose();
            _process = null;
        }
    }

    public void Dispose()
    {
        if (_process is { HasExited: false } process)
        {
            process.Kill(entireProcessTree: true);
            process.Dispose();
        }

        _process = null;
    }

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(tools.Ffmpeg, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg не запустился.");
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        // Список устройств ffmpeg печатает как ошибку.
        return output + await error.ConfigureAwait(false);
    }

    [GeneratedRegex("\"([^\"]+)\"\\s*\\(audio\\)")]
    private static partial Regex Device();
}
