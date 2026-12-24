// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;

namespace UMC.Core.Updates;

public enum CopyKind
{
    /// <summary>Собрана разработчиком. Сама себя не обновляет.</summary>
    Development,
    Installed,
    Portable,
}

/// <summary>Копия программы на диске: откуда она взялась и как её обновить.</summary>
/// <param name="Folder">Папка, в которой лежит UMC.exe.</param>
public sealed record ProgramCopy(string Folder, CopyKind Kind)
{
    /// <summary>Этот файл есть только в портативной версии.</summary>
    public const string PortableMark = "portable.txt";

    /// <summary>С этим словом запускают новую версию, чтобы она заменила прежнюю: папка и номер прежнего процесса.</summary>
    public const string ReplaceWord = "--replace";

    /// <summary>С этими словами программа открывается после обновления: удачного и неудачного.</summary>
    public const string UpdatedWord = "--updated";
    public const string NotUpdatedWord = "--not-updated";

    private const string Program = "UMC.exe";

    // Раздел, в который Inno Setup записывает установку. Номер из installer/UMC.iss.
    private const string InstalledKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B0E5B7C1-6E5D-4C0B-9B56-7A1D5C2F43E8}_is1";

    // Прежняя программа закрывается быстро, но антивирус может держать файлы ещё несколько секунд.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    public static ProgramCopy Find(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return new ProgramCopy(
            folder,
            File.Exists(Path.Combine(folder, PortableMark)) ? CopyKind.Portable
            : File.Exists(Path.Combine(folder, "unins000.exe")) ? CopyKind.Installed
            : CopyKind.Development);
    }

    /// <summary>Куда скачивать обновление. Для портативной версии рядом: переименовать файлы можно только в пределах диска.</summary>
    public string UpdateFolder => Kind == CopyKind.Portable
        ? Path.Combine(Folder, "update")
        : Path.Combine(Path.GetTempPath(), $"{AppInfo.Name}-update");

    /// <summary>Готовит скачанный файл к установке. Возвращает программу, которую останется запустить.</summary>
    public string Prepare(string file)
    {
        if (Kind != CopyKind.Portable)
        {
            return file;
        }

        var folder = Path.Combine(UpdateFolder, "new");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        ZipFile.ExtractToDirectory(file, folder);
        File.Delete(file);
        // В архиве всё лежит в одной папке.
        var program = Path.Combine(folder, AppInfo.Name, Program);
        return File.Exists(program) ? program : throw new InvalidDataException($"В архиве нет {Program}.");
    }

    /// <summary>Запускает обновление. Оно подождёт, пока этот процесс закроется, и потом откроет программу снова.</summary>
    /// <param name="prepared">Что вернул <see cref="Prepare"/>.</param>
    public void StartUpdate(string prepared)
    {
        var id = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string[] arguments = Kind == CopyKind.Portable
            ? [ReplaceWord, Folder, id]
            :
            [
                "/SILENT", "/SP-", "/NORESTART", "/UPDATE=1", $"/WAITPID={id}", $"/DIR={Folder}",
                IsForEveryone() ? "/ALLUSERS" : "/CURRENTUSER", $"/LOG={Path.Combine(UpdateFolder, "setup.log")}",
            ];
        using var _ = Process.Start(new ProcessStartInfo(prepared, arguments) { UseShellExecute = false, WorkingDirectory = UpdateFolder });
    }

    /// <summary>Удаляет то, что осталось от прошлого обновления.</summary>
    public async Task CleanAsync()
    {
        for (var attempt = 0; attempt < 20 && Directory.Exists(UpdateFolder); attempt++)
        {
            try
            {
                Directory.Delete(UpdateFolder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Тот, кто обновлял, ещё закрывается.
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Ставит файлы новой портативной версии на место прежних. Работает в процессе новой версии, когда прежний уже закрыт.
    /// Настройки и чужие файлы не трогает. При ошибке возвращает всё как было.
    /// </summary>
    /// <param name="source">Папка новой версии. Может лежать внутри <see cref="Folder"/>.</param>
    public void Replace(string source)
    {
        var backup = Path.Combine(UpdateFolder, "old");
        Directory.CreateDirectory(backup);
        var saved = new Stack<string>();
        var placed = new Stack<string>();
        try
        {
            // UMC.exe последней: пока её не заменили, запускается прежняя.
            foreach (var path in Directory.EnumerateFileSystemEntries(source).OrderBy(p => Path.GetFileName(p) == Program).ToList())
            {
                var name = Path.GetFileName(path);
                var target = Path.Combine(Folder, name);
                if (Path.Exists(target))
                {
                    Retry(() => Move(target, Path.Combine(backup, name)));
                    saved.Push(name);
                }

                placed.Push(name);
                if (name == Program)
                {
                    // Эта программа сейчас работает: переносить её нельзя.
                    Retry(() => File.Copy(path, target, overwrite: true));
                }
                else
                {
                    Retry(() => Move(path, target));
                }
            }
        }
        catch
        {
            foreach (var name in placed)
            {
                var target = Path.Combine(Folder, name);
                if (Directory.Exists(target))
                {
                    Retry(() => Directory.Delete(target, recursive: true));
                }
                else
                {
                    Retry(() => File.Delete(target));
                }
            }

            foreach (var name in saved)
            {
                Retry(() => Move(Path.Combine(backup, name), Path.Combine(Folder, name)));
            }

            throw;
        }
    }

    /// <summary>Открывает программу из этой папки.</summary>
    public void Open(string word)
    {
        using var _ = Process.Start(new ProcessStartInfo(Path.Combine(Folder, Program), [word]) { UseShellExecute = false, WorkingDirectory = Folder });
    }

    /// <summary>Ждёт, пока закроется процесс.</summary>
    /// <returns>false, если он так и работает.</returns>
    public static bool WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WaitForExit(TimeSpan.FromMinutes(1));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // Уже закрылся.
            return true;
        }
    }

    // Программу могли поставить и себе, и всем: важно, какая из копий работает.
    private bool IsForEveryone()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var key = Registry.LocalMachine.OpenSubKey(InstalledKey);
        return key?.GetValue("InstallLocation") is string { Length: > 0 } place
            && Path.TrimEndingDirectorySeparator(place).Equals(Folder, StringComparison.OrdinalIgnoreCase);
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from))
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    private static void Retry(Action action)
    {
        for (var watch = Stopwatch.StartNew(); ;)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && watch.Elapsed < Patience)
            {
                Thread.Sleep(300);
            }
        }
    }
}
