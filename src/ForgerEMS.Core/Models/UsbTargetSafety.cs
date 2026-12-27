using System;

namespace VentoyToolkitSetup.Wpf.Models;

public static class UsbTargetSafety
{
    /// <summary>User-facing explanation when the Windows OS volume is excluded from USB/Ventoy actions (UI).</summary>
    public const string WindowsOsDriveBlockedExplanation =
        "ForgerEMS blocks the Windows OS drive from USB build actions to prevent wiping the machine.";

    public static string? GetExecutionBlockReason(UsbTargetInfo? target)
    {
        if (target is null)
        {
            return "Select the main USB storage partition before running this action.";
        }

        if (IsProtectedSystemDrive(target))
        {
            return WindowsOsDriveBlockedExplanation;
        }

        if (target.BusType.Trim().ToUpperInvariant() is "NVME" or "SATA" or "ATA" or "RAID" or "SAS" or "ISCSI" or "SPACES" or "VIRTUAL" ||
            target.RootPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            target.DriveType.Equals("Network", StringComparison.OrdinalIgnoreCase))
            return "Internal, virtual and network storage cannot be used as a USB target.";

        // Compare Windows volume roots. A directory-backed validator has no drive-letter mapping.
        if (target.RootPath.Length >= 2 && target.RootPath[1] == ':' &&
            (target.RootPath.TrimEnd('\\', '/').Length == 2 || target.DriveLetter.TrimEnd(':').Length == 1))
        {
            var root = char.ToUpperInvariant(target.RootPath[0]);
            if (root is 'K' or 'Z' || !char.IsAsciiLetter(root) ||
                (!string.IsNullOrWhiteSpace(target.DriveLetter) &&
                 !target.DriveLetter.Trim().TrimEnd(':').Equals(root.ToString(), StringComparison.OrdinalIgnoreCase)))
                return "Reserved drive or inconsistent USB drive letter. Refresh the device list.";
        }

        var hasVentoyEfiLabel = target.Label.Contains("VTOYEFI", StringComparison.OrdinalIgnoreCase);
        var isTooSmall = target.TotalBytes > 0 && target.TotalBytes < UsbTargetInfo.MinimumTargetBytes;
        // Storage-provider boot/system flags are authoritative. A bootable USB is not
        // necessarily the disk currently booting Windows (see UsbDetectionService).
        var bootOrSystemFlagBlocks = target.IsSystemDrive || target.IsBootDrive;

        if (hasVentoyEfiLabel || target.IsEfiSystemPartition || target.IsUndersizedPartition || isTooSmall)
        {
            return
                "You selected a boot partition, not the main USB storage." + Environment.NewLine + Environment.NewLine +
                $"Target: {target.RootPath} ({target.LabelDisplay})" + Environment.NewLine +
                $"Size: {target.DisplayTotalBytes}" + Environment.NewLine +
                $"Filesystem: {target.FileSystem}" + Environment.NewLine +
                $"IsBoot: {target.IsBootDrive}" + Environment.NewLine +
                $"IsSystem: {target.IsSystemDrive}" + Environment.NewLine +
                $"Partition type: {target.PartitionTypeDisplay}" + Environment.NewLine +
                "Select the largest main USB data partition instead.";
        }

        if (bootOrSystemFlagBlocks)
        {
            return
                "This target is marked as a Windows boot or system partition and is blocked." + Environment.NewLine + Environment.NewLine +
                $"Target: {target.RootPath} ({target.LabelDisplay})" + Environment.NewLine +
                $"IsBoot: {target.IsBootDrive}" + Environment.NewLine +
                $"IsSystem: {target.IsSystemDrive}" + Environment.NewLine +
                $"Partition type: {target.PartitionTypeDisplay}";
        }

        if (!target.IsLikelyUsb)
        {
            return "This target is not detected as removable USB media or a safe Ventoy USB data partition.";
        }

        if (!target.IsSelectable)
        {
            return string.IsNullOrWhiteSpace(target.SelectionWarningDisplay)
                ? "This USB target is blocked and cannot be used for Setup USB, Update USB, or Ventoy actions."
                : target.SelectionWarningDisplay;
        }

        return null;
    }

    public static bool IsSafeForBenchmark(UsbTargetInfo? target, out string blockReason)
    {
        var executionBlockReason = GetExecutionBlockReason(target);
        if (!string.IsNullOrWhiteSpace(executionBlockReason))
        {
            blockReason = executionBlockReason;
            return false;
        }

        if (target is null)
        {
            blockReason = "Select a USB target before benchmarking.";
            return false;
        }

        var mediaOkForBenchmark =
            target.IsRemovableMedia ||
            target.IsPreferredUsbTarget ||
            target.IsLargeDataPartition ||
            target.HasVentoyStyleLargeDataPartition;

        if (!mediaOkForBenchmark)
        {
            blockReason =
                "Benchmark runs only on removable USB volumes or a recognized large Ventoy/USB data partition.";
            return false;
        }

        const long benchmarkMinFreeBytes = (128L + 128L) * 1024 * 1024;
        if (target.FreeBytes < benchmarkMinFreeBytes)
        {
            blockReason =
                $"Not enough free space for a USB file benchmark (need about {UsbTargetInfo.FormatBytes(benchmarkMinFreeBytes)} free).";
            return false;
        }

        blockReason = string.Empty;
        return true;
    }

    /// <summary>Linux mount points that belong to the running system and must never be written to.</summary>
    private static readonly string[] ProtectedUnixRoots =
    {
        "/bin", "/boot", "/dev", "/efi", "/etc", "/home", "/lib", "/lib64", "/nix", "/opt",
        "/ostree", "/proc", "/root", "/sbin", "/snap", "/srv", "/sys", "/sysroot", "/usr", "/var",
        "/cdrom", "/isodevice", "/rofs", "/live/image",
        "/run/live/medium", "/lib/live/mount/medium", "/run/initramfs/live",
        "/run/initramfs/isoscan", "/run/rootfsbase", "/run/archiso/bootmnt"
    };

