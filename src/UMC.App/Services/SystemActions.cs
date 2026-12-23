// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UMC.App.Services;

/// <summary>Просьбы к Windows: открыть папку, уснуть, выключиться, подсветить окно.</summary>
public static partial class SystemActions
{
    /// <summary>Открывает папку и выделяет в ней файл.</summary>
    public static void ShowInFolder(string file)
    {
        if (OperatingSystem.IsWindows() && File.Exists(file))
        {
            // Проводник понимает только такую запись, со своими кавычками.
            Run(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\""));
        }
        else if (Path.GetDirectoryName(file) is { Length: > 0 } folder && Directory.Exists(folder))
        {
            Open(folder);
        }
    }

    /// <summary>Открывает папку, файл или ссылку программой по умолчанию.</summary>
    public static void Open(string target) => Run(new ProcessStartInfo(target) { UseShellExecute = true });

    public static void Sleep()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetSuspendState(false, false, false);
        }
    }

    public static void ShutDown()
    {
        if (OperatingSystem.IsWindows())
        {
            Run(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true });
        }
    }

    /// <summary>Мигает кнопкой программы на панели задач, пока окно не откроют.</summary>
    public static void Flash(IntPtr window)
    {
        if (OperatingSystem.IsWindows())
        {
            const uint tray = 2, untilForeground = 12;
            var info = new FlashInfo { Window = window, Flags = tray | untilForeground, Count = 3 };
            info.Size = (uint)Marshal.SizeOf(info);
            _ = FlashWindowEx(ref info);
        }
    }

    private static void Run(ProcessStartInfo start)
    {
        try
        {
            using var _ = Process.Start(start);
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            // Нечем открыть: например, в системе нет браузера.
            Trace.TraceWarning(e.Message);
        }
    }

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SetSuspendState(
        [MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool disableWakeEvents);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }
}
