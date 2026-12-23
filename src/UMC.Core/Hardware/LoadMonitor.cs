// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using UMC.Core.Conversion;

namespace UMC.Core.Hardware;

/// <summary>Загрузка процессора и видеокарт в процентах, как в диспетчере задач. Вызывать не чаще раза в секунду.</summary>
public sealed class LoadMonitor : IDisposable
{
    private readonly WindowsGpuCounters? _gpu = OperatingSystem.IsWindows() ? WindowsGpuCounters.Open() : null;
    private (long Idle, long Total)? _previous;

    /// <summary>Устройства, для которых загрузка известна.</summary>
    public IReadOnlyDictionary<VideoDevice, double> Read()
    {
        var load = OperatingSystem.IsWindows() && _gpu is not null ? _gpu.Read() : [];
        if (ReadProcessorTimes() is { } now)
        {
            if (_previous is { } before && now.Total > before.Total)
            {
                load[VideoDevice.Cpu] = Math.Clamp(100 * (1 - ((double)(now.Idle - before.Idle) / (now.Total - before.Total))), 0, 100);
            }

            _previous = now;
        }

        return load;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            _gpu?.Dispose();
        }
    }

    private static (long Idle, long Total)? ReadProcessorTimes()
    {
        if (OperatingSystem.IsWindows())
        {
            // Время ядра уже включает простой.
            return GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : null;
        }

        if (!File.Exists("/proc/stat"))
        {
            return null;
        }

        var times = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1).Select(t => long.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        return (times[3] + times[4], times.Take(8).Sum());
    }

    [DllImport("kernel32"), SupportedOSPlatform("windows")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}

internal static class GpuLoad
{
    /// <summary>Складывает доли всех программ на каждом блоке карты и берёт самый занятый блок.</summary>
    internal static Dictionary<VideoDevice, double> Summarize(
        IEnumerable<(string Name, double Percent)> instances,
        IReadOnlyDictionary<long, VideoDevice> vendors)
    {
        var engines = new Dictionary<(long Luid, string Engine), double>();
        foreach (var (name, percent) in instances)
        {
            // pid_4_luid_0x00000000_0x0000D1B2_phys_0_eng_3_engtype_VideoEncode
            var parts = name.Split('_');
            if (parts.Length > 8
                && long.TryParse(parts[3].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var high)
                && long.TryParse(parts[4].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var low))
            {
                var key = ((high << 32) | low, parts[8]);
                engines[key] = engines.GetValueOrDefault(key) + percent;
            }
        }

        var load = vendors.Values.Distinct().ToDictionary(v => v, _ => 0.0);
        foreach (var ((luid, _), percent) in engines)
        {
            if (vendors.TryGetValue(luid, out var vendor))
            {
                load[vendor] = Math.Clamp(Math.Max(load[vendor], percent), 0, 100);
            }
        }

        return load;
    }
}

/// <summary>Счётчики производительности «GPU Engine»: одни и те же для всех марок.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsGpuCounters : IDisposable
{
    private const uint FormatDouble = 0x200;
    private const uint MoreData = 0x800007D2;

    private readonly IntPtr _query;
    private readonly IntPtr _counter;
    private readonly Dictionary<long, VideoDevice> _vendors;

    private WindowsGpuCounters(IntPtr query, IntPtr counter, Dictionary<long, VideoDevice> vendors) =>
        (_query, _counter, _vendors) = (query, counter, vendors);

    public static WindowsGpuCounters? Open()
    {
        try
        {
            var vendors = ReadVendors();
            if (vendors.Count == 0 || PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out var query) != 0)
            {
                return null;
            }

            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0)
            {
                _ = PdhCloseQuery(query);
                return null;
            }

            _ = PdhCollectQueryData(query);
            return new WindowsGpuCounters(query, counter, vendors);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException
            or UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Без счётчиков программа работает, просто не показывает загрузку.
            return null;
        }
    }

    public Dictionary<VideoDevice, double> Read()
    {
        var instances = new List<(string Name, double Percent)>();
        uint size = 0;
        if (PdhCollectQueryData(_query) == 0
            && PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out _, IntPtr.Zero) == MoreData)
        {
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out var count, buffer) == 0)
                {
                    for (var i = 0; i < count; i++)
                    {
                        var item = Marshal.PtrToStructure<CounterValue>(buffer + (i * Marshal.SizeOf<CounterValue>()));
                        instances.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Status is 0 or 1 ? item.Value : 0));
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return GpuLoad.Summarize(instances, _vendors);
    }

    public void Dispose() => _ = PdhCloseQuery(_query);

    private static Dictionary<long, VideoDevice> ReadVendors()
    {
        var vendors = new Dictionary<long, VideoDevice>();
        using var adapters = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
        foreach (var name in adapters?.GetSubKeyNames() ?? [])
        {
            using var adapter = adapters!.OpenSubKey(name);
            if (adapter?.GetValue("AdapterLuid") is long luid
                && adapter.GetValue("VendorId") is int id
                && HardwareInfo.Vendor(id) is { } vendor)
            {
                vendors[luid] = vendor;
            }
        }

        return vendors;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct CounterValue
    {
        [FieldOffset(0)] public IntPtr Name;
        [FieldOffset(8)] public uint Status;
        [FieldOffset(16)] public double Value;
    }

    [DllImport("pdh", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(IntPtr source, IntPtr userData, out IntPtr query);

    [DllImport("pdh", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh")]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

    [DllImport("pdh")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
