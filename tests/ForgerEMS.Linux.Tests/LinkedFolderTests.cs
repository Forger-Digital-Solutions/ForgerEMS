using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using VentoyToolkitSetup.Wpf.Services.Intelligence;

namespace ForgerEMS.Linux.Tests;

/// <summary>A link on the drive must not send the drive check's writes and clean-up elsewhere.</summary>
public sealed class LinkedFolderTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-link-").FullName;

    public void Dispose() => Directory.Delete(_work, recursive: true);

    [Fact]
    public async Task TheDriveCheck_RefusesATemporaryFolderThatIsALink()
    {
        var drive = Directory.CreateDirectory(Path.Combine(_work, "drive")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_work, "elsewhere")).FullName;
        var theirs = Path.Combine(elsewhere, "sample-keep.bin");
        File.WriteAllText(theirs, "not ForgerEMS's");
        Directory.CreateSymbolicLink(Path.Combine(drive, DriveValidationTargetSafety.TempFolderName), elsewhere);

        var result = await new DriveValidationService().RunAsync(
            new UsbTargetInfo
            {
                RootPath = drive,
                FileSystem = "ext4",
                TotalBytes = 32_000_000_000,
                FreeBytes = 8_000_000_000,
                IsLikelyUsb = true,
                IsRemovableMedia = true
            },
            new DriveValidationOptions { Mode = DriveValidationMode.QuickSafeCheck });

        Assert.Equal(DriveValidationStatus.UnsafeTargetBlocked, result.Status);
        Assert.Equal("not ForgerEMS's", File.ReadAllText(theirs));
        Assert.Single(Directory.GetFileSystemEntries(elsewhere));
    }

    [Fact]
    public async Task SymlinkedDriveRoot_IsRefusedByValidatorBenchmarkAndToolkitPaths()
    {
        var realDir = Directory.CreateDirectory(Path.Combine(_work, "real")).FullName;
        var linkedRoot = Path.Combine(_work, "linked-root");
        Directory.CreateSymbolicLink(linkedRoot, realDir);

        Assert.False(ToolkitPaths.TryResolve(linkedRoot, "Drivers/README.txt", out _, out var pathError));
        Assert.Contains("symbolic link", pathError, StringComparison.OrdinalIgnoreCase);

        var target = new UsbTargetInfo
        {
            RootPath = linkedRoot,
            FileSystem = "ext4",
            TotalBytes = 32_000_000_000,
            FreeBytes = 8_000_000_000,
            IsLikelyUsb = true,
            IsRemovableMedia = true
        };

        var validation = await new DriveValidationService().RunAsync(
            target, new DriveValidationOptions { Mode = DriveValidationMode.QuickSafeCheck });
        Assert.Equal(DriveValidationStatus.UnsafeTargetBlocked, validation.Status);

        var benchmark = await UsbFileBenchmarkEngine.RunAsync(target, null);
        Assert.False(benchmark.Succeeded);
        Assert.Equal(UsbNativeBenchmarkEndKind.ValidationBlocked, benchmark.EndKind);
        Assert.Empty(Directory.GetFileSystemEntries(realDir));
    }

    [Fact]
    public void DriverHubShortcut_NeverWritesThroughDanglingFallbackSymlink()
    {
        var drive = Directory.CreateDirectory(Path.Combine(_work, "usb")).FullName;
        var outsideFile = Path.Combine(_work, "outside-secret.url");
        var driversDir = Directory.CreateDirectory(Path.Combine(drive, "Drivers", "Network")).FullName;
        File.WriteAllText(Path.Combine(driversDir, "Vendor.url"), "User custom shortcut");
        File.CreateSymbolicLink(Path.Combine(driversDir, "Vendor (2).url"), outsideFile);

        var entry = new DriverHubEntry
        {
            Id = "vendor-net",
            Name = "Vendor Network",
            OfficialPageUrl = "https://example.org/drivers",
            UsbShortcutRelativePath = @"Drivers\Network\Vendor.url"
        };

        var result = DriverHubUsbShortcutService.CreateShortcut(drive, entry);

        Assert.True(result.Succeeded);
        Assert.EndsWith("Vendor (3).url", result.FullPath, StringComparison.Ordinal);
        Assert.False(File.Exists(outsideFile));
    }
}

/// <summary>Pulling the stick mid-check must be reported as that, not as a bad drive.</summary>
public sealed class DisconnectedDriveTests
{
    [Theory]
    [InlineData(DriveValidationPhase.WritingSample)]
    [InlineData(DriveValidationPhase.ReadingSample)]
    public async Task ADisconnect_IsReportedAsADisconnect(DriveValidationPhase during)
    {
        var drive = Directory.CreateTempSubdirectory("forgerems-unplug-").FullName;
        try
        {
            var result = await new DriveValidationService().RunAsync(
                new UsbTargetInfo
                {
                    RootPath = drive,
                    FileSystem = "exfat",
                    TotalBytes = 32_000_000_000,
                    FreeBytes = 8_000_000_000,
                    IsLikelyUsb = true,
                    IsRemovableMedia = true
                },
                new DriveValidationOptions { Mode = DriveValidationMode.QuickSafeCheck },
                onProgress: progress =>
                {
                    if (progress.Phase == during && progress.SampleIndex == 2 && Directory.Exists(drive))
                    {
                        Directory.Delete(drive, recursive: true);
                    }
                });

            Assert.Equal(DriveValidationStatus.Failed, result.Status);
            Assert.Contains("disconnected", result.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(drive), "the check must not recreate a folder where the drive was");
        }
        finally
        {
            if (Directory.Exists(drive)) Directory.Delete(drive, recursive: true);
        }
    }
}
