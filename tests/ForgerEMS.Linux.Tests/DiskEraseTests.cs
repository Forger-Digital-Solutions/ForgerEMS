using ForgerEMS.Core.Rebuild;

namespace ForgerEMS.Linux.Tests;

/// <summary>Which disks "erase and rebuild" may touch.</summary>
public sealed class DiskEraseTests
{
    private static UsbDisk Disk(int number = 2, string id = "USB-AAA", string serial = "AAA", long size = 32_000_000_000,
        string bus = "USB", bool system = false, bool boot = false, bool readOnly = false, params string[] letters) =>
        new(number, id, serial, "Acme Stick", size, bus, system, boot, readOnly,
            letters.Select(l => new UsbVolume(l, "STICK", "exFAT", size)).ToList());

    private static string? Reason(UsbDisk disk, long required = 0, string application = @"C:\Program Files\ForgerEMS",
        params UsbDisk[] others) =>
        DiskErase.GetBlockReason(disk, others.Append(disk).ToList(), "C:", application, required);

    [Fact]
    public void VentoyDataIsNotPermissionToEraseOrWriteEfi()
    {
        var disk = Disk() with { ProtectedLayout = true, VentoyDataLetter = "E",
            Volumes = new[] { new UsbVolume("E", "Ventoy", "exFAT", 2000000000),
                new UsbVolume("F", "VTOYEFI", "FAT", 32000000) } };
        var all = new[] { disk };
        Assert.NotNull(Reason(disk));
        Assert.True(DiskErase.IsConfirmedVolume(disk, all, "E", "C:", null));
        Assert.False(DiskErase.IsConfirmedVolume(disk, all, "F", "C:", null));
        Assert.False(DiskErase.IsConfirmedVolume(disk, new[] { disk with { VentoyDataLetter = "" } }, "E", "C:", null));
        Assert.False(DiskErase.IsConfirmedVolume(disk, new[] { disk with { IsReadOnly = true } }, "E", "C:", null));
    }

    [Fact]
    public void ProtectedLayoutsAreNeverEraseTargets_WhileNonSystemUsbLettersAreAllowed()
    {
        Assert.NotNull(Reason(Disk() with { ProtectedLayout = true }));
        Assert.Null(Reason(Disk(letters: "K")));
        Assert.Null(Reason(Disk(letters: "Z")));
    }

    [Fact]
    public void AnOrdinaryUsbStick_IsAllowed() => Assert.Null(Reason(Disk(letters: "E")));

    [Fact]
    public void AnUnformattedStick_IsAllowed_SoAnInterruptedEraseCanBeRepeated() => Assert.Null(Reason(Disk()));

    public static TheoryData<string, UsbDisk> Protected => new()
    {
        { "starts or runs from", Disk(system: true) },
        { "starts or runs from", Disk(boot: true) },
        { "Only USB", Disk(bus: "SATA") },
        { "Only USB", Disk(bus: "NVMe") },
        { "Only USB", Disk(bus: "File Backed Virtual") },
        { "Windows runs from", Disk(letters: "C") },
        { "write-protected", Disk(readOnly: true) },
        { "smaller than 1 GB", Disk(size: 500_000_000) }
    };

    [Theory]
    [MemberData(nameof(Protected))]
    public void ProtectedDisks_AreRefused(string expected, UsbDisk disk) => Assert.Contains(expected, Reason(disk));

    [Fact]
    public void TheDiskForgerEmsRunsFrom_IsRefused() =>
        Assert.Contains("running from this disk", Reason(Disk(letters: "E"), application: @"E:\ForgerEMS"));

    [Fact]
    public void ADiskTooSmallForTheToolkit_IsRefused() =>
        Assert.Contains("too small", Reason(Disk(size: 8_000_000_000), required: 12_000_000_000));

    [Fact]
    public void TwoIdenticalLookingDrives_AreToldApartByIdentity_OrRefused()
    {
        var chosen = Disk(2, "USB-AAA", "AAA");
        Assert.Null(Reason(chosen, others: Disk(3, "USB-BBB", "BBB")));
        Assert.Contains("same identity", Reason(chosen, others: Disk(3, "USB-AAA", "AAA")));
        Assert.Contains("no identity", Reason(Disk(2, "", ""), others: Disk(3, "", "")));
        Assert.Contains("no identity", Reason(Disk(2, "", "")));
        Assert.Contains("offline", Reason(chosen with { IsOffline = true }));
        Assert.False(DiskErase.IsSameDisk(chosen, chosen with { Model = "Replacement" }));
    }

    [Fact]
    public void TheTypedPhrase_MustNameThisDisk()
    {
        var disk = Disk(2);
        Assert.True(DiskErase.IsConfirmed(disk, " ERASE DISK 2 "));
        foreach (var typed in new[] { "erase disk 2", "ERASE DISK 3", "ERASE", "", null })
        {
            Assert.False(DiskErase.IsConfirmed(disk, typed));
        }
    }

    [Fact]
    public void ASwappedDisk_IsNotTheSameDisk()
    {
        var confirmed = Disk(2, "USB-AAA", "AAA");
        Assert.True(DiskErase.IsSameDisk(confirmed, Disk(2, "USB-AAA", "AAA", letters: "F")));
        Assert.False(DiskErase.IsSameDisk(confirmed, Disk(2, "USB-BBB", "BBB")));
        Assert.False(DiskErase.IsSameDisk(confirmed, Disk(2, "USB-AAA", "AAA", size: 64_000_000_000)));
        Assert.False(DiskErase.IsSameDisk(confirmed, Disk(3, "USB-AAA", "AAA")));
    }

    [Fact]
    public void TheScriptsListing_IsRead()
    {
        var disk = DiskErase.Parse("""
            [{"number":2,"uniqueId":"USB-AAA","serialNumber":" AAA ","model":"Acme","sizeBytes":32000000000,
              "busType":"USB","isSystem":false,"isBoot":false,"isReadOnly":false,
              "volumes":[{"letter":"E","label":"Ventoy","fileSystem":"exFAT","sizeBytes":31000000000},
                         {"letter":"","label":"VTOYEFI","fileSystem":"FAT","sizeBytes":33554432}]}]
            """).Single();

        Assert.Equal("AAA", disk.SerialNumber);
        Assert.Equal(new[] { "E", "" }, disk.Volumes.Select(v => v.Letter));
    }
}
