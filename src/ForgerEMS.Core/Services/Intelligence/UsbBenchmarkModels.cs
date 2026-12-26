using System;

namespace VentoyToolkitSetup.Wpf.Services.Intelligence;

public enum UsbSpeedClassification
{
    Unknown = 0,
    Usb2 = 1,
    Usb3 = 2,
    UsbC = 3
}

public enum UsbPortRiskLevel
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

/// <summary>USB Builder target quality tier for hints (no license gating yet).</summary>
public enum UsbBuilderQuality
{
    Unknown = 0,
    Ideal = 1,
    Good = 2,
    Slow = 3,
    Risky = 4
}

/// <summary>Measurement-derived class from sequential file I/O (distinct from WMI <see cref="UsbSpeedClassification"/>).</summary>
public enum UsbSpeedMeasurementClass
{
    Unknown = 0,
    Usb2 = 1,
    Usb3 = 2,
    UsbC = 3,
    Bottleneck = 4
}

/// <summary>How a native USB file benchmark ended (distinct from UI "Cancelled" vs I/O failure).</summary>
public enum UsbNativeBenchmarkEndKind
{
    None = 0,
    Success = 1,
    /// <summary>Cooperative cancellation (user or superseding operation).</summary>
    OperationCanceled = 2,
    /// <summary>IOException or other non-cancel failure.</summary>
    IoOrSystemError = 3,
    /// <summary>Blocked by safety / validation before I/O.</summary>
    ValidationBlocked = 4
}

public enum UsbPortLabelValidity
{
    None = 0,
    VerifiedCurrent = 1,
    CurrentSessionManual = 2,
    NeedsVerification = 3,
    PortChangedSuspected = 4,
    TopologyUnavailable = 5,
    ManualLabelRecommended = 6,
    Ambiguous = 7
}

/// <summary>Persisted USB speed sample for Intelligence, diagnostics, and machine profile.</summary>
public sealed class UsbIntelligenceBenchmarkResult
{
    public string ProfileName { get; init; } = string.Empty;
    public int BlockKiB { get; init; }
    public bool ReadBypassedCache { get; init; }
    public double? ReadIops => Rate(ActualBytesRead, ReadElapsedMs);
    public double? WriteIops => Rate(ActualBytesWritten, WriteElapsedMs);
    public double? MeanWriteMilliseconds => 1000 / WriteIops;
    public double? MeanReadMilliseconds => 1000 / ReadIops;

    private double? Rate(long bytes, long milliseconds) =>
        Succeeded && bytes > 0 && BlockKiB > 0 && milliseconds > 0
            ? bytes * 1000.0 / (BlockKiB * 1024L) / milliseconds : null;

    public string VolumeIdentityHash { get; init; } = string.Empty;

    public bool MatchesVolume(string? identity) =>
        !string.IsNullOrWhiteSpace(identity) && string.Equals(VolumeIdentityHash, identity, StringComparison.OrdinalIgnoreCase);

    public bool Succeeded { get; init; }

    /// <summary>Populated when <see cref="Succeeded"/> is false; distinguishes cancel from I/O errors.</summary>
    public UsbNativeBenchmarkEndKind EndKind { get; init; }

    public double WriteSpeedMBps { get; init; }

    public double ReadSpeedMBps { get; init; }

    public double VerifiedWriteMbps { get; init; }

    public double? VerifiedReadMbps { get; init; }

    public double? RawReadMbps { get; init; }

    public bool IsReadCacheSuspected { get; init; }

    public string ReadVerificationStatus { get; init; } = string.Empty;

    public int DurationMs { get; init; }

    public int TestSizeMb { get; init; }

    public UsbSpeedMeasurementClass Classification { get; init; }

    public int ConfidenceScore { get; init; }

    public DateTimeOffset Timestamp { get; init; }

    public string SummaryLine { get; init; } = string.Empty;

    public string DetailReason { get; init; } = string.Empty;

    public long ActualBytesWritten { get; init; }

    public long ActualBytesRead { get; init; }

    public long WriteElapsedMs { get; init; }

    public long ReadElapsedMs { get; init; }

    public bool ReadLikelyCached { get; init; }

    public bool ReadIsEstimate { get; init; }

    public string BenchmarkConfidence { get; init; } = string.Empty;

    public string AccuracyWarning { get; init; } = string.Empty;

    public bool? AttachedToVerifiedPort { get; init; }

    public string AttachedPortLabel { get; init; } = string.Empty;

    public UsbPortLabelValidity PortLabelValidity { get; init; }

    public static UsbIntelligenceBenchmarkResult Failed(string message, UsbNativeBenchmarkEndKind endKind = UsbNativeBenchmarkEndKind.IoOrSystemError) =>
        new()
        {
            Succeeded = false,
            EndKind = endKind,
            Classification = UsbSpeedMeasurementClass.Unknown,
            ConfidenceScore = 15,
            Timestamp = DateTimeOffset.UtcNow,
            SummaryLine = message,
            DetailReason = "Benchmark did not complete."
        };
}
