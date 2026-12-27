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

    [Fact]
    public void SignedMetadataEnforcesPreviewSemVerAndChannelDiscipline()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var bytes = "preview-kit"u8.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var previewPolicy = new ReleasePolicy(
            "FDS", "preview", new string('b', 40), "linux-x64", "kit.tar.gz",
            new Version(1, 4, 0), 10, MinimumVersionLabel: "1.4.0-preview.2");

        var validPreview = new SignedReleaseManifest(
            "ForgerEMS", "FDS", "preview", previewPolicy.Revision, "linux-x64",
            "kit.tar.gz", "1.4.0-preview.10", 11, now.AddHours(-1), now.AddDays(1), digest);
        var validJson = JsonSerializer.SerializeToUtf8Bytes(validPreview);
        using var input = new MemoryStream(bytes);
        Assert.Equal(validPreview, SignedReleaseManifest.Verify(
            validJson, key.SignData(validJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        // Numeric prerelease ordering: preview.1 < preview.2.
        var downgraded = validPreview with { Version = "1.4.0-preview.1" };
        var downgradedJson = JsonSerializer.SerializeToUtf8Bytes(downgraded);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            downgradedJson, key.SignData(downgradedJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        // Preview channel rejects stable (non-prerelease) version; stable channel rejects prerelease version.
        var stableOnPreview = validPreview with { Version = "1.4.0" };
        var stableOnPreviewJson = JsonSerializer.SerializeToUtf8Bytes(stableOnPreview);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            stableOnPreviewJson, key.SignData(stableOnPreviewJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        var stablePolicy = previewPolicy with { Channel = "stable", MinimumVersionLabel = null };
        var previewOnStable = validPreview with { Channel = "stable" };
        var previewOnStableJson = JsonSerializer.SerializeToUtf8Bytes(previewOnStable);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            previewOnStableJson, key.SignData(previewOnStableJson, HashAlgorithmName.SHA256), key, stablePolicy, input, now));

        // v-prefixed versions and non-hex digests are refused.
        var prefixed = validPreview with { Version = "v1.4.0-preview.10" };
        var prefixedJson = JsonSerializer.SerializeToUtf8Bytes(prefixed);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            prefixedJson, key.SignData(prefixedJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        var badDigest = validPreview with { Sha256 = new string('z', 64) };
        var badDigestJson = JsonSerializer.SerializeToUtf8Bytes(badDigest);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            badDigestJson, key.SignData(badDigestJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        // Unmapped JSON properties are rejected even with a valid signature.
        var extraFieldJson = System.Text.Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(validPreview).TrimEnd('}') + ",\"extra\":true}");
        Assert.Throws<JsonException>(() => SignedReleaseManifest.Verify(
            extraFieldJson, key.SignData(extraFieldJson, HashAlgorithmName.SHA256), key, previewPolicy, input, now));

        // Non-seekable stream is rejected.
        using var unseekable = new UnseekableReadStream(bytes);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            validJson, key.SignData(validJson, HashAlgorithmName.SHA256), key, previewPolicy, unseekable, now));
    }

    [Fact]
    public void DuplicateVolumeIdentityCheckNormalizesSerialsAndAllowsDistinctPartitions()
    {
        var primary = new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo
        {
            RootPath = @"E:\",
            DeviceSerialNumber = "USB-PHYS-001",
            VolumeSerialNumber = "1234-ABCD"
        };
        var secondPartition = new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo
        {
            RootPath = @"F:\",
            DeviceSerialNumber = "USB-PHYS-001",
            VolumeSerialNumber = "5678-EF01"
        };
        var formattedClone = new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo
        {
            RootPath = @"G:\",
            DeviceSerialNumber = "USB-PHYS-002",
            VolumeSerialNumber = " 1234abcd "
        };

        Assert.Null(VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.GetDuplicateVolumeIdentityReason(
            primary, [primary, secondPartition]));
        Assert.NotNull(VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.GetDuplicateVolumeIdentityReason(
            primary, [primary, formattedClone]));
        Assert.NotNull(VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.GetDuplicateVolumeIdentityReason(
            new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo { RootPath = @"E:\", VolumeSerialNumber = "  " }, [primary]));
    }

    [Fact]
    public void ProfileAndStorageReportRejectLinksUnmappedFieldsAndLeaveNoTempArtifacts()
    {
        using var root = new TempFolder();
        var manifest = ToolkitManifest.Parse(
            """{"coreVersion":"1","builderCategories":[{"categoryId":"core"}],"items":[{"name":"Tool","dest":"Tools/tool.bin","category":"core","url":"https://example.com"}]}""");
        var profile = ToolkitProfile.Capture(manifest, ["core"], root.Path);

        // Collision with existing directory refuses write and leaves no .tmp artifacts.
        var dirTarget = Path.Combine(root.Path, "collision.json");
        Directory.CreateDirectory(dirTarget);
        Assert.Throws<IOException>(() => profile.Save(dirTarget));
        var report = VentoyToolkitSetup.Wpf.Models.StorageReport.Capture(new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo());
        Assert.Throws<IOException>(() => report.Export(dirTarget));
        Assert.Empty(Directory.GetFiles(root.Path));

        // Unmapped properties and duplicate verified destinations are rejected on read.
        var validPath = Path.Combine(root.Path, "profile.json");
        profile.Save(validPath);
        var tamperedPath = Path.Combine(root.Path, "tampered.json");
        File.WriteAllText(tamperedPath, File.ReadAllText(validPath).TrimEnd().TrimEnd('}') + ",\"extra\":1}");
        Assert.Throws<JsonException>(() => ToolkitProfile.Read(tamperedPath, manifest));

        var dupProfile = profile with { VerifiedDestinations = ["Tools/tool.bin", "tools/TOOL.BIN"] };
        var dupPath = Path.Combine(root.Path, "dup.json");
        dupProfile.Save(dupPath);
        Assert.Throws<InvalidDataException>(() => ToolkitProfile.Read(dupPath, manifest));

        if (!OperatingSystem.IsWindows())
        {
            var realTarget = Path.Combine(root.Path, "real.json");
            var linkTarget = Path.Combine(root.Path, "link.json");
            File.CreateSymbolicLink(linkTarget, realTarget);
            Assert.Throws<IOException>(() => profile.Save(linkTarget));
            Assert.Throws<IOException>(() => report.Export(linkTarget));
            Assert.Throws<InvalidDataException>(() => ToolkitProfile.Read(linkTarget, manifest));
            Assert.False(File.Exists(realTarget));
        }
    }

    [Fact]
    public async Task FileBenchmarkRejectsInvalidProfileAndBlockSizeWithoutWriting()
    {
        using var root = new TempFolder();
        var target = new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo
        {
            RootPath = root.Path,
            BusType = "USB",
            DriveType = "Removable",
            IsLikelyUsb = true,
            IsRemovableMedia = true,
            IsSelectable = true,
            TotalBytes = 1024L * 1024 * 1024,
            FreeBytes = 512L * 1024 * 1024
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            VentoyToolkitSetup.Wpf.Services.Intelligence.UsbFileBenchmarkEngine.RunAsync(
                target, null, default, VentoyToolkitSetup.Wpf.Services.Intelligence.FileBenchmarkProfile.Sequential, blockKiB: 128));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            VentoyToolkitSetup.Wpf.Services.Intelligence.UsbFileBenchmarkEngine.RunAsync(
                target, null, default, (VentoyToolkitSetup.Wpf.Services.Intelligence.FileBenchmarkProfile)99, blockKiB: 64));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var cancelledResult = await VentoyToolkitSetup.Wpf.Services.Intelligence.UsbFileBenchmarkEngine.RunAsync(
            target, null, cancelled.Token, VentoyToolkitSetup.Wpf.Services.Intelligence.FileBenchmarkProfile.Random, blockKiB: 64);
        Assert.False(cancelledResult.Succeeded);
        Assert.Empty(Directory.GetFiles(root.Path));
    }

    [Fact]
    public void ShippedNoticesReconcileAgainstPinnedNuGetInventories()
    {
        var repoRoot = FindRepoRoot();
        var auditDir = Path.Combine(repoRoot, "docs", "audits", "next-generation");

        AssertInventoryReconciled(
            Path.Combine(auditDir, "nuget-inventory-linux.json"),
            "ForgerEMS.Linux.csproj",
            Path.Combine(repoRoot, "src", "ForgerEMS.Linux", "packaging", "THIRD-PARTY-NOTICES.txt"),
            id => id.Equals("Avalonia.Angle.Windows.Natives", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.Win32", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.macOS", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.WebAssembly", StringComparison.Ordinal));

        AssertInventoryReconciled(
            Path.Combine(auditDir, "nuget-inventory.json"),
            "ForgerEMS.Wpf.csproj",
            Path.Combine(repoRoot, "providers", "sensors", "THIRD-PARTY-NOTICES.txt"),
            id => id.StartsWith("runtime.android-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.linux-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.maccatalyst-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.osx-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.native.", StringComparison.Ordinal));
    }

    private static void AssertInventoryReconciled(
        string inventoryPath,
        string projectName,
        string noticesPath,
        Func<string, bool> isNonTargetOsNative)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(inventoryPath));
        var notices = File.ReadAllText(noticesPath);
        var checkedCount = 0;

        foreach (var pkg in doc.RootElement.GetProperty("packages").EnumerateArray())
        {
            var inProject = pkg.GetProperty("projects").EnumerateArray()
                .Any(p => string.Equals(p.GetProperty("project").GetString(), projectName, StringComparison.Ordinal));
            if (!inProject) continue;

            var id = pkg.GetProperty("id").GetString()!;
            var version = pkg.GetProperty("version").GetString()!;
            if (isNonTargetOsNative(id)) continue;

            checkedCount++;
            Assert.Contains(id, notices, StringComparison.Ordinal);
            Assert.Contains(version, notices, StringComparison.Ordinal);
        }

        Assert.True(checkedCount > 0, $"Expected at least one runtime package in {inventoryPath}.");
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "VERSION")) &&
                Directory.Exists(Path.Combine(current.FullName, "docs", "audits", "next-generation")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ForgerEMS repository root.");
    }

    private sealed class UnseekableReadStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

