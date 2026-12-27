using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Models;

namespace VentoyToolkitSetup.Wpf.Services.StorageIntelligence;

/// <summary>
/// Genuine Windows storage telemetry provider querying ROOT\Microsoft\Windows\Storage
/// (MSFT_PhysicalDisk + MSFT_StorageReliabilityCounter), Win32_USBController, optional
/// LibreHardwareMonitor readings, and optional user-installed smartctl JSON output.
/// Strictly read-only; never modifies disks or bundles external GPL binaries.
/// </summary>
public sealed class WindowsStorageTelemetryProvider : IStorageTelemetryProvider
{
    public string ProviderName => "Windows Storage API + WMI + optional smartctl";

    public Task<StorageTelemetrySnapshot> CollectAsync(
        UsbTargetInfo target,
        string? devicePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Task.Run(() => CollectSync(target, devicePath, cancellationToken), cancellationToken);
    }

    private static StorageTelemetrySnapshot CollectSync(
        UsbTargetInfo target,
        string? devicePath,
        CancellationToken cancellationToken)
    {
        var providers = new List<string> { "Windows Storage API" };
        var notes = new List<string>();

        string? model = target.DeviceModel;
        string? manufacturer = target.DeviceBrand;
        string? firmware = null;
        int? diskNumber = null;
        string? healthStatus = null;
        double? tempC = null;
        long? powerOnHours = null;
        double? wearPercent = null;
        long? mediaErrors = null;
        string? usbController = null;
        bool isNvme = string.Equals(target.BusType, "NVMe", StringComparison.OrdinalIgnoreCase);

        try
        {
            if (OperatingSystem.IsWindows())
            {
                QueryWindowsStorageReliability(
                    target,
                    ref diskNumber,
                    ref model,
                    ref manufacturer,
                    ref firmware,
                    ref healthStatus,
                    ref tempC,
                    ref powerOnHours,
                    ref wearPercent,
                    ref mediaErrors,
                    ref isNvme,
                    providers,
                    notes);

                usbController = QueryUsbHostController();
                if (!string.IsNullOrWhiteSpace(usbController))
                {
                    providers.Add("Win32_USBController");
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            notes.Add($"Windows Storage WMI query unavailable: {ex.Message}");
        }

        // Optional read-only smartctl enrichment if user installed smartmontools on PATH
        SmartctlParseResult? smart = null;
        if (OperatingSystem.IsWindows() && diskNumber is >= 0 && !cancellationToken.IsCancellationRequested)
        {
            smart = TryRunSmartctl(diskNumber.Value, notes);
            if (smart is { DeviceOpened: true })
            {
                providers.Add("smartctl");
            }
        }

        var smartStatus = smart is { SmartStatus.State: TelemetryState.Available or TelemetryState.Failed }
            ? smart.SmartStatus
            : healthStatus switch
            {
                "Healthy" => TelemetryReading.Available("Healthy (Windows Storage)", 1, source: "MSFT_PhysicalDisk"),
                "Warning" => TelemetryReading.Failed("Warning", "Windows Storage reported Warning health status.", 0, source: "MSFT_PhysicalDisk"),
                "Unhealthy" => TelemetryReading.Failed("Unhealthy", "Windows Storage reported Unhealthy disk status.", 0, source: "MSFT_PhysicalDisk"),
                _ => TelemetryReading.Unavailable("SMART/health status not exposed by USB bridge or storage driver.")
            };

        var finalTemp = tempC is double wt
            ? (wt >= 70.0
                ? TelemetryReading.Failed(StorageTelemetrySnapshot.FormatTemperature(wt), "Drive temperature exceeds 70 °C.", wt, "°C", "MSFT_StorageReliabilityCounter")
                : TelemetryReading.Available(StorageTelemetrySnapshot.FormatTemperature(wt), wt, "°C", "MSFT_StorageReliabilityCounter"))
            : smart?.TemperatureCelsius ?? TelemetryReading.Unavailable("No temperature counter exposed by driver or bridge.");

        var finalPoh = powerOnHours is long wpoh
            ? TelemetryReading.Available($"{wpoh.ToString("N0", CultureInfo.InvariantCulture)} h", wpoh, "hours", "MSFT_StorageReliabilityCounter")
            : smart?.PowerOnHours ?? TelemetryReading.Unavailable("Power-on hours not reported by storage driver.");

        var finalEndurance = wearPercent is double w
            ? BuildEnduranceReading(Math.Clamp(100.0 - w, 0, 100), "MSFT_StorageReliabilityCounter")
            : smart?.EndurancePercentRemaining ?? TelemetryReading.Unavailable("Wear/endurance counter not reported.");

        var finalMediaErrors = mediaErrors is long me
            ? (me > 0
                ? TelemetryReading.Failed($"{me.ToString("N0", CultureInfo.InvariantCulture)} uncorrected error(s)", "Windows Storage Reliability Counters reported uncorrected read/write errors.", me, "errors", "MSFT_StorageReliabilityCounter")
                : TelemetryReading.Available("0 errors", 0, "errors", "MSFT_StorageReliabilityCounter"))
            : smart?.MediaErrors ?? TelemetryReading.Unavailable("Media error counters not reported.");

        var nvmeReading = smart?.NvmeTelemetry
            ?? (isNvme
                ? TelemetryReading.Unavailable("NVMe drive detected; detailed NVMe SMART log requires smartctl or elevated pass-through.")
                : TelemetryReading.Unsupported("Device bus is not NVMe."));

        var usbControllerReading = !string.IsNullOrWhiteSpace(usbController)
            ? TelemetryReading.Available(usbController!, source: "Win32_USBController")
            : TelemetryReading.Unavailable("USB host controller not reported.");

        var negotiatedSpeed = string.Equals(target.BusType, "USB", StringComparison.OrdinalIgnoreCase)
            ? TelemetryReading.Unavailable("Windows volume query does not directly expose USB link speed without hub IOCTL.")
            : TelemetryReading.Unsupported($"Bus type is {(string.IsNullOrWhiteSpace(target.BusType) ? "non-USB" : target.BusType)}.");

        var blockReason = UsbTargetSafety.GetExecutionBlockReason(target);
        var connStatus = blockReason is null
            ? "Connected · Eligible USB target (rechecked before writes)"
            : "Connected · Read-only telemetry (blocked for USB writes)";

        var identityHash = StorageTelemetrySnapshot.ComputeIdentityHash(
            target.RootPath, target.VolumeSerialNumber, target.DeviceSerialNumber, model,
            target.TotalBytes.ToString(CultureInfo.InvariantCulture));

        var overall = StorageTelemetrySnapshot.EvaluateOverallHealth(
            smartStatus, finalTemp, finalMediaErrors, finalEndurance, smart?.NvmeDetails);

        return new StorageTelemetrySnapshot
        {
            ObservedUtc = DateTimeOffset.UtcNow,
            TargetIdentityHash = identityHash,
            DisplayName = string.IsNullOrWhiteSpace(model) ? target.DisplayName : model!,
            DevicePath = diskNumber is >= 0 ? $@"\\.\PhysicalDrive{diskNumber.Value}" : (devicePath ?? target.RootPath),
            MountPoint = target.RootPath,
            OverallHealth = overall,
            SmartStatus = smartStatus,
            TemperatureCelsius = finalTemp,
            NvmeTelemetry = nvmeReading,
            NvmeDetails = smart?.NvmeDetails,
            PowerOnHours = finalPoh,
            EndurancePercentRemaining = finalEndurance,
            MediaErrors = finalMediaErrors,
            UsbController = usbControllerReading,
            NegotiatedUsbSpeed = negotiatedSpeed,
            Manufacturer = string.IsNullOrWhiteSpace(manufacturer) ? TelemetryReading.Unavailable() : TelemetryReading.Available(manufacturer!),
            Model = string.IsNullOrWhiteSpace(model) ? TelemetryReading.Unavailable() : TelemetryReading.Available(model!),
            FirmwareRevision = string.IsNullOrWhiteSpace(firmware ?? smart?.FirmwareVersion)
                ? TelemetryReading.Unavailable()
                : TelemetryReading.Available((firmware ?? smart!.FirmwareVersion)!),
            HardwareSerialRedacted = string.IsNullOrWhiteSpace(target.DeviceSerialNumber)
                ? TelemetryReading.Unavailable("Serial not reported")
                : TelemetryReading.Available("Present (redacted)"),
            ReportedCapacityBytes = target.TotalBytes > 0
                ? TelemetryReading.Available(UsbTargetInfo.FormatBytes(target.TotalBytes), target.TotalBytes, "bytes")
                : TelemetryReading.Unavailable(),
            AvailableCapacityBytes = target.FreeBytes >= 0
                ? TelemetryReading.Available(UsbTargetInfo.FormatBytes(target.FreeBytes), target.FreeBytes, "bytes")
                : TelemetryReading.Unavailable(),
            PartitionLayout = string.IsNullOrWhiteSpace(target.PartitionType)
                ? TelemetryReading.Unavailable()
                : TelemetryReading.Available(target.PartitionType),
            FileSystem = string.IsNullOrWhiteSpace(target.FileSystem)
                ? TelemetryReading.Unavailable()
                : TelemetryReading.Available(target.FileSystem),
            ConnectionStatus = TelemetryReading.Available(connStatus),
            ActiveProviders = providers.Distinct(StringComparer.Ordinal).ToArray(),
            DiagnosticNotes = notes
        };
    }

    private static TelemetryReading BuildEnduranceReading(double remainingPercent, string source) =>
        remainingPercent <= 10.0
            ? TelemetryReading.Failed($"{remainingPercent:0}% remaining", "Flash endurance is critically low.", remainingPercent, "%", source)
            : TelemetryReading.Available($"{remainingPercent:0}% remaining", remainingPercent, "%", source);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void QueryWindowsStorageReliability(
        UsbTargetInfo target,
        ref int? diskNumber,
        ref string? model,
        ref string? manufacturer,
        ref string? firmware,
        ref string? healthStatus,
        ref double? tempC,
        ref long? powerOnHours,
        ref double? wearPercent,
        ref long? mediaErrors,
        ref bool isNvme,
        List<string> providers,
        List<string> notes)
    {
        var driveLetter = target.RootPath.Trim().TrimEnd('\\', ':');
        if (driveLetter.Length != 1 || !char.IsAsciiLetter(driveLetter[0]))
        {
            return;
        }

        var scope = new ManagementScope(@"\\.\ROOT\Microsoft\Windows\Storage");
        scope.Connect();

        using var partSearcher = new ManagementObjectSearcher(scope,
            new ObjectQuery($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter='{char.ToUpperInvariant(driveLetter[0])}'"));
        using (var parts = partSearcher.Get())
        {
            foreach (ManagementObject part in parts)
            {
                using (part)
                {
                    if (part["DiskNumber"] is not null && int.TryParse(part["DiskNumber"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
                    {
                        diskNumber = num;
                        break;
                    }
                }
            }
        }

        if (diskNumber is null) return;

        using var diskSearcher = new ManagementObjectSearcher(scope,
            new ObjectQuery($"SELECT DeviceId, FriendlyName, Manufacturer, Model, FirmwareVersion, HealthStatus, BusType FROM MSFT_PhysicalDisk WHERE DeviceId='{diskNumber.Value}'"));
        using (var disks = diskSearcher.Get())
        {
            foreach (ManagementObject disk in disks)
            {
                using (disk)
                {
                    providers.Add("MSFT_PhysicalDisk");
                    model = disk["Model"]?.ToString()?.Trim() ?? disk["FriendlyName"]?.ToString()?.Trim() ?? model;
                    manufacturer = disk["Manufacturer"]?.ToString()?.Trim() ?? manufacturer;
                    firmware = disk["FirmwareVersion"]?.ToString()?.Trim() ?? firmware;

                    if (disk["HealthStatus"] is not null && int.TryParse(disk["HealthStatus"].ToString(), out var hs))
                    {
                        healthStatus = hs switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => null };
                    }

                    if (disk["BusType"] is not null && int.TryParse(disk["BusType"].ToString(), out var bt) && bt == 17)
                    {
                        isNvme = true;
                    }

                    try
                    {
                        using var relCollection = disk.GetRelated("MSFT_StorageReliabilityCounter");
                        foreach (ManagementObject counter in relCollection)
                        {
                            using (counter)
                            {
                                providers.Add("MSFT_StorageReliabilityCounter");
                                if (TryReadPositiveDouble(counter["Temperature"], out var tc) && tc is > 0 and < 150)
                                    tempC = tc;
                                if (TryReadNonNegativeLong(counter["PowerOnHours"], out var poh) && poh > 0)
                                    powerOnHours = poh;
                                if (TryReadNonNegativeDouble(counter["Wear"], out var wear) && wear <= 100)
                                    wearPercent = wear;

                                long errs = 0;
                                var hasErrField = false;
                                if (TryReadNonNegativeLong(counter["ReadErrorsUncorrected"], out var re)) { errs += re; hasErrField = true; }
                                if (TryReadNonNegativeLong(counter["WriteErrorsUncorrected"], out var we)) { errs += we; hasErrField = true; }
                                if (hasErrField) mediaErrors = errs;
                                break;
                            }
                        }
                    }
                    catch (ManagementException ex)
                    {
                        notes.Add($"MSFT_StorageReliabilityCounter unavailable for disk {diskNumber.Value}: {ex.Message}");
                    }

                    break;
                }
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? QueryUsbHostController()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_USBController");
            using var results = searcher.Get();
            var names = new List<string>();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
                }
            }

            return names.Count > 0 ? string.Join(" / ", names.Distinct(StringComparer.Ordinal).Take(2)) : null;
        }
        catch (ManagementException)
        {
            return null;
        }
    }

    private static SmartctlParseResult? TryRunSmartctl(int diskNumber, List<string> notes)
    {
        var primary = RunSmartctlOnce(diskNumber, satFallback: false, notes, out var binaryMissing);
        if (binaryMissing || primary is { DeviceOpened: true })
        {
            return primary;
        }

        // Many USB-SATA enclosures require explicit `-d sat` pass-through.
        var sat = RunSmartctlOnce(diskNumber, satFallback: true, notes, out _);
        return sat is { DeviceOpened: true } ? sat : primary;
    }

    private static SmartctlParseResult? RunSmartctlOnce(int diskNumber, bool satFallback, List<string> notes, out bool binaryMissing)
    {
        binaryMissing = false;
        try
        {
            var start = new ProcessStartInfo("smartctl")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (satFallback)
            {
                start.ArgumentList.Add("-d");
                start.ArgumentList.Add("sat");
            }
            start.ArgumentList.Add("-j");
            start.ArgumentList.Add("-i");
            start.ArgumentList.Add("-H");
            start.ArgumentList.Add("-A");
            start.ArgumentList.Add($"/dev/pd{diskNumber}");

            using var process = Process.Start(start);
            if (process is null) return null;

            // Drain both stdout and stderr concurrently with a strict 4-second ceiling to avoid pipe deadlocks or hung USB bridges.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(4000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                notes.Add($"smartctl timed out querying /dev/pd{diskNumber}{(satFallback ? " (-d sat)" : string.Empty)}.");
                return null;
            }

            var stdout = stdoutTask.Wait(1000) ? stdoutTask.Result : string.Empty;
            _ = stderrTask.Wait(500);

            return !string.IsNullOrWhiteSpace(stdout) && stdout.TrimStart().StartsWith('{')
                ? SmartctlJsonParser.Parse(stdout)
                : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.Text.Json.JsonException)
        {
            binaryMissing = ex is System.ComponentModel.Win32Exception;
            if (!satFallback)
            {
                notes.Add("Optional smartctl is not installed on PATH; using native Windows Storage telemetry.");
            }
            return null;
        }
    }

    private static bool TryReadPositiveDouble(object? raw, out double value)
    {
        value = 0;
        return raw is not null && double.TryParse(raw.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static bool TryReadNonNegativeDouble(object? raw, out double value)
    {
        value = 0;
        return raw is not null && double.TryParse(raw.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    private static bool TryReadNonNegativeLong(object? raw, out long value)
    {
        value = 0;
        return raw is not null && long.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}
