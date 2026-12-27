using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ForgerEMS.Core.Toolkit;

namespace ForgerEMS.Core.Services.StorageIntelligence;

/// <summary>
/// Persists redacted storage telemetry snapshots atomically and exports JSON/CSV diagnostic reports.
/// </summary>
public sealed class StorageTelemetryHistoryStore
{
    private const int MaxEntries = 200;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
    private readonly string _path;

    public StorageTelemetryHistoryStore(string path)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
    }

    public IReadOnlyList<StorageTelemetrySnapshot> LoadAll()
    {
        try
        {
            if (!File.Exists(_path)) return Array.Empty<StorageTelemetrySnapshot>();
            var full = Path.GetFullPath(_path);
            var dir = Path.GetDirectoryName(full);
            var name = Path.GetFileName(full);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) ||
                !ToolkitPaths.TryResolve(dir, name, out var resolved, out _))
            {
                return Array.Empty<StorageTelemetrySnapshot>();
            }

            var list = JsonSerializer.Deserialize<List<StorageTelemetrySnapshot>>(File.ReadAllText(resolved), JsonOptions);
            return list ?? new List<StorageTelemetrySnapshot>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Array.Empty<StorageTelemetrySnapshot>();
        }
    }

    public IReadOnlyList<StorageTelemetrySnapshot> Append(StorageTelemetrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var entries = LoadAll().ToList();
        entries.Insert(0, snapshot);
        if (entries.Count > MaxEntries)
        {
            entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
        }

        SaveAtomic(_path, JsonSerializer.Serialize(entries, JsonOptions), overwrite: true);
        return entries;
    }

    public static void ExportJson(StorageTelemetrySnapshot snapshot, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        SaveAtomic(destinationPath, JsonSerializer.Serialize(snapshot, JsonOptions), overwrite: false);
    }

    public static void ExportCsv(IReadOnlyList<StorageTelemetrySnapshot> snapshots, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var sb = new StringBuilder();
        sb.AppendLine("ObservedUtc,TargetIdentityHash,DisplayName,OverallHealth,SmartStatus,TemperatureC,PowerOnHours,EndurancePercent,MediaErrors,UsbController,NegotiatedSpeed,Manufacturer,Model,Firmware,CapacityBytes,FileSystem,Providers");
        foreach (var s in snapshots)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                Csv(s.ObservedUtc.ToString("O", CultureInfo.InvariantCulture)),
                Csv(s.TargetIdentityHash),
                Csv(s.DisplayName),
                Csv(s.OverallHealth.ToString()),
                Csv(s.SmartStatus.SummaryText),
                Csv(s.TemperatureCelsius.NumericValue?.ToString("0.#", CultureInfo.InvariantCulture) ?? s.TemperatureCelsius.StateLabel),
                Csv(s.PowerOnHours.NumericValue?.ToString("0", CultureInfo.InvariantCulture) ?? s.PowerOnHours.StateLabel),
                Csv(s.EndurancePercentRemaining.NumericValue?.ToString("0.#", CultureInfo.InvariantCulture) ?? s.EndurancePercentRemaining.StateLabel),
                Csv(s.MediaErrors.NumericValue?.ToString("0", CultureInfo.InvariantCulture) ?? s.MediaErrors.StateLabel),
                Csv(s.UsbController.SummaryText),
                Csv(s.NegotiatedUsbSpeed.SummaryText),
                Csv(s.Manufacturer.SummaryText),
                Csv(s.Model.SummaryText),
                Csv(s.FirmwareRevision.SummaryText),
                Csv(s.ReportedCapacityBytes.NumericValue?.ToString("0", CultureInfo.InvariantCulture) ?? s.ReportedCapacityBytes.StateLabel),
                Csv(s.FileSystem.SummaryText),
                Csv(string.Join(";", s.ActiveProviders))
            }));
        }

        SaveAtomic(destinationPath, sb.ToString(), overwrite: false);
    }

    private static string Csv(string? value)
    {
        var text = value ?? string.Empty;
        // Neutralize spreadsheet formula prefixes when exporting CSV.
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@')
        {
            text = "'" + text;
        }

        return $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    internal static void SaveAtomic(string path, string content, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("Export path is empty.");
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        var fileName = Path.GetFileName(full);
        var error = string.Empty;
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName) ||
            !ToolkitPaths.TryResolve(directory, fileName, out var resolved, out error))
        {
            throw new IOException(string.IsNullOrWhiteSpace(error) ? "Unsafe file path." : error);
        }

        Directory.CreateDirectory(directory);
        if (!overwrite && (File.Exists(resolved) || Directory.Exists(resolved)))
        {
            throw new IOException($"Refused to overwrite existing path: '{resolved}'.");
        }

        if (!ToolkitPaths.TryResolve(directory, $"{fileName}.{Guid.NewGuid():N}.tmp", out var temporary, out error))
        {
            throw new IOException(error);
        }

        var staged = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            if (!ToolkitPaths.TryResolve(directory, fileName, out _, out error))
            {
                throw new IOException(error);
            }

            File.Move(temporary, resolved, overwrite);
            staged = false;
        }
        finally
        {
            if (staged && ToolkitPaths.TryResolve(directory, Path.GetFileName(temporary), out _, out _))
            {
                File.Delete(temporary);
            }
        }
    }
}
