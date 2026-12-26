using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VentoyToolkitSetup.Wpf.Models;

public sealed record StorageReading(string State, string? Value = null);
public sealed record StorageReport(DateTimeOffset ObservedUtc, Dictionary<string, StorageReading> Fields)
{
    public static StorageReport Capture(UsbTargetInfo device, DriveValidationResult? check = null)
    {
        static StorageReading Read(string? value) => string.IsNullOrWhiteSpace(value)
            ? new("UNAVAILABLE") : new("AVAILABLE", value);
        var reason = UsbTargetSafety.GetExecutionBlockReason(device);
        var fields = new Dictionary<string, StorageReading>
        {
            ["Manufacturer"] = Read(device.DeviceBrand),
            ["Model"] = Read(device.DeviceModel),
            ["Hardware serial"] = Read(string.IsNullOrWhiteSpace(device.DeviceSerialNumber) ? null : "Present (redacted)"),
            ["Reported bytes"] = Read(device.TotalBytes > 0 ? device.TotalBytes.ToString() : null),
            ["Free bytes"] = Read(device.FreeBytes >= 0 ? device.FreeBytes.ToString() : null),
            ["Connection"] = Read(device.BusType),
            ["File system"] = Read(device.FileSystem),
            ["Partition"] = Read(device.PartitionType),
            ["Write eligibility"] = Read(reason is null ? "Eligible at discovery. Recheck before writing." : "Blocked"),
            ["Negotiated speed"] = new("UNAVAILABLE"),
            ["SMART"] = new("UNAVAILABLE", "USB bridges can hide health data."),
            ["NVMe telemetry"] = new("UNSUPPORTED", "This provider reads volume information."),
            ["Temperature"] = new("UNAVAILABLE"),
            ["Media errors"] = new("UNAVAILABLE"),
            ["Stability"] = new("NOT TESTED"),
            ["Test file bytes verified"] = check is null ? new("NOT TESTED") :
                new(check.Status == DriveValidationStatus.Failed ? "FAILED" : "AVAILABLE",
                    check.Evidence.BytesVerified.ToString()),
            ["Whole device capacity"] = new("NOT TESTED")
        };
        return new(DateTimeOffset.UtcNow, fields);
    }

    public void Export(string path)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, this, new JsonSerializerOptions { WriteIndented = true });
    }
}
