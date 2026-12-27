using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ForgerEMS.Core.Services.StorageIntelligence;

public sealed record SysfsBlockTelemetry(
    string DiskName,
    string? Vendor,
    string? Model,
    string? FirmwareRevision,
    long? CapacityBytes,
    bool? IsRemovable,
    bool? IsRotational,
    double? TemperatureCelsius,
    double? UsbSpeedMbps,
    string? UsbVersion,
    string? UsbVendorId,
    string? UsbProductId,
    string? UsbControllerName,
    bool IsNvme,
    IReadOnlyList<string> Sources);

/// <summary>
/// Reads genuine Linux sysfs storage, hwmon temperature, NVMe, and USB link-speed/controller attributes
/// with an injectable sysRoot for deterministic unit testing on any platform.
/// </summary>
public static class LinuxSysfsTelemetryReader
{
    public static SysfsBlockTelemetry Read(string diskName, string sysRoot = "/sys")
    {
        if (string.IsNullOrWhiteSpace(diskName) ||
            diskName.Contains('/') || diskName.Contains('\\') || diskName.Contains("..", StringComparison.Ordinal))
        {
            return new SysfsBlockTelemetry(diskName ?? string.Empty, null, null, null, null, null, null, null, null, null, null, null, null, false, Array.Empty<string>());
        }

        var blockDir = Path.Combine(sysRoot, "block", diskName);
        if (!Directory.Exists(blockDir))
        {
            return new SysfsBlockTelemetry(diskName, null, null, null, null, null, null, null, null, null, null, null, null, false, Array.Empty<string>());
        }

        var sources = new List<string> { "sysfs" };
        var deviceDir = Path.Combine(blockDir, "device");

        var vendor = ReadText(Path.Combine(deviceDir, "vendor"));
        var model = ReadText(Path.Combine(deviceDir, "model"));
        var rev = ReadText(Path.Combine(deviceDir, "rev")) ?? ReadText(Path.Combine(deviceDir, "firmware_rev"));
        var sectors = ReadLong(Path.Combine(blockDir, "size"));
        long? capacityBytes = sectors is > 0 ? sectors.Value * 512L : null;
        var removable = ReadBoolFlag(Path.Combine(blockDir, "removable"));
        var rotational = ReadBoolFlag(Path.Combine(blockDir, "queue", "rotational"));
        var isNvme = diskName.StartsWith("nvme", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(ReadText(Path.Combine(deviceDir, "transport")), "pcie", StringComparison.OrdinalIgnoreCase);

        // Temperature from hwmon under block/device/hwmon or class/nvme
        double? tempC = ReadHwmonTemp(Path.Combine(deviceDir, "hwmon"));
        if (tempC is null && isNvme)
        {
            var ctrlName = StripNvmeNamespace(diskName);
            tempC = ReadHwmonTemp(Path.Combine(sysRoot, "class", "nvme", ctrlName, "hwmon"));
            rev ??= ReadText(Path.Combine(sysRoot, "class", "nvme", ctrlName, "firmware_rev"));
            model ??= ReadText(Path.Combine(sysRoot, "class", "nvme", ctrlName, "model"));
        }

        if (tempC is not null)
        {
            sources.Add("hwmon");
        }

        // Walk real path of deviceDir upwards to discover USB link speed, IDs, and parent host controller.
        double? usbSpeed = null;
        string? usbVersion = null;
        string? usbVid = null;
        string? usbPid = null;
        string? usbController = null;

        var resolvedDevice = ResolveRealPath(deviceDir);
        if (resolvedDevice is not null)
        {
            var current = new DirectoryInfo(resolvedDevice);
            var depth = 0;
            while (current is not null && depth < 10)
            {
                depth++;
                if (usbSpeed is null && File.Exists(Path.Combine(current.FullName, "speed")) &&
                    File.Exists(Path.Combine(current.FullName, "idVendor")))
                {
                    usbSpeed = ReadDouble(Path.Combine(current.FullName, "speed"));
                    usbVersion = ReadText(Path.Combine(current.FullName, "version"));
                    usbVid = ReadText(Path.Combine(current.FullName, "idVendor"));
                    usbPid = ReadText(Path.Combine(current.FullName, "idProduct"));
                    vendor ??= ReadText(Path.Combine(current.FullName, "manufacturer"));
                    model ??= ReadText(Path.Combine(current.FullName, "product"));
                    sources.Add("sysfs-usb");
                }
                else if (usbSpeed is not null && usbController is null)
                {
                    var ctrlProduct = ReadText(Path.Combine(current.FullName, "product"));
                    var driverLink = ResolveLinkName(Path.Combine(current.FullName, "driver"));
                    if (!string.IsNullOrWhiteSpace(ctrlProduct) || !string.IsNullOrWhiteSpace(driverLink))
                    {
                        usbController = !string.IsNullOrWhiteSpace(driverLink) && !string.IsNullOrWhiteSpace(ctrlProduct)
                            ? $"{driverLink} · {ctrlProduct}"
                            : ctrlProduct ?? driverLink;
                    }
                }

                if (string.Equals(current.FullName, Path.GetFullPath(sysRoot), StringComparison.Ordinal))
                    break;
                current = current.Parent;
            }
        }

        return new SysfsBlockTelemetry(
            DiskName: diskName,
            Vendor: vendor,
            Model: model,
            FirmwareRevision: rev,
            CapacityBytes: capacityBytes,
            IsRemovable: removable,
            IsRotational: rotational,
            TemperatureCelsius: tempC,
            UsbSpeedMbps: usbSpeed,
            UsbVersion: usbVersion,
            UsbVendorId: usbVid,
            UsbProductId: usbPid,
            UsbControllerName: usbController,
            IsNvme: isNvme,
            Sources: sources.Distinct(StringComparer.Ordinal).ToArray());
    }

    private static string StripNvmeNamespace(string diskName)
    {
        var nIndex = diskName.IndexOf('n', 4);
        return nIndex > 4 ? diskName[..nIndex] : diskName;
    }

    private static double? ReadHwmonTemp(string hwmonDir)
    {
        if (!Directory.Exists(hwmonDir)) return null;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(hwmonDir, "hwmon*"))
            {
                var raw = ReadLong(Path.Combine(sub, "temp1_input"));
                if (raw is >= -40000 and <= 150000)
                {
                    return Math.Round(raw.Value / 1000.0, 1);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static string? ResolveRealPath(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return null;
            var info = new DirectoryInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target?.FullName ?? info.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ResolveLinkName(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists) return null;
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target?.Name ?? info.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            return text.Length > 0 ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long? ReadLong(string path) =>
        long.TryParse(ReadText(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static double? ReadDouble(string path) =>
        double.TryParse(ReadText(path), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool? ReadBoolFlag(string path) => ReadText(path) switch
    {
        "1" => true,
        "0" => false,
        _ => null
    };
}