    /// <summary>
    /// Drive letters are reused. Says why the volume now at the target's path is not the one that
    /// was listed, or null when it still is. A null label means nothing is there.
    /// </summary>
    public static string? GetChangedDriveReason(UsbTargetInfo target, string? currentLabel, long currentTotalBytes) =>
        GetChangedDriveReason(target, currentLabel, currentTotalBytes, currentVolumeSerial: null);

    /// <summary>
    /// Verifies that the volume currently at the target's path still matches what was listed,
    /// comparing volume serial/UUID when known so identical-looking drives cannot be confused.
    /// </summary>
    public static string? GetChangedDriveReason(
        UsbTargetInfo target,
        string? currentLabel,
        long currentTotalBytes,
        string? currentVolumeSerial)
    {
        // A file system is a little smaller than its partition, hence the five percent.
        var sameLabelAndSize = currentLabel is not null &&
                               string.Equals(currentLabel, target.Label, StringComparison.OrdinalIgnoreCase) &&
                               (target.TotalBytes <= 0 || Math.Abs(currentTotalBytes - target.TotalBytes) <= target.TotalBytes / 20);

        var expectedSerial = NormalizeSerial(target.VolumeSerialNumber);
        var actualSerial = NormalizeSerial(currentVolumeSerial);
        var serialMatches = expectedSerial.Length > 0 &&
                            string.Equals(expectedSerial, actualSerial, StringComparison.OrdinalIgnoreCase);

        return sameLabelAndSize && serialMatches
            ? null
            : $"The drive at {target.RootPath} is not the one that was listed, or it has been removed. " +
              "Refresh the USB targets and select the drive again.";
    }

    /// <summary>
    /// Refuses operations when multiple mounted volumes report the same normalized volume serial/UUID
    /// or when the target has no verifiable volume identifier.
    /// </summary>
    public static string? GetDuplicateVolumeIdentityReason(
        UsbTargetInfo target,
        System.Collections.Generic.IEnumerable<UsbTargetInfo> targets)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targets);

        var expectedSerial = NormalizeSerial(target.VolumeSerialNumber);
        if (expectedSerial.Length == 0)
        {
            return $"The drive at {target.RootPath} has no verifiable volume identifier. Refresh USB targets and select a verified drive.";
        }

        foreach (var other in targets)
        {
            if (other is null || string.Equals(other.RootPath, target.RootPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(NormalizeSerial(other.VolumeSerialNumber), expectedSerial, StringComparison.OrdinalIgnoreCase))
            {
                return "Multiple volumes have this identifier. Disconnect the duplicate and refresh USB targets.";
            }
        }

        return null;
    }

    private static string NormalizeSerial(string? serial) =>
        string.IsNullOrWhiteSpace(serial)
            ? string.Empty
            : serial.Trim().Replace("-", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// True when <paramref name="path"/> is a symbolic link, directory junction, or other reparse point
    /// (including dangling links). Bare volume roots such as "/" or "E:\" return false.
    /// </summary>
    public static bool IsLinkOrReparsePoint(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var full = System.IO.Path.GetFullPath(path);
            var root = System.IO.Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) &&
                string.Equals(
                    System.IO.Path.TrimEndingDirectorySeparator(full),
                    System.IO.Path.TrimEndingDirectorySeparator(root),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var fileInfo = new System.IO.FileInfo(full);
            if (fileInfo.LinkTarget is not null)
            {
                return true;
            }

            var dirInfo = new System.IO.DirectoryInfo(full);
            if (dirInfo.LinkTarget is not null)
            {
                return true;
            }

            if (fileInfo.Exists || dirInfo.Exists)
            {
                return (System.IO.File.GetAttributes(full) & System.IO.FileAttributes.ReparsePoint) != 0;
            }

            return false;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static bool IsProtectedSystemDrive(UsbTargetInfo target) =>
        IsProtectedSystemDrive(target, Environment.GetEnvironmentVariable("SystemDrive"));

    /// <param name="systemDrive">The drive Windows runs from, such as "D:"; C: is refused regardless.</param>
    public static bool IsProtectedSystemDrive(UsbTargetInfo target, string? systemDrive)
    {
        if (target.RootPath.StartsWith('/'))
        {
            return IsProtectedUnixMountPoint(target.RootPath);
        }

        var driveLetter = string.IsNullOrWhiteSpace(target.DriveLetter)
            ? target.RootPath.Trim().TrimEnd('\\', ':')
            : target.DriveLetter.Trim().TrimEnd(':');

        return string.Equals(driveLetter, "C", StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(systemDrive) &&
                string.Equals(driveLetter, systemDrive.TrimEnd('\\', ':'), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for "/" and for system directories or anything mounted beneath them.</summary>
    public static bool IsProtectedUnixMountPoint(string mountPoint)
    {
        if (string.IsNullOrWhiteSpace(mountPoint))
        {
            return true;
        }

        var path = NormalizeUnixPath(mountPoint);
        if (path.Length == 0)
        {
            return true;
        }

        foreach (var root in ProtectedUnixRoots)
        {
            if (path.Equals(root, StringComparison.Ordinal) || path.StartsWith(root + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeUnixPath(string mountPoint)
    {
        var stack = new System.Collections.Generic.List<string>();
        foreach (var part in mountPoint.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                continue;
            }

            stack.Add(part);
        }

        return stack.Count == 0 ? string.Empty : "/" + string.Join('/', stack);
    }
}
