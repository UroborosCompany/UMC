// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Conversion;
using UMC.Core.FFmpeg;
using UMC.Core.Media;

namespace UMC.Core.Montages;

/// <summary>Миниатюры, поставленные друг под другом. У переходов несколько кадров: они показывают движение.</summary>
/// <param name="Frames">Кадры BGRA шириной <see cref="MontagePreviews.Width"/>; в каждом все миниатюры.</param>
/// <param name="Count">Сколько миниатюр в кадре.</param>
public sealed record PreviewSheet(IReadOnlyList<byte[]> Frames, int Count);

/// <summary>
/// Показывает переходы и стили на кадрах самого видео. Картинку строит тот же граф, что и готовый файл,
/// поэтому миниатюра не обещает лишнего.
/// </summary>
public sealed class MontagePreviews(FfmpegTools tools)
{
    public const int Width = 150;
    public const int Height = 84;

    /// <summary>
    /// Сколько кадров перехода в секунду. Он длится ровно секунду. Все миниатюры лежат в памяти сразу,
    /// поэтому у длинного списка видов кадров меньше: полсотни переходов в двенадцать кадров – это 29 МБ.
    /// </summary>
    public const int Rate = 12;

    /// <summary>Все переходы по порядку <see cref="TransitionKind"/> между последним кадром куска и первым кадром следующего.</summary>
    /// <param name="joint">Номер первого из двух кусков.</param>
    /// <returns>null, если кадры прочитать не удалось.</returns>
    public Task<PreviewSheet?> TransitionsAsync(Montage montage, MontageFormat format, int joint, CancellationToken cancellationToken)
    {
        var (first, second) = (montage.Clips[joint], montage.Clips[joint + 1]);
        var kinds = Enum.GetValues<TransitionKind>();
        List<string> graph = [];
        foreach (var (clip, input) in new[] { (first, 0), (second, 1) })
        {
            graph.Add($"{Still(montage, clip, format, input, input)},tpad=stop=-1:stop_mode=clone,trim=end_frame={Rate},setpts=N/{Rate}/TB,"
                + $"split={kinds.Length}{string.Concat(kinds.Select((_, i) => $"[p{input}_{i}]"))}");
        }

        graph.AddRange(kinds.Select((kind, i) => kind == TransitionKind.Cut
            // Без перехода кадр просто сменяется в середине.
            ? $"[p0_{i}][p1_{i}]overlay=enable='gte(n,{Rate / 2})'[r{i}]"
            : $"[p0_{i}][p1_{i}]xfade=transition={MontageGraph.Name(kind)}:duration=1:offset=0[r{i}]"));

        // Три кадра запаса от конца куска: у самого последнего кадра ffmpeg может не отдать ни одного.
        var last = Math.Max(first.Start.TotalSeconds, first.End.TotalSeconds - (3.0 / Math.Max(1, first.Video.FrameRate ?? 25)));
        return RunAsync([.. Input(first, last), .. Input(second, second.Start.TotalSeconds)], graph, kinds.Length, Rate, cancellationToken);
    }

    /// <summary>Все стили по порядку <see cref="PictureStyle"/> на одном кадре куска. Остальные его эффекты сохраняются.</summary>
    /// <param name="time">Место в исходном файле.</param>
    /// <returns>null, если кадр прочитать не удалось.</returns>
    public Task<PreviewSheet?> StylesAsync(Montage montage, MontageFormat format, int index, TimeSpan time, CancellationToken cancellationToken)
    {
        var clip = montage.Clips[index];
        var styles = Enum.GetValues<PictureStyle>();
        var graph = styles.Select((style, i) =>
            $"{Still(montage, clip with { Effects = clip.Effects with { Style = style, Caption = null } }, format, 0, i)}[r{i}]").ToList();
        // У самого конца файла кадра может уже не быть.
        var from = Math.Clamp(time.TotalSeconds, 0, Math.Max(0, clip.Source.Duration!.Value.TotalSeconds - 0.1));
        return RunAsync(Input(clip, from), graph, styles.Length, 1, cancellationToken);
    }

    private static string[] Input(MontageClip clip, double from) =>
        ["-ss", MontageGraph.Number(Math.Max(0, from - 0.001)), "-t", "1", "-i", FfmpegTools.FileUrl(clip.Source.Path)];

    /// <summary>Один кадр куска со всеми эффектами. Ролик другой формы получает поля.</summary>
    private static string Still(Montage montage, MontageClip clip, MontageFormat format, int input, int tag)
    {
        var scale = Math.Min((double)Width / format.Size.Width, (double)Height / format.Size.Height);
        var size = new FrameSize(MontageFormat.Even(format.Size.Width * scale), MontageFormat.Even(format.Size.Height * scale));
        var picture = MontageGraph.Picture(montage, clip with { Speed = 1 }, input, Rate, new MontagePicture(size, "yuv420p", IsPreview: true), $"g{tag}");
        return $"{picture},trim=end_frame=1,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2";
    }

    private async Task<PreviewSheet?> RunAsync(string[] inputs, List<string> graph, int count, int frames, CancellationToken cancellationToken)
    {
        graph.Add($"{string.Concat(Enumerable.Range(0, count).Select(i => $"[r{i}]"))}vstack=inputs={count}[v]");
        var (result, bytes) = await ExternalProcess.ReadBytesAsync(
            tools.Ffmpeg,
            [
                "-hide_banner", "-nostdin", "-v", "error", .. inputs, "-filter_complex", string.Join(';', graph),
                "-map", "[v]", "-frames:v", $"{frames}", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1",
            ],
            cancellationToken).ConfigureAwait(false);
        var size = Width * Height * 4 * count;
        return result.ExitCode == 0 && bytes.Length == size * frames ? new PreviewSheet([.. bytes.Chunk(size)], count) : null;
    }
}
