using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Core.Services.StorageIntelligence;

public enum TelemetryState
{
    Available,
    Unavailable,
    Unsupported,
    Failed,
    NotTested
}

public enum StorageHealthLevel
{
    Unknown,
    Healthy,
    Warning,
    Critical
}

public sealed record TelemetryReading(
    TelemetryState State,
    string? DisplayValue = null,
    double? NumericValue = null,
    string? Unit = null,
    string? Reason = null,
    string? Source = null)
{
    public static TelemetryReading Available(string display, double? numeric = null, string? unit = null, string? source = null, string? reason = null) =>
        new(TelemetryState.Available, display, numeric, unit, reason, source);

    public static TelemetryReading Unavailable(string? reason = null, string? source = null) =>
        new(TelemetryState.Unavailable, null, null, null, reason, source);

    public static TelemetryReading Unsupported(string? reason = null, string? source = null) =>
        new(TelemetryState.Unsupported, null, null, null, reason, source);

    public static TelemetryReading Failed(string display, string? reason = null, double? numeric = null, string? unit = null, string? source = null) =>
        new(TelemetryState.Failed, display, numeric, unit, reason, source);

    public static TelemetryReading NotTested(string? reason = null) =>
        new(TelemetryState.NotTested, null, null, null, reason);

    public string StateLabel => State switch
    {
        TelemetryState.Available => "AVAILABLE",
        TelemetryState.Unavailable => "UNAVAILABLE",
        TelemetryState.Unsupported => "UNSUPPORTED",
        TelemetryState.Failed => "FAILED",
        TelemetryState.NotTested => "NOT TESTED",
        _ => "UNAVAILABLE"
    };

    public string SummaryText => State switch
    {
        TelemetryState.Available => string.IsNullOrWhiteSpace(DisplayValue) ? "Available" : DisplayValue,
        TelemetryState.Failed => string.IsNullOrWhiteSpace(Reason) ? (DisplayValue ?? "Diagnostic failure") : $"{DisplayValue ?? "Failed"} — {Reason}",
        TelemetryState.Unsupported => string.IsNullOrWhiteSpace(Reason) ? "Unsupported on this device" : $"Unsupported ({Reason})",
        TelemetryState.NotTested => string.IsNullOrWhiteSpace(Reason) ? "Not tested" : $"Not tested ({Reason})",
        _ => string.IsNullOrWhiteSpace(Reason) ? "Unavailable" : $"Unavailable ({Reason})"
    };

    public StorageReading ToStorageReading() =>
        new(StateLabel, DisplayValue ?? Reason);
}

public sealed record NvmeTelemetryDetails(
    int? PercentageUsed,
    int? AvailableSparePercent,
    int? AvailableSpareThresholdPercent,
    int? CriticalWarningFlags,
    long? MediaErrors,
    long? PowerCycles,
    long? UnsafeShutdowns,
    long? ControllerBusyMinutes);

