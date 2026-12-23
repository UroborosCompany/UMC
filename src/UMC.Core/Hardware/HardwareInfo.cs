// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;
using UMC.Core.Conversion;

namespace UMC.Core.Hardware;

/// <summary>Названия процессора и видеокарт этого компьютера.</summary>
/// <param name="Cards">Название для каждой марки, которая есть в системе.</param>
public sealed record HardwareInfo(string? Processor, IReadOnlyDictionary<VideoDevice, string> Cards)
{
    public static HardwareInfo Read()
    {
        try
        {
            return OperatingSystem.IsWindows() ? ReadWindows() : new HardwareInfo(ReadLinuxProcessor(), new Dictionary<VideoDevice, string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Названия нужны только для показа.
            return new HardwareInfo(null, new Dictionary<VideoDevice, string>());
        }
    }

    internal static VideoDevice? Vendor(int id) => id switch
    {
        0x10DE => VideoDevice.Nvidia,
        0x1002 or 0x1022 => VideoDevice.Amd,
        0x8086 => VideoDevice.Intel,
        _ => null,
    };

    [SupportedOSPlatform("windows")]
    private static HardwareInfo ReadWindows()
    {
        using var processor = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        // Раздел класса «Видеоадаптеры»: 0000, 0001…
        using var adapters = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

        var found = new List<(VideoDevice Vendor, string Name, long Memory)>();
        foreach (var name in adapters?.GetSubKeyNames().Where(n => n.All(char.IsDigit)) ?? [])
        {
            using var adapter = adapters!.OpenSubKey(name);
            if (adapter?.GetValue("DriverDesc") is string description
                && adapter.GetValue("MatchingDeviceId") is string id
                && id.IndexOf("ven_", StringComparison.OrdinalIgnoreCase) is >= 0 and var at
                && id.Length >= at + 8
                && int.TryParse(id.AsSpan(at + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vendorId)
                && Vendor(vendorId) is { } vendor)
            {
                found.Add((vendor, description, adapter.GetValue("HardwareInformation.qwMemorySize") as long? ?? 0));
            }
        }

        // Если у марки две карты (встроенная и отдельная), называем ту, у которой больше памяти.
        var cards = found.GroupBy(f => f.Vendor).ToDictionary(g => g.Key, g => g.MaxBy(f => f.Memory).Name);
        return new HardwareInfo((processor?.GetValue("ProcessorNameString") as string)?.Trim(), cards);
    }

    private static string? ReadLinuxProcessor() =>
        File.Exists("/proc/cpuinfo")
            ? File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal))?.Split(':')[1].Trim()
            : null;
}
