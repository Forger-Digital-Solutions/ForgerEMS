using System.Security.Cryptography;
using System.Text.Json;
using ForgerEMS.Core.Services;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;
using ForgerEMS.Linux.Platform;

namespace ForgerEMS.Linux.Tests;

public sealed class PhaseTwoTests
{
    [Fact]
    public void FailedVerificationSaveDoesNotPoisonMemory()
    {
        using var root = new TempFolder();
        var path = Path.Combine(root.Path,"cache.json");
        Directory.CreateDirectory(path);
        var store = new VerificationStore(path);
        var record = new VerificationRecord("test",1,DateTime.UtcNow,DateTimeOffset.UtcNow);
        Assert.True(Record.Exception(() => store.Save(root.Path,"file",record)) is IOException or UnauthorizedAccessException);
        Assert.Null(store.Find(root.Path,"file"));
        Assert.Empty(Directory.GetFiles(root.Path));
    }

    [Fact]
    public void HealthExportRedactsSerialAndPreservesExistingReport()
    {
        using var root = new TempFolder();
        var target = new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo { DeviceSerialNumber = "private-serial" };
        var report = VentoyToolkitSetup.Wpf.Models.StorageReport.Capture(target);
        var path = Path.Combine(root.Path, "report.json");
        report.Export(path);
        Assert.DoesNotContain("private-serial",File.ReadAllText(path));
        Assert.Equal("NOT TESTED", report.Fields["Whole device capacity"].State);
        Assert.Equal("UNAVAILABLE", report.Fields["SMART"].State);
        Assert.Throws<IOException>(() => report.Export(path));
    }

    [Fact]
    public void ProfileRestoresOnlyKnownCategoriesAndRefusesCatalogDrift()
    {
        using var root = new TempFolder();
        var manifest = ToolkitManifest.Parse("""{"coreVersion":"1","builderCategories":[{"categoryId":"core"}]}""");
        var profile = ToolkitProfile.Capture(manifest, ["core"], root.Path);
        var path = Path.Combine(root.Path, "profile.json");
        profile.Save(path);
        Assert.Equal("core", Assert.Single(ToolkitProfile.Read(path,manifest).Categories));
        Assert.Throws<IOException>(() => profile.Save(path));
        Assert.Throws<InvalidDataException>(() => ToolkitProfile.Read(path,ToolkitManifest.Parse("{}")));
        Assert.Empty(profile.VerifiedDestinations);
    }

    [Fact]
    public void OnlyUniqueWritableVolumeCanProceed()
    {
        var disk = new LinuxVolume("/dev/sdb1","sdb","sdb1","KIT","exfat","1234-AAAA",
            32000000000, 30000000000, "/media/kit","usb","vendor","flash", true,false,false,false,"SN");
        var second = disk with { DevicePath = "/dev/sdc1", DiskName = "sdc", MountPoint = "/media/other" };
        Assert.Equal(disk, new DriveScan([disk, second with { Uuid = "4321" }], null).ResolveForWrite(disk));
        Assert.Null(new DriveScan([disk, second], null).ResolveForWrite(disk));
        Assert.Null(new DriveScan([disk, disk], null).ResolveForWrite(disk));
        Assert.Null(new DriveScan([], null).ResolveForWrite(disk));
        foreach (var changed in new[] { disk with { Serial = "" }, disk with { Uuid = "" },
            disk with { IsReadOnly = true }, disk with { DevicePath = "/dev/sdc1" },
            disk with { MountPoint = "/mnt/other" }, disk with { Model = "other" } })
            Assert.Null(new DriveScan([changed], null).ResolveForWrite(disk));
    }

    [Fact]
    public void SignedMetadataRejectsTamperingReplayAndWrongIdentity()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var policy = new ReleasePolicy("FDS", "stable", new string('a',40), "win-x64", "kit.zip", new Version(1,4,0), 4);
        var bytes = "kit"u8.ToArray();
        var release = new SignedReleaseManifest("ForgerEMS","FDS","stable",policy.Revision,"win-x64",
            "kit.zip","1.4.1",5,now.AddDays(-1),now.AddDays(2),Convert.ToHexString(SHA256.HashData(bytes)));
        var json = JsonSerializer.SerializeToUtf8Bytes(release);
        var signature = key.SignData(json, HashAlgorithmName.SHA256);
        using var input = new MemoryStream(bytes);
        Assert.Equal(release,SignedReleaseManifest.Verify(json,signature,key,policy,input,now));
        foreach (var wrong in new[] {policy with { Channel="preview" },policy with { Publisher="other" },
            policy with { LastSequence=5 },policy with { MinimumVersion=new Version(2,0) },
            policy with { Revision=new string('b',40) },policy with { Runtime="arm64" }})
            Assert.Throws<InvalidDataException>(()=>SignedReleaseManifest.Verify(json,signature,key,wrong,input,now));
        Assert.Throws<InvalidDataException>(()=>SignedReleaseManifest.Verify(json,signature,other,policy,input,now));
        Assert.Throws<InvalidDataException>(()=>SignedReleaseManifest.Verify(json,signature,key,policy,input,release.Expires));
        bytes[0]++;
        Assert.Throws<InvalidDataException>(()=>SignedReleaseManifest.Verify(json,signature,key,policy,input,now));
        json[0]++;
        Assert.Throws<InvalidDataException>(()=>SignedReleaseManifest.Verify(json,signature,key,policy,input,now));
    }

    [Fact]
    public void RandomPortablePathCollisionsAreRejected()
    {
        var random = new Random(42);
        for (int i=0;i<100;i++)
        {
            var prefix = "kit" + random.Next();
            var path = prefix + "/caf\u00e9";
            foreach (var other in new[] {prefix.ToUpperInvariant()+"\\cafe\u0301",path+"/readme",path})
            {
                var items = new[] {path, other}.Select(dest=>new {name="kit",dest,url="https://example.com"});
                Assert.Throws<InvalidDataException>(()=>ToolkitManifest.Parse(JsonSerializer.Serialize(new {items})));
            }
        }
        Assert.Throws<JsonException>(()=>ToolkitManifest.Parse("""{"items":[],"items":[]}"""));
    }

    [Fact]
    public void LedgerRenameFailurePreservesOtherFilesAndCleansStaging()
    {
        using var root = new TempFolder();
        var path = Path.Combine(root.Path,OwnedFileLedger.RelativePath);
        Directory.CreateDirectory(path);
        File.WriteAllText(path+".tmp","mine");
        Assert.True(Record.Exception(() => OwnedFileLedger.Load(root.Path).Save()) is IOException or UnauthorizedAccessException);
        Assert.Equal("mine",File.ReadAllText(path+".tmp"));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }
}