public sealed record StorageTelemetrySnapshot
{
    public DateTimeOffset ObservedUtc { get; init; } = DateTimeOffset.UtcNow;
    public string TargetIdentityHash { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DevicePath { get; init; } = string.Empty;
    public string MountPoint { get; init; } = string.Empty;
    public StorageHealthLevel OverallHealth { get; init; } = StorageHealthLevel.Unknown;

    public TelemetryReading SmartStatus { get; init; } = TelemetryReading.Unavailable("SMART status not queried.");
    public TelemetryReading TemperatureCelsius { get; init; } = TelemetryReading.Unavailable("No thermal sensor exposed.");
    public TelemetryReading NvmeTelemetry { get; init; } = TelemetryReading.Unsupported("Non-NVMe storage or NVMe pass-through unavailable.");
    public NvmeTelemetryDetails? NvmeDetails { get; init; }
    public TelemetryReading PowerOnHours { get; init; } = TelemetryReading.Unavailable("Power-on hours not reported by bridge or OS.");
    public TelemetryReading EndurancePercentRemaining { get; init; } = TelemetryReading.Unavailable("Wear/endurance indicator not reported.");
    public TelemetryReading MediaErrors { get; init; } = TelemetryReading.Unavailable("Media error counters not reported.");
    public TelemetryReading UsbController { get; init; } = TelemetryReading.Unavailable("USB host controller not reported.");
    public TelemetryReading NegotiatedUsbSpeed { get; init; } = TelemetryReading.Unavailable("Negotiated link speed not reported.");
    public TelemetryReading Manufacturer { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading Model { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading FirmwareRevision { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading HardwareSerialRedacted { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading ReportedCapacityBytes { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading AvailableCapacityBytes { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading PartitionLayout { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading FileSystem { get; init; } = TelemetryReading.Unavailable();
    public TelemetryReading ConnectionStatus { get; init; } = TelemetryReading.Unavailable();
    public IReadOnlyList<string> ActiveProviders { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DiagnosticNotes { get; init; } = Array.Empty<string>();

    public static string ComputeIdentityHash(params string?[] components)
    {
        var normalized = string.Join("|", components.Select(c => (c ?? string.Empty).Trim().ToUpperInvariant()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16].ToLowerInvariant();
    }

    public static StorageHealthLevel EvaluateOverallHealth(
        TelemetryReading smartStatus,
        TelemetryReading temperatureCelsius,
        TelemetryReading mediaErrors,
        TelemetryReading enduranceRemaining,
        NvmeTelemetryDetails? nvme)
    {
        if (smartStatus.State == TelemetryState.Failed)
            return StorageHealthLevel.Critical;
        if (nvme?.CriticalWarningFlags is > 0)
            return StorageHealthLevel.Critical;
        if (mediaErrors.State == TelemetryState.Failed || (mediaErrors.NumericValue is > 0))
            return StorageHealthLevel.Critical;
        if (temperatureCelsius.NumericValue is >= 70.0)
            return StorageHealthLevel.Critical;
        if (enduranceRemaining.NumericValue is <= 10.0)
            return StorageHealthLevel.Critical;

        if (temperatureCelsius.NumericValue is >= 55.0 || enduranceRemaining.NumericValue is <= 25.0)
            return StorageHealthLevel.Warning;
        if (nvme is { AvailableSparePercent: int spare, AvailableSpareThresholdPercent: int thresh } && spare <= thresh)
            return StorageHealthLevel.Warning;

        if (smartStatus.State == TelemetryState.Available ||
            temperatureCelsius.State == TelemetryState.Available ||
            enduranceRemaining.State == TelemetryState.Available)
            return StorageHealthLevel.Healthy;

        return StorageHealthLevel.Unknown;
    }

    public static string FormatUsbSpeedMbps(double mbps) => mbps switch
    {
        >= 40000 => $"{mbps:0} Mbps (USB4 / 40 Gbps)",
        >= 20000 => $"{mbps:0} Mbps (USB 3.2 Gen 2x2 / 20 Gbps)",
        >= 10000 => $"{mbps:0} Mbps (USB 3.2 Gen 2 / 10 Gbps)",
        >= 5000 => $"{mbps:0} Mbps (USB 3.2 Gen 1 / SuperSpeed 5 Gbps)",
        >= 480 => $"{mbps:0} Mbps (USB 2.0 High-Speed)",
        >= 12 => $"{mbps:0} Mbps (USB 1.1 Full-Speed)",
        > 0 => $"{mbps:0.#} Mbps (USB Low-Speed)",
        _ => "Unknown speed"
    };

    public StorageReport ToStorageReport(UsbTargetInfo device, DriveValidationResult? check = null)
    {
        var baseReport = StorageReport.Capture(device, check);
        baseReport.Fields["Overall health"] = new(OverallHealth == StorageHealthLevel.Unknown ? "UNAVAILABLE" : "AVAILABLE", OverallHealth.ToString());
        baseReport.Fields["Manufacturer"] = Manufacturer.ToStorageReading();
        baseReport.Fields["Model"] = Model.ToStorageReading();
        baseReport.Fields["Firmware"] = FirmwareRevision.ToStorageReading();
        baseReport.Fields["Hardware serial"] = HardwareSerialRedacted.ToStorageReading();
        baseReport.Fields["Reported bytes"] = ReportedCapacityBytes.ToStorageReading();
        baseReport.Fields["Free bytes"] = AvailableCapacityBytes.ToStorageReading();
        baseReport.Fields["Partition"] = PartitionLayout.ToStorageReading();
        baseReport.Fields["File system"] = FileSystem.ToStorageReading();
        baseReport.Fields["Connection status"] = ConnectionStatus.ToStorageReading();
        baseReport.Fields["USB controller"] = UsbController.ToStorageReading();
        baseReport.Fields["Negotiated speed"] = NegotiatedUsbSpeed.ToStorageReading();
        baseReport.Fields["SMART"] = SmartStatus.ToStorageReading();
        baseReport.Fields["Temperature"] = TemperatureCelsius.ToStorageReading();
        baseReport.Fields["NVMe telemetry"] = NvmeTelemetry.ToStorageReading();
        baseReport.Fields["Power-on hours"] = PowerOnHours.ToStorageReading();
        baseReport.Fields["Drive endurance"] = EndurancePercentRemaining.ToStorageReading();
        baseReport.Fields["Media errors"] = MediaErrors.ToStorageReading();
        baseReport.Fields["Telemetry providers"] = ActiveProviders.Count > 0
            ? new("AVAILABLE", string.Join(", ", ActiveProviders))
            : new("UNAVAILABLE");
        return baseReport;
    }

    public static string FormatTemperature(double celsius) =>
        $"{celsius.ToString("0.#", CultureInfo.InvariantCulture)} °C";
}

public interface IStorageTelemetryProvider
{
    string ProviderName { get; }
    System.Threading.Tasks.Task<StorageTelemetrySnapshot> CollectAsync(
        UsbTargetInfo target,
        string? devicePath = null,
        System.Threading.CancellationToken cancellationToken = default);
}
