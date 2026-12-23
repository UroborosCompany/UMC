// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;

namespace UMC.Core.FFmpeg;

/// <summary>Какие кодеки умеет каждая видеокарта этого компьютера.</summary>
public sealed class EncoderSupport(IEnumerable<(VideoDevice Device, VideoCodec Codec)> working)
{
    private readonly HashSet<(VideoDevice, VideoCodec)> _working = [.. working];

    /// <summary>Видеокарт нет, всё кодирует процессор.</summary>
    public static EncoderSupport CpuOnly { get; } = new([]);

    /// <summary>Процессор умеет все кодеки: его кодировщики встроены в FFmpeg.</summary>
    public bool Supports(VideoDevice device, VideoCodec codec) =>
        device == VideoDevice.Cpu || _working.Contains((device, codec));

    /// <summary>То же, но только с видеокартами, которые пользователь не выключил.</summary>
    public EncoderSupport Only(Func<VideoDevice, bool> isEnabled) => new(_working.Where(w => isEnabled(w.Item1)));

    public bool IsPresent(VideoDevice device) =>
        device == VideoDevice.Cpu || _working.Any(w => w.Item1 == device);
}

/// <summary>
/// Проверяет видеокарты пробным кодированием. Списку кодировщиков в FFmpeg верить нельзя:
/// он одинаков на всех компьютерах, даже без видеокарты или с устаревшим драйвером.
/// </summary>
public static class EncoderProbe
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    public static async Task<EncoderSupport> RunAsync(FfmpegTools tools, CancellationToken cancellationToken = default)
    {
        var candidates =
            from device in Enum.GetValues<VideoDevice>()
            where device != VideoDevice.Cpu
            from codec in Enum.GetValues<VideoCodec>()
            where VideoEncoders.Name(codec, device) is not null
            select (device, codec);

        // Каждая проверка занимает около 200 МБ памяти: все сразу подвесили бы слабый компьютер.
        using var places = new SemaphoreSlim(2);
        var results = await Task.WhenAll(candidates.Select(async pair =>
        {
            await places.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return (pair, (await TryAsync(tools, pair.device, pair.codec, cancellationToken).ConfigureAwait(false)).Works);
            }
            finally
            {
                places.Release();
            }
        })).ConfigureAwait(false);
        return new EncoderSupport(results.Where(r => r.Works).Select(r => r.pair));
    }

    /// <summary>Кодирует несколько кадров с теми же настройками, что и настоящая задача.</summary>
    /// <returns>Получилось ли и что ответил ffmpeg.</returns>
    internal static async Task<(bool Works, string Log)> TryAsync(
        FfmpegTools tools,
        VideoDevice device,
        VideoCodec codec,
        CancellationToken cancellationToken,
        RateControl? rate = null,
        EncodingSpeed speed = EncodingSpeed.Balanced)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);

        var plan = new EncodeVideo(0, codec, rate ?? new RateControl.Quality(21), speed, device);
        try
        {
            var result = await ExternalProcess.RunAsync(
                tools.Ffmpeg,
                [
                    "-hide_banner", "-nostdin", "-v", "error",
                    "-f", "lavfi", "-i", "color=black:s=640x360:r=30", "-frames:v", "10",
                    .. VideoEncoders.Arguments(plan, 0, highBitDepth: false),
                    "-f", "null", "-",
                ],
                _ => { },
                limit.Token).ConfigureAwait(false);
            return (result.ExitCode == 0, result.Log);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Драйвер завис.
            return (false, "timeout");
        }
    }
}
