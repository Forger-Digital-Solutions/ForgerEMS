using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

/// <summary>
/// The tidy-up runs after Setup USB and Update Toolkit on the user's drive. Published previews
/// moved every file in _logs and _reports and deleted all but the newest twelve.
/// </summary>
public sealed class UsbDriveTidyUpSafetyTests : IDisposable
{
    private readonly string _drive = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "forgerems-tidy-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_drive, recursive: true);

    private string At(string relative) => Path.Combine(_drive, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Put(string relative, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
        File.WriteAllText(At(relative), text);
    }

    private void AssertHolds(string relative, string text)
    {
        Assert.True(File.Exists(At(relative)), relative + " is gone");
        Assert.Equal(text, File.ReadAllText(At(relative)));
    }

    [Theory]
    [InlineData("_logs")]
    [InlineData("_reports")]
    [InlineData("_forgerems/logs")] // where the previews moved people's files
    [InlineData("_forgerems/reports")]
    public void SomeoneElsesFiles_AreNeverMovedOrDeleted(string folder)
    {
        for (var i = 0; i < 20; i++)
        {
            Put($"{folder}/client-photo-{i}.jpg", "photo " + i);
        }

        // The app creates both before it tidies, which is what set the old pruning off.
        Directory.CreateDirectory(At("_logs"));
        Directory.CreateDirectory(At("_reports"));

        UsbRootPolisher.Polish(_drive);
        UsbRootPolisher.Polish(_drive);

        for (var i = 0; i < 20; i++)
        {
            AssertHolds($"{folder}/client-photo-{i}.jpg", "photo " + i);
        }
    }

    [Fact]
    public void ForgerEmsOwnLogs_AreStillMovedAndTrimmed()
    {
        for (var i = 10; i < 25; i++)
        {
            Put($"_logs/setup_202601{i}_120000.log", "log " + i);
            File.SetLastWriteTimeUtc(At($"_logs/setup_202601{i}_120000.log"), new DateTime(2026, 1, i, 12, 0, 0, DateTimeKind.Utc));
        }

        UsbRootPolisher.Polish(_drive);

        Assert.Empty(Directory.GetFiles(At("_logs"), "setup_*.log"));
        Assert.Equal(UsbInternalLayout.RawLogRetentionCount, Directory.GetFiles(At("_forgerems/logs")).Length);
        AssertHolds("_forgerems/logs/setup_20260124_120000.log", "log 24");
    }

    [Fact]
    public void ADifferentFileAtTheDestination_IsNeverALicenceToDelete()
    {
        Put("_logs/update_20260101_120000.log", "the newer text");
        Put("_forgerems/logs/update_20260101_120000.log", "the older text");
        Put("ForgerEMS.updates.json", "{\"edited\":true}");
        Put("_forgerems/metadata/ForgerEMS.updates.json", "{}");

        UsbRootPolisher.Polish(_drive);

        AssertHolds("_logs/update_20260101_120000.log", "the newer text");
        AssertHolds("_forgerems/logs/update_20260101_120000.log", "the older text");
        AssertHolds("ForgerEMS.updates.json", "{\"edited\":true}");
    }

    [Fact]
    public void TheHealthReport_IsStillFiledAway()
    {
        Put("_reports/toolkit-health.json", "new");
        Put("_forgerems/reports/toolkit-health.json", "old");

        UsbRootPolisher.Polish(_drive);

        Assert.False(File.Exists(At("_reports/toolkit-health.json")));
        AssertHolds("_forgerems/reports/toolkit-health.json", "new");
    }

    [Fact]
    public void OwnReadmeAndStartPage_Stay()
    {
        const string startPage = "<html><head><title>Read me first</title></head><body><a href=\"README.html\">My notes</a></body></html>";
        const string readme = "My notes, which quote \"# ForgerEMS TechBench USB\" halfway through.";
        Put("START-HERE.html", startPage);
        Put("README.md", readme);

        UsbRootPolisher.Polish(_drive);

        AssertHolds("START-HERE.html", startPage);
        AssertHolds("README.md", readme);
    }

    [Fact]
    public void WhatAnOldBuildGenerated_IsStillRemoved()
    {
        Put("START-HERE.html", "<!DOCTYPE html><html><head><meta charset=\"utf-8\"/><meta http-equiv=\"refresh\" content=\"0; url=README.html\"/><title>ForgerEMS USB</title></head><body><p><a href=\"README.html\">Open ForgerEMS USB dashboard</a></p></body></html>");
        Put("README.md", "# ForgerEMS TechBench USB\n\nGenerated.");

        UsbRootPolisher.Polish(_drive);

        Assert.False(File.Exists(At("START-HERE.html")));
        Assert.False(File.Exists(At("README.md")));
    }

    [Fact]
    public async Task TheDriveCheck_RefusesATemporaryFolderThatIsAJunction()
    {
        var elsewhere = At("elsewhere");
        Put("elsewhere/sample-keep.bin", "not ForgerEMS's");
        var link = At("drive/" + DriveValidationTargetSafety.TempFolderName);
        Directory.CreateDirectory(At("drive"));
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{elsewhere}\"") { CreateNoWindow = true })!)
        {
            await mklink.WaitForExitAsync();
            Assert.Equal(0, mklink.ExitCode);
        }

        try
        {
            var result = await new DriveValidationService().RunAsync(
                new UsbTargetInfo
                {
                    DriveLetter = At("drive") + ":",
                    RootPath = At("drive"),
                    FileSystem = "NTFS",
                    TotalBytes = 32_000_000_000,
                    FreeBytes = 8_000_000_000,
                    IsLikelyUsb = true,
                    IsRemovableMedia = true,
                    IsSelectable = true
                },
                new DriveValidationOptions { Mode = DriveValidationMode.QuickSafeCheck });

            Assert.Equal(DriveValidationStatus.UnsafeTargetBlocked, result.Status);
            Assert.Contains("link to another place", result.Detail, StringComparison.Ordinal);
            AssertHolds("elsewhere/sample-keep.bin", "not ForgerEMS's");
        }
        finally
        {
            Directory.Delete(link); // removes the junction only
        }
    }

    [Fact]
    public void GeneratedPages_NeverReplaceSomeoneElsesFile()
    {
        string[] pages =
        {
            "README.html", "_docs/start-here.html", "_docs/manual-media-guide.html",
            "_docs/latest-updates.html", "_reports/index.html", "_logs/index.html"
        };
        foreach (var page in pages)
        {
            Put(page, "<html><head><title>Mine</title></head></html>");
        }

        var written = UsbHtmlDocumentationGenerator.GenerateAll(new UsbHtmlDocumentationRequest { UsbRoot = _drive, ProfileOptions = [] });

        Assert.Empty(written);
        foreach (var page in pages)
        {
            AssertHolds(page, "<html><head><title>Mine</title></head></html>");
        }
    }

    [Fact]
    public void GeneratedPages_AreRefreshed_IncludingOnesFromEarlierReleases()
    {
        Put("README.html", "<html><head>\n<title>ForgerEMS USB Dashboard</title>\n</head><body>old</body></html>");

        var written = UsbHtmlDocumentationGenerator.GenerateAll(new UsbHtmlDocumentationRequest { UsbRoot = _drive, ProfileOptions = [] });

        Assert.Equal(6, written.Count);
        Assert.DoesNotContain(">old<", File.ReadAllText(At("README.html")), StringComparison.Ordinal);
    }

    [Fact]
    public void UserOwnedDuplicateDashboardFile_IsPreserved_WhileGeneratedOneIsRemoved()
    {
        const string userDashboard = "<html><head><title>My Custom Dashboard</title></head><body>keep</body></html>";
        Put("_docs/forgerems-usb-dashboard.html", userDashboard);

        UsbRootPolisher.Polish(_drive);
        AssertHolds("_docs/forgerems-usb-dashboard.html", userDashboard);

        Put("_docs/forgerems-usb-dashboard.html", "<html><head><title>ForgerEMS USB Dashboard</title></head><body>old</body></html>");
        UsbRootPolisher.Polish(_drive);
        Assert.False(File.Exists(At("_docs/forgerems-usb-dashboard.html")));
    }

    [Fact]
    public async Task PolisherAndHtmlGenerator_NeverFollowJunctions()
    {
        var elsewhere = At("elsewhere");
        Put("elsewhere/setup_20260101_120000.log", "not ForgerEMS's");
        Put("elsewhere/start-here.html", "<html><head><title>ForgerEMS USB — Start Here</title></head><body>outside</body></html>");
        var driveRoot = Directory.CreateDirectory(At("drive")).FullName;
        var logsLink = Path.Combine(driveRoot, "_logs");
        var docsLink = Path.Combine(driveRoot, "_docs");

        using (var mkLogs = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{logsLink}\" \"{elsewhere}\"") { CreateNoWindow = true })!)
        {
            await mkLogs.WaitForExitAsync();
            Assert.Equal(0, mkLogs.ExitCode);
        }

        using (var mkDocs = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{docsLink}\" \"{elsewhere}\"") { CreateNoWindow = true })!)
        {
            await mkDocs.WaitForExitAsync();
            Assert.Equal(0, mkDocs.ExitCode);
        }

        try
        {
            UsbRootPolisher.Polish(driveRoot);
            UsbHtmlDocumentationGenerator.GenerateAll(new UsbHtmlDocumentationRequest { UsbRoot = driveRoot, ProfileOptions = [] });

            AssertHolds("elsewhere/setup_20260101_120000.log", "not ForgerEMS's");
            AssertHolds("elsewhere/start-here.html", "<html><head><title>ForgerEMS USB — Start Here</title></head><body>outside</body></html>");
        }
        finally
        {
            Directory.Delete(logsLink);
            Directory.Delete(docsLink);
        }
    }

    [Fact]
    public void IdenticalDriveWithDifferentVolumeSerial_IsRefusedByChangedDriveCheck()
    {
        var target = new UsbTargetInfo
        {
            RootPath = @"E:\",
            DriveLetter = "E",
            Label = "TECHBENCH",
            TotalBytes = 32_000_000_000,
            VolumeSerialNumber = "1234ABCD"
        };

        Assert.Null(UsbTargetSafety.GetChangedDriveReason(target, "TECHBENCH", 32_000_000_000, "1234-ABCD"));
        Assert.NotNull(UsbTargetSafety.GetChangedDriveReason(target, "TECHBENCH", 32_000_000_000, "9999-8888"));
    }
}
