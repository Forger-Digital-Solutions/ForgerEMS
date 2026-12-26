using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.Platform;

/// <summary>A volume on removable or USB storage.</summary>
public sealed record LinuxVolume(
    string DevicePath,
    string DiskName,
    string PartitionName,
    string Label,
    string FileSystem,
    string Uuid,
    long SizeBytes,
    long FreeBytes,
    string? MountPoint,
    string Transport,
    string Vendor,
    string Model,
    bool IsRemovable,
    bool IsReadOnly,
    bool IsEfiPartition,
    bool HasVentoyCompanion,
    string Serial = "")
{
    public bool IsMounted => !string.IsNullOrEmpty(MountPoint);

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Label) ? Label :
        !string.IsNullOrWhiteSpace(Model) ? Model : PartitionName;

    /// <summary>The shared safety and validation model, so both platforms apply the same rules.</summary>
    public UsbTargetInfo ToTarget()
    {
        var efiSlice = IsEfiPartition || Label.Equals("VTOYEFI", StringComparison.OrdinalIgnoreCase);
        var large = SizeBytes >= UsbTargetInfo.LargeDataPartitionBytes;
        var warning = !IsMounted ? "Mount this volume to use it."
            : IsReadOnly ? "This volume is mounted read-only."
            : efiSlice ? "Boot partition. Choose the large data partition."
            : string.Empty;

        return new UsbTargetInfo
        {
            RootPath = MountPoint ?? string.Empty,
            Label = Label,
            FileSystem = FileSystem,
            TotalBytes = SizeBytes,
            FreeBytes = FreeBytes,
            DriveType = IsRemovable ? "Removable" : "Fixed",
            BusType = Transport.ToUpperInvariant(),
            IsLikelyUsb = true,
            IsRemovableMedia = IsRemovable,
            DeviceBrand = Vendor,
            DeviceModel = Model,
            VolumeSerialNumber = Uuid,
            DeviceSerialNumber = Serial,
            IsEfiSystemPartition = IsEfiPartition,
            IsUndersizedPartition = SizeBytes < UsbTargetInfo.MinimumTargetBytes,
            IsLargeDataPartition = large,
            HasVentoyCompanionEfiPartition = HasVentoyCompanion,
            IsPreferredUsbTarget = HasVentoyCompanion && large && !efiSlice,
            IsSelectable = IsMounted && !IsReadOnly && !efiSlice,
            SelectionWarning = warning
        };
    }
}

/// <summary>
/// Turns `lsblk -J` output into removable volumes. Any disk that carries part of the
/// running system is excluded entirely, whatever it reports about being removable.
/// </summary>
public static class LsblkParser
{
    public const string Columns = "NAME,PATH,TYPE,SIZE,FSTYPE,LABEL,UUID,MOUNTPOINTS,RM,HOTPLUG,TRAN,VENDOR,MODEL,SERIAL,PARTTYPE,RO,FSAVAIL";

    private const string EfiPartitionType = "c12a7328-f81f-11d2-ba4b-00a0c93ec93b";

    public static IReadOnlyList<LinuxVolume> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var volumes = new List<LinuxVolume>();
        if (!document.RootElement.TryGetProperty("blockdevices", out var devices))
        {
            return volumes;
        }

        foreach (var disk in devices.EnumerateArray())
        {
            if (Text(disk, "type") != "disk" || ContainsSystemMount(disk))
            {
                continue;
            }

            var transport = Text(disk, "tran");
            var removable = Flag(disk, "rm") || Flag(disk, "hotplug");
            var external = transport.Equals("usb", StringComparison.OrdinalIgnoreCase) || Flag(disk, "rm");
            if (!external)
            {
                continue;
            }

            var parts = Children(disk).ToList();
            var hasVentoyEfi = parts.Any(p => Text(p, "label").Equals("VTOYEFI", StringComparison.OrdinalIgnoreCase));
            var diskSerial = Text(disk, "serial");

            // A disk formatted without a partition table carries the file system itself.
            var candidates = parts.Count > 0 ? parts : new List<JsonElement> { disk };
            foreach (var part in candidates)
            {
                var fileSystem = Text(part, "fstype");
                if (fileSystem.Equals("crypto_LUKS", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var mapped in Children(part).Where(c => Text(c, "type") == "crypt"))
                    {
                        TryAddVolume(volumes, disk, mapped, transport, diskSerial, removable, hasVentoyEfi, isEfiPartition: false);
                    }

                    continue;
                }

                TryAddVolume(
                    volumes,
                    disk,
                    part,
                    transport,
                    diskSerial,
                    removable,
                    hasVentoyEfi,
                    Text(part, "parttype").Equals(EfiPartitionType, StringComparison.OrdinalIgnoreCase));
            }
        }

        return volumes;
    }

    private static void TryAddVolume(
        List<LinuxVolume> volumes,
        JsonElement disk,
        JsonElement node,
        string transport,
        string diskSerial,
        bool removable,
        bool hasVentoyEfi,
        bool isEfiPartition)
    {
        var fileSystem = Text(node, "fstype");
        if (fileSystem.Length == 0 || fileSystem is "swap" or "LVM2_member" or "linux_raid_member")
        {
            return;
        }

        var mountPoint = MountPoints(node).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        var isReadOnly = Flag(node, "ro") ||
                         fileSystem.Equals("iso9660", StringComparison.OrdinalIgnoreCase) ||
                         fileSystem.Equals("squashfs", StringComparison.OrdinalIgnoreCase);
        volumes.Add(new LinuxVolume(
            Text(node, "path"),
            Text(disk, "name"),
            Text(node, "name"),
            Text(node, "label"),
            fileSystem,
            Text(node, "uuid"),
            Number(node, "size"),
            Number(node, "fsavail"),
            mountPoint,
            transport,
            Text(disk, "vendor"),
            Text(disk, "model"),
            removable,
            isReadOnly,
            isEfiPartition,
            hasVentoyEfi,
            diskSerial));
    }

    private static bool ContainsSystemMount(JsonElement node) =>
        MountPoints(node).Any(IsProtectedSystemOrSwapMount) ||
        Children(node).Any(ContainsSystemMount);

    private static bool IsProtectedSystemOrSwapMount(string mountPoint) =>
        string.Equals(mountPoint, "[SWAP]", StringComparison.Ordinal) ||
        UsbTargetSafety.IsProtectedUnixMountPoint(mountPoint);

    private static IEnumerable<JsonElement> Children(JsonElement node) =>
        node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array
            ? children.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    private static IEnumerable<string> MountPoints(JsonElement node)
    {
        if (node.TryGetProperty("mountpoints", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        yield return value;
                    }
                }
            }
        }
    }

    private static string Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim()
            : string.Empty;

    private static bool Flag(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) &&
        (value.ValueKind == JsonValueKind.True ||
         (value.ValueKind == JsonValueKind.String && value.GetString() == "1"));

    private static long Number(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetInt64(),
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => 0
        };
    }
}
