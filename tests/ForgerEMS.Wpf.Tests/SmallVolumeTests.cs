using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

/// <summary>Runs only when FORGEREMS_SMALL_VOLUME names a small scratch volume, as CI creates one.</summary>
internal sealed class SmallVolumeFactAttribute : FactAttribute
{
    public SmallVolumeFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FORGEREMS_SMALL_VOLUME")))
        {
            Skip = "Needs a small scratch volume (tools/ci/Test-SmallVolume.ps1).";
        }
    }
}

/// <summary>
/// The full test fills a drive, so Windows' own disk-full error must read as "less room than
/// expected", never as a failing drive.
/// </summary>
public sealed class SmallVolumeTests
{
    private static string Root => Environment.GetEnvironmentVariable("FORGEREMS_SMALL_VOLUME")!;

    // As if the drive was listed before something else filled it.
    private static UsbTargetInfo StaleTarget() => new()
    {
        DriveLetter = Root[..2],
        RootPath = Root,
        Label = "SMALL",
        FileSystem = "FAT32",
        TotalBytes = 32_000_000_000,
        FreeBytes = 4L * 1024 * 1024 * 1024,
        IsLikelyUsb = true,
        IsRemovableMedia = true,
        IsSelectable = true
    };

    private static void AssertNotCalledBad(DriveValidationResult result)
    {
        Assert.True(
            result.Status is DriveValidationStatus.Passed or DriveValidationStatus.PassedWithWarnings,
            $"{result.Status}: {result.Summary} | {result.Detail}");
        var temp = Path.Combine(Root, DriveValidationTargetSafety.TempFolderName);
        Assert.False(Directory.Exists(temp) && Directory.EnumerateFiles(temp).Any());
    }

    [SmallVolumeFact]
    public async Task TheFullTest_PlansForTheRoomThatIsReallyThere()
    {
        var result = await new DriveValidationService().RunAsync(
            StaleTarget(), new DriveValidationOptions { Mode = DriveValidationMode.FullFreeSpaceValidation });

        AssertNotCalledBad(result);
        Assert.Equal(result.Evidence.SamplesPlanned, result.Evidence.SamplesVerified);
        Assert.True(result.Evidence.ReadsBypassedCache);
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
