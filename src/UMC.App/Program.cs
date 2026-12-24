// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using UMC.App.Services;
using UMC.Core.Updates;

namespace UMC.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        args is [ProgramCopy.ReplaceWord, var folder, var process]
            ? Replace(new ProgramCopy(folder, CopyKind.Portable), int.Parse(process, CultureInfo.InvariantCulture))
            : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Нужен также дизайнеру Avalonia.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    /// <summary>Новая портативная версия ставит себя на место прежней, открывает её и закрывается.</summary>
    private static int Replace(ProgramCopy old, int process)
    {
        try
        {
            if (!ProgramCopy.WaitForExit(process))
            {
                throw new TimeoutException("Прежняя версия не закрылась.");
            }

            old.Replace(AppContext.BaseDirectory);
        }
        catch (Exception e)
        {
            new ErrorLog(AppServices.FolderFor(old.Folder)).Write(e);
            old.Open(ProgramCopy.NotUpdatedWord);
            return 1;
        }

        old.Open(ProgramCopy.UpdatedWord);
        return 0;
    }
}
