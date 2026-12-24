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
