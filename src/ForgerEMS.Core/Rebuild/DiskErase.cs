using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForgerEMS.Core.Rebuild;

public sealed record UsbVolume(string Letter, string Label, string FileSystem, long SizeBytes);

/// <summary>A whole physical disk, as the disk script reports it.</summary>
public sealed record UsbDisk(
    int Number,
    string UniqueId,
    string SerialNumber,
    string Model,
    long SizeBytes,
    string BusType,
    bool IsSystem,
    bool IsBoot,
    bool IsReadOnly,
    IReadOnlyList<UsbVolume> Volumes)
{
    public string VentoyDataLetter { get; init; } = string.Empty;
    public bool ProtectedLayout { get; init; }
    public bool IsOffline { get; init; }
}

/// <summary>
/// Whether a whole disk may be erased. The erase script applies the same rules again to the live
/// disk; this copy is what the app shows before anything is asked for.
/// </summary>
public static class DiskErase
{
    public const long MinimumBytes = 1L << 30;

    /// <summary>What the user has to type. It names the disk, so it cannot be carried to another.</summary>
    public static string ConfirmationPhrase(UsbDisk disk) => $"ERASE DISK {disk.Number}";

    public static bool IsConfirmed(UsbDisk disk, string? typed) =>
        string.Equals(typed?.Trim(), ConfirmationPhrase(disk), StringComparison.Ordinal);

    /// <summary>Why this disk must not be erased, or null.</summary>
    /// <param name="systemDrive">The drive Windows runs from, such as "C:".</param>
    /// <param name="applicationPath">Where ForgerEMS is running from.</param>
    /// <param name="requiredBytes">Room the chosen toolkit needs, or 0 when unknown.</param>
    public static string? GetBlockReason(
        UsbDisk disk, IReadOnlyList<UsbDisk> allDisks, string? systemDrive, string? applicationPath, long requiredBytes = 0)
    {
        if (disk.IsSystem || disk.IsBoot)
        {
            return "This is the disk the computer starts or runs from.";
        }

        if (!disk.BusType.Equals("USB", StringComparison.OrdinalIgnoreCase))
        {
            return "Only USB drives can be erased here.";
        }

        if (Holds(disk, "C") || Holds(disk, Letter(systemDrive)))
        {
            return "This disk holds the drive Windows runs from.";
        }

        if (Holds(disk, Letter(applicationPath)))
        {
            return "ForgerEMS is running from this disk. Start it from the computer to erase this drive.";
        }

        if (disk.ProtectedLayout || Holds(disk, "K") || Holds(disk, "Z"))
            return "This disk has a protected or unreadable partition layout or reserved drive letter.";

        if (disk.IsOffline)
        {
            return "This disk is offline. Bring it online before erasing.";
        }

        if (disk.IsReadOnly)
        {
            return "This disk is write-protected.";
        }

        if (disk.SizeBytes < MinimumBytes)
        {
            return "This disk is smaller than 1 GB.";
        }

        if (requiredBytes > 0 && disk.SizeBytes < requiredBytes)
        {
            return "This disk is too small for the toolkit you selected.";
        }

        var others = allDisks.Where(other => other.Number != disk.Number).ToList();
        if (string.IsNullOrWhiteSpace(disk.UniqueId))
        {
            return "This disk reports no identity. Erasing it safely requires a unique disk identifier.";
        }
        else if (others.Any(other => other.UniqueId.Equals(disk.UniqueId, StringComparison.OrdinalIgnoreCase)))
        {
            return "Two drives report the same identity. Unplug the one you do not want erased, then refresh.";
        }

        return null;
    }

    /// <summary>The disk that was confirmed is still the disk at that number.</summary>
    public static bool IsSameDisk(UsbDisk confirmed, UsbDisk now) =>
        !string.IsNullOrWhiteSpace(confirmed.UniqueId) &&
        confirmed.Number == now.Number &&
        confirmed.Model.Equals(now.Model, StringComparison.OrdinalIgnoreCase) &&
        confirmed.SizeBytes == now.SizeBytes &&
        confirmed.UniqueId.Equals(now.UniqueId, StringComparison.OrdinalIgnoreCase) &&
        confirmed.SerialNumber.Equals(now.SerialNumber, StringComparison.OrdinalIgnoreCase);

    // Only for file-level writes after Ventoy. Erase callers always use GetBlockReason.
    public static string? GetDataBlockReason(UsbDisk disk, IReadOnlyList<UsbDisk> all, string letter,
        string? systemDrive, string? applicationPath, long requiredBytes = 0)
    {
        var dataOnly = disk.ProtectedLayout && letter.Length == 1 && char.IsAsciiLetter(letter[0]) &&
            letter.Equals(disk.VentoyDataLetter, StringComparison.OrdinalIgnoreCase) &&
            disk.Volumes.Count == 2 && disk.Volumes[0].Letter.Equals(letter, StringComparison.OrdinalIgnoreCase) &&
            disk.Volumes[0].Label.Equals("Ventoy", StringComparison.OrdinalIgnoreCase) &&
            disk.Volumes[1].Label.Equals("VTOYEFI", StringComparison.OrdinalIgnoreCase);
        if (dataOnly && disk.Volumes[0].SizeBytes < requiredBytes) return "The data volume is too small.";
        return GetBlockReason(dataOnly ? disk with { ProtectedLayout = false } : disk,
            all, systemDrive, applicationPath, requiredBytes);
    }

    /// <summary>Before writing a toolkit, verify both the physical disk and its current drive letter.</summary>
    public static bool IsConfirmedVolume(UsbDisk confirmed, IReadOnlyList<UsbDisk> disks, string letter,
        string? systemDrive, string? applicationPath)
    {
        if (letter.Length != 1 || !char.IsAsciiLetter(letter[0]))
        {
            return false;
        }

        var owners = disks.Where(d => Holds(d, letter)).ToList();
        return owners.Count == 1 && IsSameDisk(confirmed, owners[0]) &&
            GetDataBlockReason(owners[0], disks, letter, systemDrive, applicationPath) is null;
    }

    /// <summary>Reads the JSON array the disk script prints.</summary>
    public static IReadOnlyList<UsbDisk> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray().Select(disk => new UsbDisk(
            disk.GetProperty("number").GetInt32(),
            Text(disk, "uniqueId"),
            Text(disk, "serialNumber"),
            Text(disk, "model"),
            disk.GetProperty("sizeBytes").GetInt64(),
            Text(disk, "busType"),
            disk.GetProperty("isSystem").GetBoolean(),
            disk.GetProperty("isBoot").GetBoolean(),
            disk.GetProperty("isReadOnly").GetBoolean(),
            disk.GetProperty("volumes").EnumerateArray().Select(volume => new UsbVolume(
                Text(volume, "letter"),
                Text(volume, "label"),
                Text(volume, "fileSystem"),
                volume.GetProperty("sizeBytes").GetInt64())).ToList())
        {
            VentoyDataLetter = Text(disk, "ventoyDataLetter"),
            ProtectedLayout = disk.TryGetProperty("protectedLayout", out var layout) && layout.GetBoolean(),
            IsOffline = disk.TryGetProperty("isOffline", out var offline) && offline.GetBoolean()
        }).ToList();
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim()
            : string.Empty;

    private static string Letter(string? path) =>
        path is { Length: >= 2 } && path[1] == ':' ? path[..1] : string.Empty;

    private static bool Holds(UsbDisk disk, string letter) =>
        letter.Length > 0 && disk.Volumes.Any(v => v.Letter.Equals(letter, StringComparison.OrdinalIgnoreCase));
}
