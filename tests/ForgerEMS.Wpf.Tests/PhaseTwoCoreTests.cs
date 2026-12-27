using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Services;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.Intelligence;
using VentoyToolkitSetup.Wpf.ViewModels;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

public sealed class PhaseTwoCoreTests
{
    [Fact]
    public void SignedMetadataEnforcesStableAndPreviewSemVerChannels()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var payload = "windows-package"u8.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(payload));

        var previewPolicy = new ReleasePolicy(
            "FDS", "preview", new string('c', 40), "win-x64", "ForgerEMS.zip",
            new Version(1, 4, 0), 3, MinimumVersionLabel: "1.4.0-preview.2");
        var manifest = new SignedReleaseManifest(
            "ForgerEMS", "FDS", "preview", previewPolicy.Revision, "win-x64",
            "ForgerEMS.zip", "1.4.0-preview.10", 4, now.AddHours(-1), now.AddDays(2), digest);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest);
        using var stream = new MemoryStream(payload);

        Assert.Equal(manifest, SignedReleaseManifest.Verify(
            json, key.SignData(json, HashAlgorithmName.SHA256), key, previewPolicy, stream, now));

        // Stable channel must refuse prerelease versions.
        var stablePolicy = previewPolicy with { Channel = "stable", MinimumVersionLabel = null };
        var previewOnStable = manifest with { Channel = "stable" };
        var previewOnStableJson = JsonSerializer.SerializeToUtf8Bytes(previewOnStable);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            previewOnStableJson, key.SignData(previewOnStableJson, HashAlgorithmName.SHA256), key, stablePolicy, stream, now));

        // Preview channel must refuse downgrades (preview.1 < preview.2).
        var downgraded = manifest with { Version = "1.4.0-preview.1" };
        var downgradedJson = JsonSerializer.SerializeToUtf8Bytes(downgraded);
        Assert.Throws<InvalidDataException>(() => SignedReleaseManifest.Verify(
            downgradedJson, key.SignData(downgradedJson, HashAlgorithmName.SHA256), key, previewPolicy, stream, now));
    }

    [Fact]
    public void DuplicateVolumeIdentityNormalizesFormattingAndAllowsSiblingPartitions()
    {
        var primary = new UsbTargetInfo
        {
            RootPath = @"E:\",
            DeviceSerialNumber = "SAMSUNG-SN-1",
            VolumeSerialNumber = "ABCD-1234"
        };
        var siblingPartition = new UsbTargetInfo
        {
            RootPath = @"F:\",
            DeviceSerialNumber = "SAMSUNG-SN-1",
            VolumeSerialNumber = "EF56-7890"
        };
        var clonedVolume = new UsbTargetInfo
        {
            RootPath = @"G:\",
            DeviceSerialNumber = "CLONE-SN-2",
            VolumeSerialNumber = "abcd1234"
        };

        Assert.Null(UsbTargetSafety.GetDuplicateVolumeIdentityReason(primary, [primary, siblingPartition]));
        Assert.NotNull(UsbTargetSafety.GetDuplicateVolumeIdentityReason(primary, [primary, clonedVolume]));
        Assert.NotNull(UsbTargetSafety.GetDuplicateVolumeIdentityReason(
            new UsbTargetInfo { RootPath = @"E:\", VolumeSerialNumber = string.Empty }, [primary]));
    }

    [Fact]
    public void StorageReportAndToolkitProfileUseAtomicNonOverwritingWrites()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ForgerEMS-Phase2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var report = StorageReport.Capture(new UsbTargetInfo { DeviceSerialNumber = "TOP-SECRET-SN" });
            var reportPath = Path.Combine(tempDir, "storage-report.json");
            report.Export(reportPath);
            Assert.DoesNotContain("TOP-SECRET-SN", File.ReadAllText(reportPath), StringComparison.Ordinal);
            Assert.Throws<IOException>(() => report.Export(reportPath));

            var manifest = ToolkitManifest.Parse(
                """{"coreVersion":"1","builderCategories":[{"categoryId":"core"}],"items":[{"name":"Tool","dest":"Tools/tool.bin","category":"core","url":"https://example.com"}]}""");
            var profile = ToolkitProfile.Capture(manifest, ["core"], tempDir);
            var profilePath = Path.Combine(tempDir, "toolkit-profile.json");
            profile.Save(profilePath);
            Assert.Equal("core", Assert.Single(ToolkitProfile.Read(profilePath, manifest).Categories));
            Assert.Throws<IOException>(() => profile.Save(profilePath));

            var collidingDir = Path.Combine(tempDir, "dir-collision.json");
            Directory.CreateDirectory(collidingDir);
            Assert.Throws<IOException>(() => report.Export(collidingDir));
            Assert.Throws<IOException>(() => profile.Save(collidingDir));
            Assert.DoesNotContain(Directory.GetFiles(tempDir), f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task FileBenchmarkValidatesProfileAndBlockSizeOnWindows()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ForgerEMS-Bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var target = new UsbTargetInfo
            {
                RootPath = tempDir,
                BusType = "USB",
                DriveType = "Removable",
                IsLikelyUsb = true,
                IsRemovableMedia = true,
                IsSelectable = true,
                TotalBytes = 1024L * 1024 * 1024,
                FreeBytes = 512L * 1024 * 1024
            };

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                UsbFileBenchmarkEngine.RunAsync(target, null, default, FileBenchmarkProfile.Sequential, blockKiB: 32));

            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();
            var result = await UsbFileBenchmarkEngine.RunAsync(target, null, cts.Token, FileBenchmarkProfile.Random, blockKiB: 64);
            Assert.False(result.Succeeded);
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FullRebuildSelectedDetailsExplainsEmptyStateAndShowsConnectionWithIdentity()
    {
        var fake = new FullRebuildViewModelTests.Fake();
        var model = new FullRebuildViewModel(fake, @"E:\", "STICK") { IsEraseMode = true };

        Assert.Contains("No removable USB drives listed", model.SelectedDetails, StringComparison.Ordinal);

        model.RefreshDisksCommand.Execute(null);
        Assert.Contains("No drive selected", model.SelectedDetails, StringComparison.Ordinal);

        model.SelectedDisk = model.Disks[0];
        Assert.Contains("Connection: USB", model.SelectedDetails, StringComparison.Ordinal);
        Assert.Contains("Serial number: AAA", model.SelectedDetails, StringComparison.Ordinal);
    }

    [Fact]
    public void ShippedNoticesCoverAllRuntimePackagesInPinnedInventories()
    {
        var repoRoot = FindRepoRoot();
        var auditDir = Path.Combine(repoRoot, "docs", "audits", "next-generation");

        AssertReconciled(
            Path.Combine(auditDir, "nuget-inventory.json"),
            "ForgerEMS.Wpf.csproj",
            Path.Combine(repoRoot, "providers", "sensors", "THIRD-PARTY-NOTICES.txt"),
            id => id.StartsWith("runtime.android-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.linux-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.maccatalyst-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.osx-", StringComparison.Ordinal) ||
                  id.StartsWith("runtime.native.", StringComparison.Ordinal));

        AssertReconciled(
            Path.Combine(auditDir, "nuget-inventory-linux.json"),
            "ForgerEMS.Linux.csproj",
            Path.Combine(repoRoot, "src", "ForgerEMS.Linux", "packaging", "THIRD-PARTY-NOTICES.txt"),
            id => id.Equals("Avalonia.Angle.Windows.Natives", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.Win32", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.macOS", StringComparison.Ordinal) ||
                  id.EndsWith(".NativeAssets.WebAssembly", StringComparison.Ordinal));
    }

    private static void AssertReconciled(
        string inventoryPath,
        string projectName,
        string noticesPath,
        Func<string, bool> isExcluded)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(inventoryPath));
        var notices = File.ReadAllText(noticesPath);
        var count = 0;

        foreach (var pkg in doc.RootElement.GetProperty("packages").EnumerateArray())
        {
            var inProject = pkg.GetProperty("projects").EnumerateArray()
                .Any(p => string.Equals(p.GetProperty("project").GetString(), projectName, StringComparison.Ordinal));
            if (!inProject) continue;

            var id = pkg.GetProperty("id").GetString()!;
            var version = pkg.GetProperty("version").GetString()!;
            if (isExcluded(id)) continue;

            count++;
            Assert.Contains(id, notices, StringComparison.Ordinal);
            Assert.Contains(version, notices, StringComparison.Ordinal);
        }

        Assert.True(count > 0, $"Expected runtime packages in {inventoryPath}.");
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
}
