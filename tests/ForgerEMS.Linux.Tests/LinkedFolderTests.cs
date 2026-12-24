using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;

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
