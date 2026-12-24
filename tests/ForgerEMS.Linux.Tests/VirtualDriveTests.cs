using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using VentoyToolkitSetup.Wpf.Services.Intelligence;

namespace ForgerEMS.Linux.Tests;

/// <summary>Runs only against the virtual removable disk that tools/ci/test-virtual-usb.sh creates.</summary>
internal sealed class VirtualDriveFactAttribute : FactAttribute
{
    public VirtualDriveFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FORGEREMS_VIRTUAL_DRIVE")))
        {
            Skip = "Needs a virtual removable drive (tools/ci/test-virtual-usb.sh).";
        }
    }
}

public class VirtualDriveTests
{
    private static string Mount => Environment.GetEnvironmentVariable("FORGEREMS_VIRTUAL_DRIVE")!;

    private static bool Counterfeit =>
        Environment.GetEnvironmentVariable("FORGEREMS_VIRTUAL_DRIVE_KIND") == "counterfeit";

    private static async Task<LinuxVolume> FindDriveAsync()
    {
        var scan = await new DriveService(new ProcessRunner()).ScanAsync();
        Assert.Null(scan.Error);
        Assert.DoesNotContain(scan.Volumes, v => v.MountPoint == "/");
        return Assert.Single(scan.Volumes, v => v.MountPoint == Mount);
    }

    [VirtualDriveFact]
    public async Task TheApp_ListsTheDrive_AndConsidersItSafeToTest()
    {
        var volume = await FindDriveAsync();
        var target = volume.ToTarget();

        Assert.True(volume.IsRemovable);
        Assert.Null(UsbTargetSafety.GetExecutionBlockReason(target));
        Assert.True(
            DriveValidationTargetSafety.IsSafeToStart(target, new DriveValidationOptions(), out var reason), reason);
    }

    [VirtualDriveFact]
    public async Task TheSpeedCheck_Completes_AndRemovesItsFile()
    {
        if (Counterfeit)
        {
            return; // the speed check says nothing about capacity
        }

        var target = (await FindDriveAsync()).ToTarget();
        var before = Directory.EnumerateFileSystemEntries(Mount).Count();

        var result = await UsbFileBenchmarkEngine.RunAsync(target, null, CancellationToken.None);

        Assert.True(result.Succeeded, result.EndKind.ToString());
        Assert.True(result.WriteSpeedMBps > 0 && result.ReadSpeedMBps > 0);
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(Mount).Count());
    }

    [VirtualDriveFact]
    public async Task TheFullCapacityTest_PassesAnHonestDrive_AndFailsAFakeOne()
    {
        var target = (await FindDriveAsync()).ToTarget();

        var result = await new DriveValidationService().RunAsync(
            target, new DriveValidationOptions { Mode = DriveValidationMode.FullFreeSpaceValidation });

        var report = $"{result.Status}: {result.Summary} | {result.Detail}";
        Console.WriteLine(report);
        if (Counterfeit)
        {
            Assert.Equal(DriveValidationStatus.Failed, result.Status);
        }
        else
        {
            Assert.True(
                result.Status is DriveValidationStatus.Passed or DriveValidationStatus.PassedWithWarnings, report);
            Assert.True(result.Evidence.ReadsBypassedCache);
            Assert.Equal(result.Evidence.SamplesPlanned, result.Evidence.SamplesVerified);
        }
    }
}

/// <summary>Runs only when FORGEREMS_SMALL_VOLUME names a small scratch file system (a few dozen MB).</summary>
internal sealed class SmallVolumeFactAttribute : FactAttribute
{
    public SmallVolumeFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FORGEREMS_SMALL_VOLUME")))
        {
            Skip = "Needs a small scratch volume (tools/ci/test-virtual-usb.sh).";
        }
    }
}

/// <summary>A drive with less room than expected is not a bad drive.</summary>
public class SmallVolumeTests
{
    private static string Root => Environment.GetEnvironmentVariable("FORGEREMS_SMALL_VOLUME")!;

    // As if the drive was listed before something else filled it.
    private static UsbTargetInfo StaleTarget() => new()
    {
        RootPath = Root,
        Label = "SMALL",
        FileSystem = "vfat",
        TotalBytes = 32_000_000_000,
        FreeBytes = 4L * 1024 * 1024 * 1024,
        IsLikelyUsb = true,
        IsRemovableMedia = true
    };

    private static void AssertNotCalledBad(DriveValidationResult result)
    {
        Assert.True(
            result.Status is DriveValidationStatus.Passed or DriveValidationStatus.PassedWithWarnings,
            $"{result.Status}: {result.Summary} | {result.Detail}");
        Assert.False(Directory.Exists(Path.Combine(Root, DriveValidationTargetSafety.TempFolderName)) &&
                     Directory.EnumerateFiles(Path.Combine(Root, DriveValidationTargetSafety.TempFolderName)).Any());
    }

    [SmallVolumeFact]
    public async Task TheFullTest_PlansForTheRoomThatIsReallyThere()
    {
        var result = await new DriveValidationService().RunAsync(
            StaleTarget(), new DriveValidationOptions { Mode = DriveValidationMode.FullFreeSpaceValidation });

        AssertNotCalledBad(result);
        Assert.Equal(result.Evidence.SamplesPlanned, result.Evidence.SamplesVerified);
    }

    [SmallVolumeFact]
    public async Task RunningOutOfSpaceMidway_ChecksWhatWasWritten_AndSaysSo()
    {
        var filler = Path.Combine(Root, "someone-elses-file.bin");
        try
        {
            var result = await new DriveValidationService().RunAsync(
                StaleTarget(),
                new DriveValidationOptions { Mode = DriveValidationMode.FullFreeSpaceValidation },
                onProgress: progress =>
                {
                    if (progress.Phase == DriveValidationPhase.WritingSample && progress.SampleIndex == 4 && !File.Exists(filler))
                    {
                        File.WriteAllBytes(filler, new byte[(int)(new DriveInfo(Root).AvailableFreeSpace - 1024 * 1024)]);
                    }
                });

            AssertNotCalledBad(result);
            Assert.Equal(DriveValidationStatus.PassedWithWarnings, result.Status);
            Assert.Contains("ran out of space", result.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.InRange(result.Evidence.SamplesVerified, 1, result.Evidence.SamplesPlanned - 1);
        }
        finally
        {
            File.Delete(filler);
        }
    }
}
