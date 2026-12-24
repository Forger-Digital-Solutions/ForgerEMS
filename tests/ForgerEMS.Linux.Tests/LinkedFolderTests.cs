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
