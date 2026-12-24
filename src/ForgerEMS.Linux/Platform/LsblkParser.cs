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
    bool HasVentoyCompanion)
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
    public const string Columns = "NAME,PATH,TYPE,SIZE,FSTYPE,LABEL,UUID,MOUNTPOINTS,RM,HOTPLUG,TRAN,VENDOR,MODEL,PARTTYPE,RO,FSAVAIL";

    private const string EfiPartitionType = "c12a7328-f81f-11d2-ba4b-00a0c93ec93b";

    // The live-session paths are where Debian, Ubuntu, Fedora and Arch mount the medium they booted from.
    private static readonly string[] SystemMountPoints =
    {
        "/", "/boot", "/boot/efi", "/efi", "/home", "/usr", "/var", "[SWAP]",
        "/cdrom", "/run/live/medium", "/lib/live/mount/medium", "/run/initramfs/live", "/run/archiso/bootmnt"
    };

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

            // A disk formatted without a partition table carries the file system itself.
            var candidates = parts.Count > 0 ? parts : new List<JsonElement> { disk };
            foreach (var part in candidates)
            {
                var fileSystem = Text(part, "fstype");
                if (fileSystem.Length == 0 || fileSystem is "swap" or "LVM2_member" or "linux_raid_member")
                {
                    continue;
                }

                var mountPoint = MountPoints(part).FirstOrDefault();
                volumes.Add(new LinuxVolume(
                    Text(part, "path"),
                    Text(disk, "name"),
                    Text(part, "name"),
                    Text(part, "label"),
                    fileSystem,
                    Text(part, "uuid"),
                    Number(part, "size"),
                    Number(part, "fsavail"),
                    mountPoint,
                    transport,
                    Text(disk, "vendor"),
                    Text(disk, "model"),
                    removable,
                    Flag(part, "ro"),
                    Text(part, "parttype").Equals(EfiPartitionType, StringComparison.OrdinalIgnoreCase),
                    hasVentoyEfi));
            }
        }

        return volumes;
    }

    private static bool ContainsSystemMount(JsonElement node) =>
        MountPoints(node).Any(point => SystemMountPoints.Contains(point, StringComparer.Ordinal)) ||
        Children(node).Any(ContainsSystemMount);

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
                    yield return item.GetString()!;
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
