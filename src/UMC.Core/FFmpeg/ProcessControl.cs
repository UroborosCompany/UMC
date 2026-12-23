// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace UMC.Core.FFmpeg;

/// <summary>Приостанавливает и продолжает работу ffmpeg. Сам он паузы не умеет, поэтому замораживаем процесс.</summary>
public sealed class PauseSwitch
{
    private readonly Lock _lock = new();
    private Process? _process;
    private bool _isPaused;

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            lock (_lock)
            {
                if (_isPaused == value)
                {
                    return;
                }

                _isPaused = value;
                if (_process is not null)
                {
                    ProcessControl.Freeze(_process, value);
                }
            }
        }
    }

    internal void Attach(Process process)
    {
        lock (_lock)
        {
            _process = process;
            if (_isPaused)
            {
                ProcessControl.Freeze(process, true);
            }
        }
    }

    internal void Detach()
    {
        lock (_lock)
        {
            _process = null;
        }
    }
}

internal static class ProcessControl
{
    private static readonly Lazy<IntPtr> KillOnExitJob = new(CreateKillOnExitJob);

    public static void Freeze(Process process, bool freeze)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                _ = freeze ? NtSuspendProcess(process.Handle) : NtResumeProcess(process.Handle);
            }
            else
            {
                const int sigCont = 18, sigStop = 19;
                _ = Kill(process.Id, freeze ? sigStop : sigCont);
            }
        }
        catch (InvalidOperationException)
        {
            // Уже завершился сам.
        }
    }

    /// <summary>Windows сама завершит процесс, если UMC закроется или аварийно остановится.</summary>
    public static void KillWithUs(Process process)
    {
        if (OperatingSystem.IsWindows() && KillOnExitJob.Value != IntPtr.Zero)
        {
            try
            {
                AssignProcessToJobObject(KillOnExitJob.Value, process.Handle);
            }
            catch (InvalidOperationException)
            {
                // Уже завершился сам.
            }
        }
    }

    public static void LowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Уже завершился или нет прав: работаем с обычным приоритетом.
        }
    }

    private static IntPtr CreateKillOnExitJob()
    {
        const int extendedLimitInformation = 9;
        const uint killOnJobClose = 0x2000;

        if (!OperatingSystem.IsWindows())
        {
            return IntPtr.Zero;
        }

        // Дескриптор намеренно не закрываем: это сделает Windows вместе с процессом UMC.
        var job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new ExtendedLimits { Basic = { LimitFlags = killOnJobClose } };
        SetInformationJobObject(job, extendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>());
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("ntdll"), SupportedOSPlatform("windows")]
    private static extern int NtSuspendProcess(IntPtr process);

    [DllImport("ntdll"), SupportedOSPlatform("windows")]
    private static extern int NtResumeProcess(IntPtr process);

    [DllImport("kernel32", CharSet = CharSet.Unicode), SupportedOSPlatform("windows")]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32"), SupportedOSPlatform("windows")]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, uint size);

    [DllImport("kernel32"), SupportedOSPlatform("windows")]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("libc", EntryPoint = "kill"), UnsupportedOSPlatform("windows")]
    private static extern int Kill(int process, int signal);
}
