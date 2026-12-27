using System;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Wpf.Tests;

public sealed class UsbTargetInfoTests
{
    [Theory]
    [InlineData("J", "C:\\", "USB")]
    [InlineData("J", "F:\\", "USB")]
    [InlineData("J", "J:\\", "NVMe")]
    [InlineData("J", "J:\\", "SATA")]
    [InlineData("J", "J:\\", "RAID")]
    [InlineData("J", "J:\\", "Virtual")]
    [InlineData("J", "J:\\", "File Backed Virtual")]
    [InlineData("J", "\\\\cloud\\share", "USB")]
    public void PreferredClassificationCannotOverrideUnsafeStorage(string letter, string path, string bus)
    {
        var disk = new UsbTargetInfo { DriveLetter = letter, RootPath = path, BusType = bus,
            IsPreferredUsbTarget = true, IsSelectable = true, IsLikelyUsb = true, IsLargeDataPartition = true,
            TotalBytes = 32L << 30, FreeBytes = 16L << 30 };
        Assert.NotNull(UsbTargetSafety.GetExecutionBlockReason(disk));
        Assert.False(UsbTargetSafety.IsSafeForBenchmark(disk, out _));
    }

    [Theory]
    [InlineData("K", "K:\\")]
    [InlineData("Z", "Z:\\")]
    public void VerifiedPhysicalUsbOnAnyNonSystemDriveLetterIsAllowed(string letter, string path)
    {
        var disk = new UsbTargetInfo { DriveLetter = letter, RootPath = path, BusType = "USB",
            DriveType = "Fixed", IsPreferredUsbTarget = true, IsSelectable = true, IsLikelyUsb = true,
            IsLargeDataPartition = true, TotalBytes = 128L << 30, FreeBytes = 120L << 30 };
        Assert.Null(UsbTargetSafety.GetExecutionBlockReason(disk));
        Assert.True(UsbTargetSafety.IsSafeForBenchmark(disk, out _));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024 * 1024, "1 MB")]
    [InlineData(1024L * 1024 * 1024, "1 GB")]
    public void FormatBytesReturnsExpectedDisplay(long bytes, string expected)
    {
        var actual = UsbTargetInfo.FormatBytes(bytes);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void UsbSafetyBlocksTinyVtoyefiPartition()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "E:\\",
            Label = "VTOYEFI",
            TotalBytes = 128L * 1024 * 1024,
            FileSystem = "FAT32",
            IsSelectable = false,
            IsEfiSystemPartition = true,
            IsUndersizedPartition = true
        };

        var reason = UsbTargetSafety.GetExecutionBlockReason(target);

        Assert.NotNull(reason);
        Assert.Contains("boot partition", reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("main USB storage", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsbSafetyBlocksEfiPartitionEvenWhenRemovable()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "E:\\",
            Label = "EFI",
            TotalBytes = 260L * 1024 * 1024,
            FreeBytes = 120L * 1024 * 1024,
            FileSystem = "FAT32",
            DriveType = "Removable",
            BusType = "USB",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = false,
            IsEfiSystemPartition = true,
            IsUndersizedPartition = true
        };

        Assert.NotNull(UsbTargetSafety.GetExecutionBlockReason(target));
        Assert.False(UsbTargetSafety.IsSafeForBenchmark(target, out _));
    }

    [Fact]
    public void UsbSafetyBlocksBenchmarkWhenFreeSpaceTooLow()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "F:\\",
            Label = "Ventoy",
            TotalBytes = 64L * 1024 * 1024 * 1024,
            FreeBytes = 64L * 1024 * 1024,
            FileSystem = "exFAT",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = true,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = false
        };

        Assert.False(UsbTargetSafety.IsSafeForBenchmark(target, out var reason));
        Assert.Contains("free space", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsbSafetyBlocksBenchmarkOnProtectedSystemDriveC()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "C:\\",
            Label = "OS",
            TotalBytes = 256L * 1024 * 1024 * 1024,
            FileSystem = "NTFS",
            IsLikelyUsb = false,
            IsRemovableMedia = false,
            IsSelectable = false,
            IsSystemDrive = true,
            IsBootDrive = true
        };

        Assert.False(UsbTargetSafety.IsSafeForBenchmark(target, out var benchmarkReason));
        Assert.False(string.IsNullOrWhiteSpace(benchmarkReason));
        Assert.Contains("Windows OS drive", benchmarkReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsbSafetyBlocksInjectedUnsafeSystemDriveEvenIfMarkedUsb()
    {
        var target = new UsbTargetInfo
        {
            DriveLetter = "C:",
            RootPath = "C:\\",
            Label = "Windows",
            TotalBytes = 512L * 1024 * 1024 * 1024,
            FreeBytes = 200L * 1024 * 1024 * 1024,
            FileSystem = "NTFS",
            DriveType = "Removable",
            BusType = "USB",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = true,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = true
        };

        Assert.Contains("Windows OS drive", UsbTargetSafety.GetExecutionBlockReason(target), StringComparison.OrdinalIgnoreCase);
        Assert.False(UsbTargetSafety.IsSafeForBenchmark(target, out _));
    }

    [Fact]
    public void UsbSafetyBlocksNonUsbInternalDataVolume()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "D:\\",
            Label = "Data",
            TotalBytes = 512L * 1024 * 1024 * 1024,
            FreeBytes = 256L * 1024 * 1024 * 1024,
            FileSystem = "NTFS",
            IsLikelyUsb = false,
            IsRemovableMedia = false,
            IsSelectable = true,
            IsLargeDataPartition = true
        };

        var reason = UsbTargetSafety.GetExecutionBlockReason(target);

        Assert.NotNull(reason);
        Assert.Contains("not detected as removable USB", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsbSafetyAllowsLargeRemovableDataPartition()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "F:\\",
            Label = "Ventoy",
            TotalBytes = 64L * 1024 * 1024 * 1024,
            FreeBytes = 512L * 1024 * 1024,
            FileSystem = "exFAT",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = true,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = true
        };

        var reason = UsbTargetSafety.GetExecutionBlockReason(target);
        var safeForBenchmark = UsbTargetSafety.IsSafeForBenchmark(target, out var benchmarkReason);

        Assert.Null(reason);
        Assert.True(safeForBenchmark);
        Assert.True(string.IsNullOrWhiteSpace(benchmarkReason));
    }

    [Fact]
    public void VentoyFixedDataPartition_IsPreferredSafetyCopy_NotSystemDiskWarning()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "D:\\",
            Label = "Ventoy",
            TotalBytes = 64L * 1024 * 1024 * 1024,
            FreeBytes = 512L * 1024 * 1024,
            FileSystem = "exFAT",
            DriveType = "Fixed USB",
            IsLikelyUsb = true,
            IsRemovableMedia = false,
            IsSelectable = true,
            IsSystemDrive = false,
            IsBootDrive = false,
            IsEfiSystemPartition = false,
            IsUndersizedPartition = false,
            HasVentoyCompanionEfiPartition = true,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = true
        };

        Assert.Equal("PREFERRED", target.SafetyStatusText);
        Assert.Contains("Ventoy data partition detected", target.SafetyReasonText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("system disk metadata", target.SafetyReasonText, StringComparison.OrdinalIgnoreCase);
        Assert.True(UsbTargetSafety.IsSafeForBenchmark(target, out var benchReason));
        Assert.True(string.IsNullOrWhiteSpace(benchReason));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VentoyPreferenceNeverOverridesLiveSystemFlags(bool system)
    {
        var target = new UsbTargetInfo
        {
            RootPath = "E:\\",
            Label = "Ventoy",
            TotalBytes = 119L * 1024 * 1024 * 1024,
            FreeBytes = 80L * 1024 * 1024 * 1024,
            FileSystem = "exFAT",
            DriveType = "Fixed USB",
            BusType = "USB",
            IsLikelyUsb = true,
            IsRemovableMedia = false,
            IsSelectable = true,
            IsSystemDrive = system,
            IsBootDrive = !system,
            IsEfiSystemPartition = false,
            IsUndersizedPartition = false,
            HasVentoyCompanionEfiPartition = true,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = true
        };

        Assert.NotNull(UsbTargetSafety.GetExecutionBlockReason(target));
        Assert.Equal("BLOCKED", target.SafetyStatusText);
        Assert.False(UsbTargetSafety.IsSafeForBenchmark(target, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void UsbSsdEnclosure_IsBenchmarkSafeWhenUsbLargeAndNonSystem()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "G:\\",
            Label = "TOOLSSD",
            TotalBytes = 512L * 1024 * 1024 * 1024,
            FreeBytes = 400L * 1024 * 1024 * 1024,
            FileSystem = "exFAT",
            DriveType = "Fixed",
            BusType = "USB",
            DeviceModel = "Portable SSD",
            IsLikelyUsb = true,
            IsRemovableMedia = false,
            IsSelectable = true,
            IsLargeDataPartition = true
        };

        Assert.True(UsbTargetSafety.IsSafeForBenchmark(target, out var reason));
        Assert.True(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void RemovableNonVentoy_IsSafeStatus()
    {
        var target = new UsbTargetInfo
        {
            RootPath = "E:\\",
            Label = "FORGER",
            TotalBytes = 32L * 1024 * 1024 * 1024,
            FreeBytes = 512L * 1024 * 1024,
            FileSystem = "NTFS",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = true,
            IsSystemDrive = false,
            IsBootDrive = false,
            IsLargeDataPartition = true,
            IsPreferredUsbTarget = false
        };

        Assert.Equal("SAFE", target.SafetyStatusText);
        Assert.Contains("Ready — removable USB detected", target.SafetyReasonText, StringComparison.OrdinalIgnoreCase);
    }
}
