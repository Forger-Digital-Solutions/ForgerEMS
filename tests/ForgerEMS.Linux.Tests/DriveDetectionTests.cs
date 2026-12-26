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
    [InlineData("/isodevice")]
    [InlineData("/rofs")]
    [InlineData("/live/image")]
    [InlineData("/run/live/medium")]
    [InlineData("/run/live/medium/sub")]
    [InlineData("/run/initramfs/live")]
    [InlineData("/run/archiso/bootmnt")]
    [InlineData("/lib/live/mount/medium")]
    [InlineData("/var/log")]
    [InlineData("/opt")]
    [InlineData("/etc")]
    public void TheStickALiveSystemBootedFrom_IsNeverListed(string liveMount)
    {
        var volumes = Parse(Disk("sdb", "usb", true,
            Part("sdb1", "live", "iso9660", 4_000_000_000, liveMount),
            Part("sdb2", "persistence", "ext4", 30_000_000_000, "/media/u/persistence")));

        Assert.Empty(volumes);
        Assert.True(UsbTargetSafety.IsProtectedUnixMountPoint(liveMount));
    }

    [Fact]
    public void SerialAndUuid_ArePropagatedToUsbTargetInfo()
    {
        var volumes = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdb","path":"/dev/sdb","type":"disk","size":64000000000,"fstype":null,"mountpoints":[null],
              "rm":true,"hotplug":true,"tran":"usb","vendor":"SanDisk","model":"Extreme","serial":"AA11223344",
              "children":[{"name":"sdb1","path":"/dev/sdb1","type":"part","size":60000000000,"fstype":"exfat","label":"TECHBENCH",
                "uuid":"1234-ABCD","mountpoints":["/media/u/TECHBENCH"],"ro":false,"parttype":"0x07","fsavail":20000000000}]}]}
            """);

        var volume = Assert.Single(volumes);
        Assert.Equal("AA11223344", volume.Serial);
        Assert.Equal("1234-ABCD", volume.Uuid);
        var target = volume.ToTarget();
        Assert.Equal("AA11223344", target.DeviceSerialNumber);
        Assert.Equal("1234-ABCD", target.VolumeSerialNumber);
    }

    [Fact]
    public void UnlockedLuksUsbVolume_IsListed_WhileLockedLuksIsSkipped_AndSystemLuksIsBlocked()
    {
        var unlocked = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdb","path":"/dev/sdb","type":"disk","size":64000000000,"fstype":null,"mountpoints":[null],
              "rm":true,"hotplug":true,"tran":"usb","vendor":"Acme","model":"Vault","serial":"SN-VAULT",
              "children":[{"name":"sdb1","path":"/dev/sdb1","type":"part","size":64000000000,"fstype":"crypto_LUKS","label":"","uuid":"outer",
                "mountpoints":[null],"ro":false,"parttype":"0x83",
                "children":[{"name":"luks-usb","path":"/dev/mapper/luks-usb","type":"crypt","size":63000000000,"fstype":"ext4","label":"VAULT",
                  "uuid":"inner-uuid","mountpoints":["/media/u/VAULT"],"ro":false,"fsavail":50000000000}]}]}]}
            """);
        var volume = Assert.Single(unlocked);
        Assert.Equal("/dev/mapper/luks-usb", volume.DevicePath);
        Assert.Equal("VAULT", volume.Label);
        Assert.Equal("inner-uuid", volume.Uuid);

        var locked = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdc","path":"/dev/sdc","type":"disk","size":64000000000,"fstype":null,"mountpoints":[null],
              "rm":true,"hotplug":true,"tran":"usb","vendor":"Acme","model":"Locked",
              "children":[{"name":"sdc1","path":"/dev/sdc1","type":"part","size":64000000000,"fstype":"crypto_LUKS","label":"","mountpoints":[null],"ro":false}]}]}
            """);
        Assert.Empty(locked);

        var systemLuks = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdd","path":"/dev/sdd","type":"disk","size":64000000000,"fstype":null,"mountpoints":[null],
              "rm":true,"hotplug":true,"tran":"usb","vendor":"Acme","model":"SysUsb",
              "children":[{"name":"sdd1","path":"/dev/sdd1","type":"part","size":64000000000,"fstype":"crypto_LUKS","mountpoints":[null],"ro":false,
                "children":[{"name":"cryptroot","path":"/dev/mapper/cryptroot","type":"crypt","size":63000000000,"fstype":"ext4","mountpoints":["/"],"ro":false}]}]}]}
            """);
        Assert.Empty(systemLuks);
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
    [InlineData("/efi", true)]
    [InlineData("/isodevice", true)]
    [InlineData("/bin", true)]
    [InlineData("/sbin", true)]
    [InlineData("/proc", true)]
    [InlineData("/sys", true)]
    [InlineData("/dev", true)]
    [InlineData("/snap/core", true)]
    [InlineData("/nix/store", true)]
    [InlineData("/ostree/deploy", true)]
    [InlineData("/sysroot", true)]
    [InlineData("/run/initramfs/isoscan", true)]
    [InlineData("/media/user/usb/../../../etc", true)]
    [InlineData("//boot//efi/", true)]
    [InlineData("/media/..", true)]
    [InlineData("/media/user/Ventoy", false)]
    [InlineData("/run/media/user/Ventoy", false)]
    [InlineData("/mnt/usb", false)]
    [InlineData("/homes-share", false)]
    public void UnixSystemMountPoints_AreProtected(string mountPoint, bool expected)
    {
        Assert.Equal(expected, UsbTargetSafety.IsProtectedSystemDrive(new UsbTargetInfo { RootPath = mountPoint }));
    }

    [Theory]
    [InlineData("iso9660")]
    [InlineData("squashfs")]
    public void InherentlyReadOnlyUsbFilesystems_AreMarkedReadOnlyAndNotSelectable(string fs)
    {
        var volumes = Parse(Disk("sde", "usb", true, Part("sde1", "LIVEISO", fs, 4_000_000_000, "/media/u/LIVEISO")));
        var volume = Assert.Single(volumes);

        Assert.True(volume.IsReadOnly);
        Assert.False(volume.ToTarget().IsSelectable);
        Assert.NotNull(UsbTargetSafety.GetExecutionBlockReason(volume.ToTarget()));
    }

    [Fact]
    public void BlankMountPointStrings_AreTreatedAsUnmounted()
    {
        var volumes = LsblkParser.Parse("""
            {"blockdevices":[{"name":"sdf","path":"/dev/sdf","type":"disk","size":16000000000,"fstype":null,"mountpoints":[null],
              "rm":true,"hotplug":true,"tran":"usb","vendor":"Acme","model":"Stick",
              "children":[{"name":"sdf1","path":"/dev/sdf1","type":"part","size":16000000000,"fstype":"exfat","label":"USB",
                "mountpoints":["", "   "],"ro":false}]}]}
            """);

        var volume = Assert.Single(volumes);
        Assert.False(volume.IsMounted);
        Assert.Null(volume.MountPoint);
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
    private static readonly UsbTargetInfo Listed = new()
    {
        RootPath = "E:\\",
        DriveLetter = "E",
        Label = "TECHBENCH",
        TotalBytes = 32_000_000_000,
        VolumeSerialNumber = "ABCD-1234"
    };

    [Theory]
    [InlineData("TECHBENCH", 31_900_000_000L, false)] // the file system is a little smaller than its partition
    [InlineData("techbench", 32_000_000_000L, false)]
    [InlineData("HOLIDAY", 32_000_000_000L, true)]
    [InlineData("TECHBENCH", 64_000_000_000L, true)]
    [InlineData("", 32_000_000_000L, true)]
    [InlineData(null, 0L, true)] // nothing there any more
    public void AnotherDriveAtTheSameLetter_IsRefused(string? label, long size, bool refused)
    {
        Assert.Equal(refused, UsbTargetSafety.GetChangedDriveReason(Listed, label, size, Listed.VolumeSerialNumber) is not null);
    }

    [Theory]
    [InlineData("ABCD1234", false)]   // same serial without hyphen
    [InlineData("abcd-1234", false)]  // same serial lowercased
    [InlineData("9999-8888", true)]   // identical label + size, different stick
    [InlineData(null, true)]          // serial lost after discovery
    public void IdenticalLookingDriveWithDifferentVolumeSerial_IsRefused(string? liveSerial, bool refused)
    {
        Assert.Equal(refused, UsbTargetSafety.GetChangedDriveReason(Listed, "TECHBENCH", 32_000_000_000L, liveSerial) is not null);
    }
}
