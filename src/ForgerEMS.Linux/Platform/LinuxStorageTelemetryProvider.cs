using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.Platform;

/// <summary>
/// Genuine Linux storage telemetry provider combining sysfs (block/USB/hwmon), optional user-installed
/// smartctl JSON output, and optional udisksctl read-only metadata. Never writes to any device.
/// </summary>
public sealed class LinuxStorageTelemetryProvider : IStorageTelemetryProvider
{
    private readonly IProcessRunner _runner;
    private readonly string _sysRoot;

    public LinuxStorageTelemetryProvider(IProcessRunner runner, string sysRoot = "/sys")
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _sysRoot = sysRoot;
    }

    public string ProviderName => "Linux sysfs + hwmon + optional smartctl";

    public async Task<StorageTelemetrySnapshot> CollectAsync(
        UsbTargetInfo target,
        string? devicePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var diskName = ExtractDiskName(devicePath ?? target.RootPath);
        return await CollectCoreAsync(target, diskName, devicePath ?? string.Empty, isMounted: !string.IsNullOrWhiteSpace(target.RootPath), isReadOnly: false, cancellationToken).ConfigureAwait(false);
    }

    public Task<StorageTelemetrySnapshot> CollectForVolumeAsync(
        LinuxVolume volume,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(volume);
        return CollectCoreAsync(
            volume.ToTarget(),
            volume.DiskName,
            volume.DevicePath,
            volume.IsMounted,
            volume.IsReadOnly,
            cancellationToken);
    }

    /// <summary>Lists real local block devices from /sys/block for read-only inspection (never writable USB targets).</summary>
    public IReadOnlyList<string> EnumerateSysfsBlockDevices()
    {
        var blockRoot = Path.Combine(_sysRoot, "block");
        if (!Directory.Exists(blockRoot)) return Array.Empty<string>();
        try
        {
            return Directory.EnumerateDirectories(blockRoot)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n) &&
                            !n!.StartsWith("loop", StringComparison.Ordinal) &&
                            !n.StartsWith("ram", StringComparison.Ordinal) &&
                            !n.StartsWith("zram", StringComparison.Ordinal))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private async Task<StorageTelemetrySnapshot> CollectCoreAsync(
        UsbTargetInfo target,
        string diskName,
        string devicePath,
        bool isMounted,
        bool isReadOnly,
        CancellationToken cancellationToken)
    {
        var providers = new List<string>();
        var notes = new List<string>();

        var sysfs = LinuxSysfsTelemetryReader.Read(diskName, _sysRoot);
        providers.AddRange(sysfs.Sources);
        if (providers.Count == 0 && !string.IsNullOrWhiteSpace(diskName) &&
            Directory.Exists(Path.Combine(_sysRoot, "block", diskName)))
        {
            providers.Add("sysfs");
        }

        SmartctlParseResult? smart = null;
        if (!string.IsNullOrWhiteSpace(diskName))
        {
            var blockDev = $"/dev/{diskName}";
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var smartProc = await _runner.RunAsync("smartctl", new[] { "-j", "-i", "-H", "-A", blockDev }, timeoutCts.Token)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(smartProc.Output) && smartProc.Output.TrimStart().StartsWith('{'))
                {
                    smart = SmartctlJsonParser.Parse(smartProc.Output);
                    if (!smart.DeviceOpened && string.Equals(target.BusType, "USB", StringComparison.OrdinalIgnoreCase))
                    {
                        var satProc = await _runner.RunAsync("smartctl", new[] { "-d", "sat", "-j", "-i", "-H", "-A", blockDev }, timeoutCts.Token)
                            .ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(satProc.Output) && satProc.Output.TrimStart().StartsWith('{'))
                        {
                            var satParsed = SmartctlJsonParser.Parse(satProc.Output);
                            if (satParsed.DeviceOpened) smart = satParsed;
                        }
                    }

                    if (smart.DeviceOpened)
                    {
                        providers.Add("smartctl");
                    }
                    else if (!string.IsNullOrWhiteSpace(smart.ErrorSummary))
                    {
                        notes.Add($"smartctl: {smart.ErrorSummary}");
                    }
                }
                else if (smartProc.ExitCode == -1)
                {
                    notes.Add("Optional smartctl (smartmontools) is not installed; SMART/NVMe counters use sysfs/hwmon only.");
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or JsonException or IOException)
            {
                notes.Add($"smartctl read skipped: {ex.Message}");
            }
        }

        // Compose readings with genuine precedence: smartctl > hwmon/sysfs > lsblk/UsbTargetInfo.
        var vendorText = sysfs.Vendor ?? target.DeviceBrand;
        var modelText = smart?.ModelName ?? sysfs.Model ?? target.DeviceModel;
        var fwText = smart?.FirmwareVersion ?? sysfs.FirmwareRevision;
        var totalBytes = target.TotalBytes > 0 ? target.TotalBytes : (smart?.CapacityBytes ?? sysfs.CapacityBytes ?? 0);

        var tempReading = smart is { TemperatureCelsius.State: TelemetryState.Available or TelemetryState.Failed }
            ? smart.TemperatureCelsius
            : sysfs.TemperatureCelsius is double hwTemp
                ? (hwTemp >= 70.0
                    ? TelemetryReading.Failed(StorageTelemetrySnapshot.FormatTemperature(hwTemp), "Temperature exceeds 70 °C.", hwTemp, "°C", "hwmon")
                    : TelemetryReading.Available(StorageTelemetrySnapshot.FormatTemperature(hwTemp), hwTemp, "°C", "hwmon"))
                : TelemetryReading.Unavailable("No thermal sensor exposed by hwmon or smartctl.");

        var smartStatus = smart?.SmartStatus ?? TelemetryReading.Unavailable("SMART not queried (requires readable SMART pass-through or smartctl).");
        var powerOn = smart?.PowerOnHours ?? TelemetryReading.Unavailable("Power-on hours require SMART/NVMe pass-through.");
        var endurance = smart?.EndurancePercentRemaining ?? TelemetryReading.Unavailable("Endurance/wear indicator requires SMART/NVMe pass-through.");
        var mediaErrors = smart?.MediaErrors ?? TelemetryReading.Unavailable("Media error counters require SMART/NVMe pass-through.");
        var nvmeReading = smart?.NvmeTelemetry
            ?? (sysfs.IsNvme
                ? TelemetryReading.Unavailable("NVMe device detected via sysfs; SMART health log requires smartctl permissions.", "sysfs")
                : TelemetryReading.Unsupported("Device is not NVMe.", "sysfs"));

        var usbSpeedReading = sysfs.UsbSpeedMbps is double mbps
            ? TelemetryReading.Available(StorageTelemetrySnapshot.FormatUsbSpeedMbps(mbps), mbps, "Mbps", "sysfs-usb")
            : string.Equals(target.BusType, "USB", StringComparison.OrdinalIgnoreCase)
                ? TelemetryReading.Unavailable("USB link speed not exposed in sysfs for this device.")
                : TelemetryReading.Unsupported($"Bus type is {(string.IsNullOrWhiteSpace(target.BusType) ? "non-USB" : target.BusType)}.");

        var usbControllerReading = !string.IsNullOrWhiteSpace(sysfs.UsbControllerName)
            ? TelemetryReading.Available(sysfs.UsbControllerName!, source: "sysfs-usb")
            : string.Equals(target.BusType, "USB", StringComparison.OrdinalIgnoreCase)
                ? TelemetryReading.Unavailable("Parent USB host controller not exposed in sysfs.")
                : TelemetryReading.Unsupported("Non-USB storage controller.");

        var blockReason = UsbTargetSafety.GetExecutionBlockReason(target);
        var connState = !isMounted
            ? "Connected · Unmounted"
            : isReadOnly
                ? "Connected · Read-only"
                : blockReason is null
                    ? "Connected · Eligible USB target (rechecked before writes)"
                    : "Connected · Read-only telemetry (blocked for USB writes)";

        var hasSerial = !string.IsNullOrWhiteSpace(target.DeviceSerialNumber) || (smart?.HasSerial ?? false);
        var identityHash = StorageTelemetrySnapshot.ComputeIdentityHash(
            diskName, target.VolumeSerialNumber, target.DeviceSerialNumber, modelText, totalBytes.ToString(CultureInfo.InvariantCulture));

        var overall = StorageTelemetrySnapshot.EvaluateOverallHealth(
            smartStatus, tempReading, mediaErrors, endurance, smart?.NvmeDetails);

        return new StorageTelemetrySnapshot
        {
            ObservedUtc = DateTimeOffset.UtcNow,
            TargetIdentityHash = identityHash,
            DisplayName = string.IsNullOrWhiteSpace(modelText) ? (string.IsNullOrWhiteSpace(diskName) ? target.DisplayName : $"/dev/{diskName}") : modelText!,
            DevicePath = string.IsNullOrWhiteSpace(devicePath) && !string.IsNullOrWhiteSpace(diskName) ? $"/dev/{diskName}" : devicePath,
            MountPoint = target.RootPath,
            OverallHealth = overall,
            SmartStatus = smartStatus,
            TemperatureCelsius = tempReading,
            NvmeTelemetry = nvmeReading,
            NvmeDetails = smart?.NvmeDetails,
            PowerOnHours = powerOn,
            EndurancePercentRemaining = endurance,
            MediaErrors = mediaErrors,
            UsbController = usbControllerReading,
            NegotiatedUsbSpeed = usbSpeedReading,
            Manufacturer = string.IsNullOrWhiteSpace(vendorText) ? TelemetryReading.Unavailable() : TelemetryReading.Available(vendorText!, source: "sysfs"),
            Model = string.IsNullOrWhiteSpace(modelText) ? TelemetryReading.Unavailable() : TelemetryReading.Available(modelText!, source: smart?.ModelName is not null ? "smartctl" : "sysfs"),
            FirmwareRevision = string.IsNullOrWhiteSpace(fwText) ? TelemetryReading.Unavailable() : TelemetryReading.Available(fwText!, source: smart?.FirmwareVersion is not null ? "smartctl" : "sysfs"),
            HardwareSerialRedacted = hasSerial ? TelemetryReading.Available("Present (redacted)") : TelemetryReading.Unavailable("Serial not reported"),
            ReportedCapacityBytes = totalBytes > 0 ? TelemetryReading.Available(UsbTargetInfo.FormatBytes(totalBytes), totalBytes, "bytes") : TelemetryReading.Unavailable(),
            AvailableCapacityBytes = isMounted && target.FreeBytes >= 0 ? TelemetryReading.Available(UsbTargetInfo.FormatBytes(target.FreeBytes), target.FreeBytes, "bytes") : TelemetryReading.Unavailable("Volume not mounted"),
            PartitionLayout = string.IsNullOrWhiteSpace(target.PartitionType) ? TelemetryReading.Unavailable() : TelemetryReading.Available(target.PartitionType),
            FileSystem = string.IsNullOrWhiteSpace(target.FileSystem) ? TelemetryReading.Unavailable() : TelemetryReading.Available(target.FileSystem),
            ConnectionStatus = TelemetryReading.Available(connState),
            ActiveProviders = providers.Distinct(StringComparer.Ordinal).ToArray(),
            DiagnosticNotes = notes
        };
    }

    internal static string ExtractDiskName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var trimmed = path.Trim();
        if (trimmed.StartsWith("/dev/", StringComparison.Ordinal))
        {
            var leaf = trimmed["/dev/".Length..];
            if (leaf.StartsWith("nvme", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("mmcblk", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("pmem", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("nbd", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("md", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("loop", StringComparison.OrdinalIgnoreCase))
            {
                var p = leaf.LastIndexOf('p');
                if (p > 0 && p < leaf.Length - 1 && leaf[(p + 1)..].All(char.IsAsciiDigit))
                {
                    return leaf[..p];
                }

                return leaf;
            }

            if (leaf.StartsWith("sd", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("hd", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("vd", StringComparison.OrdinalIgnoreCase) ||
                leaf.StartsWith("xvd", StringComparison.OrdinalIgnoreCase))
            {
                return leaf.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            }

            return leaf;
        }

        return string.Empty;
    }
}
