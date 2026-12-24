using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.Tests;

public sealed class DriveDetectionTests
{
    private static string Disk(string name, string transport, bool removable, params string[] partitions) =>
        $$"""
        {"name":"{{name}}","path":"/dev/{{name}}","type":"disk","size":64000000000,"fstype":null,"mountpoints":[null],
         "rm":{{(removable ? "true" : "false")}},"hotplug":false,"tran":"{{transport}}","vendor":"Acme ","model":"Stick",
         "children":[{{string.Join(",", partitions)}}]}
        """;

    private static string Part(string name, string label, string fileSystem, long size, string? mount, string partType = "0x0c") =>
        $$"""
        {"name":"{{name}}","path":"/dev/{{name}}","type":"part","size":{{size}},"fstype":"{{fileSystem}}","label":"{{label}}",
         "mountpoints":[{{(mount is null ? "null" : $"\"{mount}\"")}}],"ro":false,"parttype":"{{partType}}","fsavail":{{(mount is null ? "null" : "1000000000")}}}
        """;

    private static IReadOnlyList<LinuxVolume> Parse(params string[] disks) =>
        LsblkParser.Parse($$"""{"blockdevices":[{{string.Join(",", disks)}}]}""");

    [Theory]
    [InlineData("/")]
    [InlineData("/boot/efi")]
    [InlineData("/home")]
    [InlineData("[SWAP]")]
    public void DiskCarryingTheRunningSystem_IsNeverListed_EvenWhenItIsUsb(string systemMount)
    {
        var volumes = Parse(Disk("sda", "usb", true,
            Part("sda1", "system", "ext4", 30_000_000_000, systemMount),
            Part("sda2", "data", "exfat", 30_000_000_000, "/media/u/data")));

        Assert.Empty(volumes);
    }

    // A live session runs from the stick itself; its other partitions are not spare space.
    [Theory]
    [InlineData("/cdrom")]
    [InlineData("/run/live/medium")]
    [InlineData("/run/initramfs/live")]
    [InlineData("/run/archiso/bootmnt")]
    [InlineData("/lib/live/mount/medium")]
    public void TheStickALiveSystemBootedFrom_IsNeverListed(string liveMount)
    {
        var volumes = Parse(Disk("sdb", "usb", true,
            Part("sdb1", "live", "iso9660", 4_000_000_000, liveMount),
            Part("sdb2", "persistence", "ext4", 30_000_000_000, "/media/u/persistence")));

        Assert.Empty(volumes);
        Assert.True(UsbTargetSafety.IsProtectedUnixMountPoint(liveMount));
    }

    [Fact]
    public void RemovableDrivesMountedUnderRunMedia_AreStillListed()
    {
        Assert.Single(Parse(Disk("sdb", "usb", true, Part("sdb1", "STICK", "exfat", 30_000_000_000, "/run/media/u/STICK"))));
        Assert.False(UsbTargetSafety.IsProtectedUnixMountPoint("/run/media/u/STICK"));
    }

    // Windows is not always on C:. Whatever drive it runs from must be refused.
    [Theory]
    [InlineData("E", "E:", true)]
    [InlineData("E", "e:", true)]
    [InlineData("C", "E:", true)] // C: stays refused as well
    [InlineData("F", "E:", false)]
    [InlineData("F", null, false)]
    public void TheDriveWindowsRunsFrom_IsProtected(string letter, string? systemDrive, bool blocked)
    {
        var target = new UsbTargetInfo { DriveLetter = letter, RootPath = letter + ":\\" };

        Assert.Equal(blocked, UsbTargetSafety.IsProtectedSystemDrive(target, systemDrive));
    }

    [Fact]
    public void InternalDisk_IsNotListed()
    {
        Assert.Empty(Parse(Disk("nvme0n1", "nvme", false, Part("nvme0n1p1", "Data", "ntfs", 30_000_000_000, "/mnt/data"))));
    }

    [Fact]
    public void VentoyStick_PrefersTheDataPartition_AndBlocksTheBootSlice()
    {
        var volumes = Parse(Disk("sdb", "usb", true,
            Part("sdb1", "Ventoy", "exfat", 30_000_000_000, "/media/u/Ventoy"),
            Part("sdb2", "VTOYEFI", "vfat", 33_554_432, "/media/u/VTOYEFI")));

        var data = volumes.Single(v => v.Label == "Ventoy").ToTarget();
        var boot = volumes.Single(v => v.Label == "VTOYEFI").ToTarget();

        Assert.True(data.IsPreferredUsbTarget);
        Assert.Null(UsbTargetSafety.GetExecutionBlockReason(data));
        Assert.False(boot.IsSelectable);
        Assert.NotNull(UsbTargetSafety.GetExecutionBlockReason(boot));
    }

    [Fact]
    public void UnmountedVolume_IsListedButNotSelectable()
    {
        var volume = Parse(Disk("sdc", "usb", true, Part("sdc1", "STICK", "vfat", 8_000_000_000, null))).Single();

        Assert.False(volume.IsMounted);
        Assert.False(volume.ToTarget().IsSelectable);
    }

    [Fact]
    public void StickWithoutAPartitionTable_IsListed()
    {
        var volumes = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdd","path":"/dev/sdd","type":"disk","size":8000000000,"fstype":"vfat","label":"RAW",
              "mountpoints":["/media/u/RAW"],"rm":"1","hotplug":"1","tran":"usb"}]}
            """);

        Assert.Equal("RAW", Assert.Single(volumes).Label);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/usr/local", true)]
    [InlineData("/home", true)]
    [InlineData("/var/tmp", true)]
    [InlineData("/media/user/Ventoy", false)]
    [InlineData("/run/media/user/Ventoy", false)]
    [InlineData("/mnt/usb", false)]
    [InlineData("/homes-share", false)]
    public void UnixSystemMountPoints_AreProtected(string mountPoint, bool expected)
    {
        Assert.Equal(expected, UsbTargetSafety.IsProtectedSystemDrive(new UsbTargetInfo { RootPath = mountPoint }));
    }

    [Fact]
    public void WindowsSystemDriveRule_IsUnchanged()
    {
        Assert.True(UsbTargetSafety.IsProtectedSystemDrive(new UsbTargetInfo { RootPath = @"C:\", DriveLetter = "C:" }));
        Assert.False(UsbTargetSafety.IsProtectedSystemDrive(new UsbTargetInfo { RootPath = @"E:\", DriveLetter = "E:" }));
    }
}

/// <summary>Drive letters are reused: what was listed may not be what is there now.</summary>
public sealed class ChangedDriveTests
{
    private static readonly UsbTargetInfo Listed = new() { RootPath = "E:\\", DriveLetter = "E", Label = "TECHBENCH", TotalBytes = 32_000_000_000 };

    [Theory]
    [InlineData("TECHBENCH", 31_900_000_000L, false)] // the file system is a little smaller than its partition
    [InlineData("techbench", 32_000_000_000L, false)]
    [InlineData("HOLIDAY", 32_000_000_000L, true)]
    [InlineData("TECHBENCH", 64_000_000_000L, true)]
    [InlineData("", 32_000_000_000L, true)]
    [InlineData(null, 0L, true)] // nothing there any more
    public void AnotherDriveAtTheSameLetter_IsRefused(string? label, long size, bool refused)
    {
        Assert.Equal(refused, UsbTargetSafety.GetChangedDriveReason(Listed, label, size) is not null);
    }
}
