// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Text.RegularExpressions;

namespace UMC.Core.Conversion;

/// <summary>
/// Временные файлы конвертера. Их список лежит на диске, пока файлы не удалены: если программу закрыли аварийно
/// или файл кто-то держит, его уберёт следующий запуск.
/// </summary>
/// <param name="folder">Где хранить список; null — не хранить.</param>
public sealed partial class TemporaryFiles(string? folder = null)
{
    private const string ListPrefix = "unfinished-";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly HashSet<string> _paths = [];
    private FileStream? _list;

    /// <summary>Запоминает пути до того, как по ним появятся файлы.</summary>
    /// <param name="paths">Имена только вида «UMC-1a2b3c4d.…»: остальные при уборке не трогаем.</param>
    public void Add(params IEnumerable<string> paths)
    {
        lock (_lock)
        {
            var added = paths.Where(_paths.Add).ToList();
            if (folder is null || added.Count == 0)
            {
                return;
            }

            try
            {
                if (_list is null)
                {
                    Directory.CreateDirectory(folder);
                    // Открытый список другая копия программы прочитать не может: так она видит, что его хозяин ещё работает.
                    _list = new FileStream(
                        Path.Combine(folder, $"{ListPrefix}{Guid.NewGuid():N}.txt"),
                        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                }

                _list.Write(System.Text.Encoding.UTF8.GetBytes(string.Concat(added.Select(p => p + "\n"))));
                _list.Flush(flushToDisk: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Без списка файлы всё равно удалятся, если программа закроется как обычно.
            }
        }
    }

    /// <summary>Удаляет файлы и папки. Если их кто-то держит, ждёт недолго, а потом пробует дальше в фоне.</summary>
    public async Task RemoveAsync(params IEnumerable<string> paths)
    {
        var time = Stopwatch.StartNew();
        var left = paths.ToList();
        while (true)
        {
            left.RemoveAll(TryRemove);
            if (left.Count == 0)
            {
                return;
            }

            if (time.Elapsed > Patience)
            {
                _ = KeepRemovingAsync(left);
                return;
            }

            // Сразу после остановки ffmpeg файл может держать антивирус: обычно меньше 0,1 с, но на занятом компьютере и несколько секунд.
            await Task.Delay(100).ConfigureAwait(false);
        }
    }

    /// <summary>Убирает то, что осталось от копий программы, которые уже не работают.</summary>
    public async Task CleanAsync()
    {
        if (folder is null || !Directory.Exists(folder))
        {
            return;
        }

        List<string> found = [];
        foreach (var path in Directory.GetFiles(folder, ListPrefix + "*.txt"))
        {
            try
            {
                using var list = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 4096, FileOptions.DeleteOnClose);
                using var reader = new StreamReader(list);
                var lines = reader.ReadToEnd().Split('\n').Where(p => OurName().IsMatch(Path.GetFileName(p))).ToList();
                // Сначала в свой список, и только потом чужой удалится.
                Add(lines);
                found.AddRange(lines);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Эта копия ещё работает и уберёт за собой сама.
            }
        }

        await RemoveAsync(found).ConfigureAwait(false);
    }

    private async Task KeepRemovingAsync(List<string> left)
    {
        while (left.Count > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            left.RemoveAll(TryRemove);
        }
    }

    private bool TryRemove(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
            else if (!Directory.Exists(Path.GetPathRoot(path)))
            {
                // Флешку вынули: файл остался на ней.
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        Forget(path);
        return true;
    }

    private void Forget(string path)
    {
        lock (_lock)
        {
            _paths.Remove(path);
            if (_paths.Count > 0 || _list is null)
            {
                return;
            }

            // Удалять больше нечего: список не нужен.
            var name = _list.Name;
            _list.Dispose();
            _list = null;
            try
            {
                File.Delete(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Его уберёт следующий запуск.
            }
        }
    }

    [GeneratedRegex(@"^UMC-[0-9a-f]{8}\.")]
    private static partial Regex OurName();
}
