using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using ForgerEMS.Core.Toolkit;

namespace VentoyToolkitSetup.Wpf.Models;

public sealed record StorageReading(string State, string? Value = null);
public sealed record StorageReport(DateTimeOffset ObservedUtc, Dictionary<string, StorageReading> Fields)
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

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
            ["Reported bytes"] = Read(device.TotalBytes > 0 ? device.TotalBytes.ToString(CultureInfo.InvariantCulture) : null),
            ["Free bytes"] = Read(device.FreeBytes >= 0 ? device.FreeBytes.ToString(CultureInfo.InvariantCulture) : null),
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
                    check.Evidence.BytesVerified.ToString(CultureInfo.InvariantCulture)),
            ["Whole device capacity"] = new("NOT TESTED")
        };
        return new(DateTimeOffset.UtcNow, fields);
    }

    public void Export(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new IOException("Storage report path is empty.");

        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        var fileName = Path.GetFileName(full);
        var error = string.Empty;
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName) ||
            !ToolkitPaths.TryResolve(directory, fileName, out var resolved, out error))
            throw new IOException(string.IsNullOrWhiteSpace(error) ? "Unsafe storage report path." : error);

        if (File.Exists(resolved) || Directory.Exists(resolved))
            throw new IOException($"Refused to overwrite existing path: '{resolved}'.");

        if (!ToolkitPaths.TryResolve(directory, $"{fileName}.{Guid.NewGuid():N}.tmp", out var temporary, out error))
            throw new IOException(error);

        var staged = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(stream, this, WriteOptions);
                stream.Flush(flushToDisk: true);
            }

            if (!ToolkitPaths.TryResolve(directory, fileName, out _, out error))
                throw new IOException(error);

            File.Move(temporary, resolved, overwrite: false);
            staged = false;
        }
        finally
        {
            if (staged && ToolkitPaths.TryResolve(directory, Path.GetFileName(temporary), out _, out _))
                File.Delete(temporary);
        }
    }
}

