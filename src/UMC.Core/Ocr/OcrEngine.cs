// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Text;
using UMC.Core.FFmpeg;

namespace UMC.Core.Ocr;

/// <summary>Движок распознавания: получает картинку и отдаёт текст.</summary>
public interface IOcrEngine
{
    /// <summary>Как движок называется в интерфейсе — «Tesseract 5».</summary>
    string Name { get; }

    /// <summary>Есть ли чем распознавать.</summary>
    bool IsReady { get; }

    /// <summary>Читает текст с картинки. Пустая строка — ничего не разобрать.</summary>
    Task<string> ReadAsync(OcrImage image, CancellationToken cancellationToken = default);
}

/// <summary>Где лежит Tesseract: он распознаёт русский и английский без интернета, как FFmpeg.</summary>
public sealed record OcrTools(string Program)
{
    /// <summary>Переменная окружения: папка с tesseract, для разработки и тестов.</summary>
    public const string DirectoryVariable = "UMC_TESSERACT_DIR";

    /// <summary>Ищет Tesseract: переменная окружения, папка tesseract рядом с программой, затем PATH.</summary>
    public static OcrTools? Find()
    {
        var name = OperatingSystem.IsWindows() ? "tesseract.exe" : "tesseract";
        string?[] folders =
        [
            Environment.GetEnvironmentVariable(DirectoryVariable),
            Path.Combine(AppContext.BaseDirectory, "tesseract"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator),
        ];

        foreach (var folder in folders.OfType<string>().Where(f => f.Length > 0))
        {
            var program = Path.Combine(folder, name);
            if (File.Exists(program))
            {
                return new OcrTools(Path.GetFullPath(program));
            }
        }

        return null;
    }
}

/// <summary>Распознавание через Tesseract: та же программа, что в системах распознавания и сканерах.</summary>
/// <remarks>
/// Tesseract ставится рядом с программой в папку tesseract, как FFmpeg в папку ffmpeg.
/// Русский и английский языки идут с ним; без интернета он работает так же.
/// </remarks>
public sealed class TesseractOcr(string program, string languages = "rus+eng") : IOcrEngine
{
    public string Name => "Tesseract";

    public bool IsReady => File.Exists(program);

    public async Task<string> ReadAsync(OcrImage image, CancellationToken cancellationToken = default)
    {
        if (!IsReady || image.IsBlank())
        {
            return "";
        }

        // Мелкий шрифт распознаётся лучше, если увеличить его и оставить только чёрное с белым.
        var file = Path.Combine(Path.GetTempPath(), $"umc-ocr-{Guid.NewGuid():N}.pgm");
        try
        {
            await File.WriteAllBytesAsync(file, image.Scale(2).Binarize().ToPgm(), cancellationToken).ConfigureAwait(false);
            var (result, output) = await ExternalProcess.ReadBytesAsync(
                program,
                [file, "stdout", "-l", languages, "--psm", "6"],
                cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? Text(Encoding.UTF8.GetString(output)) : "";
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Убирает мусор распознавания: пустые строки, лишние пробелы, случайные чёрточки по краям.</summary>
    public static string Text(string raw)
    {
        var lines = raw.ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('|', '_', '~', ' '))
            .Where(l => l.Length > 0)
            .ToArray();
        return string.Join("\n", lines);
    }
}
