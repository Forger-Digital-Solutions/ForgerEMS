using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace ForgerEMS.Core.Services.StorageIntelligence;

public sealed record SmartctlParseResult(
    bool DeviceOpened,
    string? ErrorSummary,
    string? ModelFamily,
    string? ModelName,
    string? FirmwareVersion,
    bool HasSerial,
    long? CapacityBytes,
    string? Protocol,
    TelemetryReading SmartStatus,
    TelemetryReading TemperatureCelsius,
    TelemetryReading PowerOnHours,
    TelemetryReading EndurancePercentRemaining,
    TelemetryReading MediaErrors,
    TelemetryReading NvmeTelemetry,
    NvmeTelemetryDetails? NvmeDetails);

/// <summary>
/// Parses official smartmontools JSON output (`smartctl -j -i -H -A`) without bundling GPL binaries.
/// Differentiates USB bridge/driver unavailability from genuine SMART failure alerts.
/// </summary>
public static class SmartctlJsonParser
{
    public static SmartctlParseResult Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Unavailable("smartctl produced empty output.");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Unavailable("smartctl JSON root is not an object.");
        }

        var exitStatus = TryGetInt(root, "smartctl", "exit_status") ?? 0;
        var messages = ExtractMessages(root);
        var openFailed = (exitStatus & 0x02) != 0;
        var smartFailingBit = (exitStatus & 0x08) != 0;

        var modelFamily = TryGetString(root, "model_family");
        var modelName = TryGetString(root, "model_name");
        var firmware = TryGetString(root, "firmware_version");
        var hasSerial = !string.IsNullOrWhiteSpace(TryGetString(root, "serial_number"));
        var capacity = TryGetLong(root, "user_capacity", "bytes");
        var protocol = TryGetString(root, "device", "protocol");

        var hasHealthOrIdentity =
            !string.IsNullOrWhiteSpace(modelName) ||
            root.TryGetProperty("smart_status", out _) ||
            root.TryGetProperty("nvme_smart_health_information_log", out _) ||
            root.TryGetProperty("ata_smart_attributes", out _);

        if ((openFailed || exitStatus != 0) && !hasHealthOrIdentity)
        {
            var reason = messages.Count > 0
                ? string.Join(" ", messages)
                : "USB bridge or device permissions prevented SMART query.";
            return Unavailable(reason);
        }

        // SMART overall health
        TelemetryReading smartStatus;
        if (TryGetBool(root, "smart_status", "passed") is bool passed)
        {
            smartStatus = passed && !smartFailingBit
                ? TelemetryReading.Available("PASSED", 1, source: "smartctl")
                : TelemetryReading.Failed("FAILED", "Device reported SMART health failure.", 0, source: "smartctl");
        }
        else if (smartFailingBit)
        {
            smartStatus = TelemetryReading.Failed("FAILED", "smartctl reported failing health bitmask.", 0, source: "smartctl");
        }
        else
        {
            var msg = messages.Count > 0 ? string.Join(" ", messages) : "USB bridge did not expose SMART health status.";
            smartStatus = TelemetryReading.Unavailable(msg, source: "smartctl");
        }

        // NVMe health log
        NvmeTelemetryDetails? nvmeDetails = null;
        TelemetryReading nvmeReading = string.Equals(protocol, "NVMe", StringComparison.OrdinalIgnoreCase)
            ? TelemetryReading.Unavailable("NVMe health log not present in smartctl output.", source: "smartctl")
            : TelemetryReading.Unsupported("Device protocol is not NVMe.", source: "smartctl");

        double? tempC = TryGetDouble(root, "temperature", "current");
        long? powerOnHours = TryGetLong(root, "power_on_time", "hours");
        double? enduranceRemaining = null;
        long? mediaErrors = null;

        if (root.TryGetProperty("nvme_smart_health_information_log", out var nvmeLog) && nvmeLog.ValueKind == JsonValueKind.Object)
        {
            var pctUsed = TryGetInt(nvmeLog, "percentage_used");
            var availSpare = TryGetInt(nvmeLog, "available_spare");
            var spareThresh = TryGetInt(nvmeLog, "available_spare_threshold");
            var critWarn = TryGetInt(nvmeLog, "critical_warning");
            var nvmeMediaErrors = TryGetLong(nvmeLog, "media_errors");
            var nvmePoh = TryGetLong(nvmeLog, "power_on_hours");
            var powerCycles = TryGetLong(nvmeLog, "power_cycles");
            var unsafeShutdowns = TryGetLong(nvmeLog, "unsafe_shutdowns");
            var busyMins = TryGetLong(nvmeLog, "controller_busy_time");
            var nvmeTemp = TryGetDouble(nvmeLog, "temperature");

            tempC ??= nvmeTemp;
            powerOnHours ??= nvmePoh;
            if (pctUsed is int used)
            {
                enduranceRemaining = Math.Clamp(100 - used, 0, 100);
            }

            mediaErrors = nvmeMediaErrors;
            nvmeDetails = new NvmeTelemetryDetails(
                pctUsed, availSpare, spareThresh, critWarn,
                nvmeMediaErrors, powerCycles, unsafeShutdowns, busyMins);

            var parts = new List<string>();
            if (availSpare is int sp) parts.Add($"Spare {sp}%");
            if (pctUsed is int u) parts.Add($"Used {u}%");
            if (critWarn is int cw && cw != 0) parts.Add($"Critical warning 0x{cw:X2}");
            var summary = parts.Count > 0 ? string.Join(" · ", parts) : "NVMe SMART log present";
            nvmeReading = critWarn is > 0
                ? TelemetryReading.Failed(summary, "NVMe critical warning flag set.", critWarn, source: "smartctl")
                : TelemetryReading.Available(summary, pctUsed, "%", source: "smartctl");
        }

        // ATA SMART attributes table
        if (root.TryGetProperty("ata_smart_attributes", out var ata) &&
            ata.ValueKind == JsonValueKind.Object &&
            ata.TryGetProperty("table", out var table) &&
            table.ValueKind == JsonValueKind.Array)
        {
            long ataErrorSum = 0;
            var sawErrorAttr = false;

            foreach (var attr in table.EnumerateArray())
            {
                if (attr.ValueKind != JsonValueKind.Object) continue;
                var id = TryGetInt(attr, "id");
                var rawVal = TryGetLong(attr, "raw", "value");
                var normVal = TryGetInt(attr, "value");
                if (id is null) continue;

                switch (id.Value)
                {
                    case 194 or 190 when tempC is null && rawVal is >= 0 and <= 150:
                        // Low byte is Celsius when ATA packs min/max in upper bytes.
                        tempC = rawVal.Value & 0xFF;
                        break;
                    case 9 when powerOnHours is null && rawVal is >= 0:
                        powerOnHours = rawVal.Value;
                        break;
                    case 231 or 233 when enduranceRemaining is null && normVal is >= 0 and <= 100:
                        enduranceRemaining = normVal.Value;
                        break;
                    case 5 or 197 or 198 when rawVal is >= 0:
                        sawErrorAttr = true;
                        ataErrorSum += rawVal.Value;
                        break;
                }
            }

            if (sawErrorAttr && mediaErrors is null)
            {
                mediaErrors = ataErrorSum;
            }
        }

        var tempReading = tempC is double t
            ? (t >= 70.0
                ? TelemetryReading.Failed(StorageTelemetrySnapshot.FormatTemperature(t), "Drive temperature exceeds 70 °C.", t, "°C", "smartctl")
                : TelemetryReading.Available(StorageTelemetrySnapshot.FormatTemperature(t), t, "°C", "smartctl"))
            : TelemetryReading.Unavailable("Temperature sensor not reported by smartctl.", "smartctl");

        var pohReading = powerOnHours is long poh
            ? TelemetryReading.Available($"{poh.ToString("N0", CultureInfo.InvariantCulture)} h", poh, "hours", "smartctl")
            : TelemetryReading.Unavailable("Power-on hours not reported.", "smartctl");

        var enduranceReading = enduranceRemaining is double rem
            ? (rem <= 10.0
                ? TelemetryReading.Failed($"{rem:0}% remaining", "Flash endurance is critically low.", rem, "%", "smartctl")
                : TelemetryReading.Available($"{rem:0}% remaining", rem, "%", "smartctl"))
            : TelemetryReading.Unavailable("Drive endurance indicator not reported.", "smartctl");

        var mediaErrorReading = mediaErrors is long errs
            ? (errs > 0
                ? TelemetryReading.Failed($"{errs.ToString("N0", CultureInfo.InvariantCulture)} error(s)", "Uncorrected, pending, or reallocated media errors detected.", errs, "errors", "smartctl")
                : TelemetryReading.Available("0 errors", 0, "errors", "smartctl"))
            : TelemetryReading.Unavailable("Media error counters not reported.", "smartctl");

        return new SmartctlParseResult(
            DeviceOpened: true,
            ErrorSummary: messages.Count > 0 ? string.Join(" ", messages) : null,
            ModelFamily: modelFamily,
            ModelName: modelName,
            FirmwareVersion: firmware,
            HasSerial: hasSerial,
            CapacityBytes: capacity,
            Protocol: protocol,
            SmartStatus: smartStatus,
            TemperatureCelsius: tempReading,
            PowerOnHours: pohReading,
            EndurancePercentRemaining: enduranceReading,
            MediaErrors: mediaErrorReading,
            NvmeTelemetry: nvmeReading,
            NvmeDetails: nvmeDetails);
    }

    private static SmartctlParseResult Unavailable(string reason) =>
        new(
            DeviceOpened: false,
            ErrorSummary: reason,
            ModelFamily: null,
            ModelName: null,
            FirmwareVersion: null,
            HasSerial: false,
            CapacityBytes: null,
            Protocol: null,
            SmartStatus: TelemetryReading.Unavailable(reason, "smartctl"),
            TemperatureCelsius: TelemetryReading.Unavailable(reason, "smartctl"),
            PowerOnHours: TelemetryReading.Unavailable(reason, "smartctl"),
            EndurancePercentRemaining: TelemetryReading.Unavailable(reason, "smartctl"),
            MediaErrors: TelemetryReading.Unavailable(reason, "smartctl"),
            NvmeTelemetry: TelemetryReading.Unavailable(reason, "smartctl"),
            NvmeDetails: null);

    private static List<string> ExtractMessages(JsonElement root)
    {
        var list = new List<string>();
        if (root.TryGetProperty("smartctl", out var sc) &&
            sc.ValueKind == JsonValueKind.Object &&
            sc.TryGetProperty("messages", out var msgs) &&
            msgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var msg in msgs.EnumerateArray())
            {
                if (msg.ValueKind == JsonValueKind.Object &&
                    msg.TryGetProperty("string", out var str) &&
                    str.ValueKind == JsonValueKind.String)
                {
                    var text = str.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(text)) list.Add(text);
                }
            }
        }

        return list;
    }

    private static string? TryGetString(JsonElement el, params string[] path)
    {
        if (!TryNavigate(el, path, out var cur)) return null;
        return cur.ValueKind == JsonValueKind.String ? cur.GetString()?.Trim() : null;
    }

    private static bool? TryGetBool(JsonElement el, params string[] path)
    {
        if (!TryNavigate(el, path, out var cur)) return null;
        return cur.ValueKind is JsonValueKind.True or JsonValueKind.False ? cur.GetBoolean() : null;
    }

    private static int? TryGetInt(JsonElement el, params string[] path)
    {
        if (!TryNavigate(el, path, out var cur)) return null;
        return cur.ValueKind == JsonValueKind.Number && cur.TryGetInt32(out var v) ? v : null;
    }

    private static long? TryGetLong(JsonElement el, params string[] path)
    {
        if (!TryNavigate(el, path, out var cur)) return null;
        return cur.ValueKind == JsonValueKind.Number && cur.TryGetInt64(out var v) ? v : null;
    }

    private static double? TryGetDouble(JsonElement el, params string[] path)
    {
        if (!TryNavigate(el, path, out var cur)) return null;
        return cur.ValueKind == JsonValueKind.Number && cur.TryGetDouble(out var v) ? v : null;
    }

    private static bool TryNavigate(JsonElement root, string[] path, out JsonElement current)
    {
        current = root;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return false;
            }
        }

        return true;
    }
}
