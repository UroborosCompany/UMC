// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace UMC.Core.FFmpeg;

/// <param name="Log">Последние строки потока ошибок.</param>
internal sealed record ProcessResult(int ExitCode, string Log);

internal static class ExternalProcess
{
    private const int LogLines = 200;

    /// <summary>Запускает программу и ждёт её завершения. При отмене процесс уже остановлен к моменту исключения.</summary>
    /// <param name="pause">Не null для долгой работы: её можно приостановить, и она уступает процессор другим программам.</param>
    public static Task<ProcessResult> RunAsync(
        string program,
        IEnumerable<string> arguments,
        Action<string> onOutputLine,
        CancellationToken cancellationToken,
        PauseSwitch? pause = null) =>
        RunAsync(program, arguments, reader => ReadLinesAsync(reader, onOutputLine), cancellationToken, pause);

    /// <summary>То же для программы, которая пишет в поток вывода двоичные данные.</summary>
    public static async Task<(ProcessResult Result, byte[] Output)> ReadBytesAsync(
        string program,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        var result = await ReadStreamAsync(
            program,
            arguments,
            stream => stream.CopyToAsync(memory, CancellationToken.None),
            cancellationToken).ConfigureAwait(false);
        return (result, memory.ToArray());
    }

    /// <summary>То же, но данные разбираются по мере поступления. Пока их не читают, программа ждёт.</summary>
    public static Task<ProcessResult> ReadStreamAsync(
        string program,
        IEnumerable<string> arguments,
        Func<Stream, Task> read,
        CancellationToken cancellationToken,
        PauseSwitch? pause = null) =>
        RunAsync(program, arguments, reader => read(reader.BaseStream), cancellationToken, pause);

    private static async Task<ProcessResult> RunAsync(
        string program,
        IEnumerable<string> arguments,
        Func<StreamReader, Task> readOutput,
        CancellationToken cancellationToken,
        PauseSwitch? pause)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var start = new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment["AV_LOG_FORCE_NOCOLOR"] = "1";

        using var process = Process.Start(start)!;
        ProcessControl.KillWithUs(process);
        if (pause is not null)
        {
            ProcessControl.LowerPriority(process);
            pause.Attach(process);
        }

        var log = new Queue<string>();
        var output = readOutput(process.StandardOutput);
        var errors = ReadLinesAsync(process.StandardError, line =>
        {
            if (log.Count == LogLines)
            {
                log.Dequeue();
            }

            log.Enqueue(line);
        });

        try
        {
            // WhenEach, а не WhenAll: ошибка в обработчике одного потока должна сразу остановить процесс.
            await foreach (var finished in Task.WhenEach(output, errors).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                await finished.ConfigureAwait(false);
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await StopAsync(process).ConfigureAwait(false);
            throw;
        }
        finally
        {
            pause?.Detach();
        }

        return new ProcessResult(process.ExitCode, string.Join(Environment.NewLine, log));
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            onLine(line);
        }
    }

    private static async Task StopAsync(Process process)
    {
        try
        {
            // Не всё дерево: дочерних процессов у ffmpeg нет, а их поиск в Windows иногда падает.
            process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            // Уже завершился сам.
        }

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
