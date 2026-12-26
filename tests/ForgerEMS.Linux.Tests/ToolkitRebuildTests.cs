using System.Security.Cryptography;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;

namespace ForgerEMS.Linux.Tests;

/// <summary>"Rebuild toolkit only" removes what ForgerEMS wrote and nothing else.</summary>
public sealed class ToolkitRebuildTests : IDisposable
{
    private readonly string _drive = Directory.CreateTempSubdirectory("forgerems-rebuild-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_drive)) Directory.Delete(_drive, recursive: true);
    }

    private static readonly ToolkitManifest Manifest = ToolkitManifest.Parse("""
        {
          "coreVersion": "test",
          "items": [
            { "name": "Rescue ISO", "type": "file", "dest": "ISO\\Linux\\rescue.iso", "url": "https://example.com/rescue.iso" },
            { "name": "Vendor page", "type": "page", "dest": "ISO\\Linux\\DOWNLOAD - Vendor.url", "url": "https://example.com/vendor" }
          ],
          "extras": { "readmes": [ { "dest": "ISO\\Windows\\README - Windows.txt", "body": ["Put ISOs here.", "Second line."] } ] }
        }
        """);

    private static readonly string[] Generated =
    {
        "README.html", "_docs/start-here.html", "_logs/index.html", "_reports/toolkit-health.json",
        "ISO/Linux/DOWNLOAD - Vendor.url", "ISO/Linux/DOWNLOAD - Rescue ISO.url", "ISO/Windows/README - Windows.txt",
        "Drivers/README.txt", "Drivers/Audio/README.txt", "_forgerems/support/ForgerEMS-Download-Catalog.txt",
        "_forgerems/logs/setup_20260101_120000.log", "_logs/update_20260101_120000.log",
        ".forgerems-drive-validator/sample-000-abc.bin", ".forgerems-benchmark-1.tmp",
        "_downloads/Rescue ISO.download", "_downloads/staging-1/part.bin"
    };

    [Fact]
    public void SameSizeReplacementWithOriginalTimestampIsPreserved()
    {
        const string name = "Tools/tool.zip";
        Put(name, "official tool");
        Record(name);
        var stamp = File.GetLastWriteTimeUtc(At(name));
        var plan = ToolkitRebuild.Plan(_drive, Manifest, true);
        Put(name, "edited by me!");
        File.SetLastWriteTimeUtc(At(name), stamp);
        Assert.Single(ToolkitRebuild.Apply(_drive, plan).Failed);
        Assert.Equal("edited by me!", File.ReadAllText(At(name)));
    }

    [Fact]
    public void CannotReplayPreviewOnAnotherFolderOrConstructOne()
    {
        const string name = "Tools/tool.zip";
        Put(name, "official tool");
        Record(name);
        var plan = ToolkitRebuild.Plan(_drive, Manifest, true);
        Assert.Single(plan.Items);
        Put("other/" + name, "official tool");
        File.SetLastWriteTimeUtc(At("other/" + name), File.GetLastWriteTimeUtc(At(name)));
        Assert.True(ToolkitRebuild.Apply(At("other"), plan).DriveLost);
        Assert.True(ToolkitRebuild.Apply(_drive, new RebuildPlan(plan.Items, plan.Problems)).DriveLost);
        Assert.True(File.Exists(At("other/" + name)));
        Assert.True(File.Exists(At(name)));
    }

    [Fact]
    public void ARecordWrittenByTheWindowsUpdater_IsUnderstood()
    {
        // Output of Add-ForgerOwnedFile in backend/ForgerEMS.Runtime.ps1 for a file holding "official".
        Put("_forgerems/metadata/owned-files.json", """
            {
              "version": 1,
              "files": {
                "ISO/a.iso": {
                  "sha256": "6896191a14f6c66534bac457f50996b9330cd702cb6dbaae4c08d1d213e93d98",
                  "size": 8
                }
              }
            }
            """);
        Put("ISO/a.iso", "official");

        Assert.True(OwnedFileLedger.Load(_drive).Owns("ISO\\a.iso", new FileInfo(At("ISO/a.iso"))));

        Put("ISO/a.iso", "my own!!");
        Assert.False(OwnedFileLedger.Load(_drive).Owns("ISO\\a.iso", new FileInfo(At("ISO/a.iso"))));
    }

    private string At(string relative) => Path.Combine(_drive, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Put(string relative, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
        File.WriteAllText(At(relative), text);
    }

    private static string ContentFor(string relative) => relative switch
    {
        _ when relative.EndsWith(".html", StringComparison.Ordinal) => "<head><title>ForgerEMS USB Dashboard</title></head>",
        "ISO/Linux/DOWNLOAD - Vendor.url" => "[InternetShortcut]\r\nURL=https://example.com/vendor\r\n",
        "ISO/Linux/DOWNLOAD - Rescue ISO.url" => "[InternetShortcut]\nURL=https://example.com/rescue.iso\n",
        "ISO/Windows/README - Windows.txt" => "Put ISOs here.\r\nSecond line.\r\n",
        _ when relative.StartsWith("Drivers/", StringComparison.Ordinal) => "ForgerEMS Audio Driver Staging\n",
        _ => "generated"
    };

    private void PutGenerated()
    {
        foreach (var relative in Generated) Put(relative, ContentFor(relative));
    }

    private void Record(string relative)
    {
        var ledger = OwnedFileLedger.Load(_drive);
        ledger.Record(relative, At(relative), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(relative)))));
        ledger.Save();
    }

    [Fact]
    public void RemovesEverythingItWrote_AndOnlyThat()
    {
        PutGenerated();
        string[] theirs =
        {
            "README.txt", "photos/holiday.jpg", "_logs/my-notes.log", "_reports/invoice.pdf",
            "Drivers/Audio/vendor.inf", "ISO/Linux/my-own.iso", "_docs/my-plan.html"
        };
        foreach (var relative in theirs) Put(relative, "mine");

        var plan = ToolkitRebuild.Plan(_drive, Manifest);
        var result = ToolkitRebuild.Apply(_drive, plan);

        Assert.Empty(result.Failed);
        Assert.Equal(Generated.Length, result.Removed);
        Assert.All(Generated, relative => Assert.False(File.Exists(At(relative)), relative));
        Assert.All(theirs, relative => Assert.Equal("mine", File.ReadAllText(At(relative))));
        Assert.Empty(ToolkitRebuild.Plan(_drive, Manifest).Items);
    }

    [Fact]
    public void AFileOfTheSameName_WithSomeoneElsesContent_Stays()
    {
        // Every place ForgerEMS writes to, holding the user's own content instead.
        foreach (var relative in Generated.Where(r => !r.StartsWith('.') && !r.StartsWith("_downloads/")
                     && !r.StartsWith("_forgerems/") && !r.EndsWith(".log") && !r.Contains("toolkit-health")))
        {
            Put(relative, "mine");
        }
        Put("ISO/Linux/DOWNLOAD - Vendor.url", "[InternetShortcut]\nURL=https://example.com/vendor\nIconIndex=0\n");
        Put("ISO/Linux/rescue.iso", "my own image");

        var plan = ToolkitRebuild.Plan(_drive, Manifest, includeDownloads: true);

        Assert.Empty(plan.Items);
    }

    [Fact]
    public void Downloads_AreKeptUnlessAskedFor_AndAChangedOneIsNeverRemoved()
    {
        Put("ISO/Linux/rescue.iso", "official image");
        Put("Tools/tool.zip", "official tool");
        Record("ISO/Linux/rescue.iso");
        Record("Tools/tool.zip");
        Put("Tools/tool.zip", "edited by me!"); // same length, different content

        Assert.Empty(ToolkitRebuild.Plan(_drive, Manifest).Items);
        var plan = ToolkitRebuild.Plan(_drive, Manifest, includeDownloads: true);
        ToolkitRebuild.Apply(_drive, plan);

        Assert.False(File.Exists(At("ISO/Linux/rescue.iso")));
        Assert.Equal("edited by me!", File.ReadAllText(At("Tools/tool.zip")));
        Assert.DoesNotContain("ISO/Linux/rescue.iso", OwnedFileLedger.Load(_drive).Paths);
    }

    [Fact]
    public void AFileChangedAfterTheListWasShown_Stays()
    {
        PutGenerated();
        var plan = ToolkitRebuild.Plan(_drive, Manifest);
        Put("Drivers/Audio/README.txt", "I wrote over this a moment ago.");

        var result = ToolkitRebuild.Apply(_drive, plan);

        Assert.Single(result.Failed);
        Assert.Equal("I wrote over this a moment ago.", File.ReadAllText(At("Drivers/Audio/README.txt")));
    }

    [Fact]
    public void ALinkedFolder_IsNotFollowed()
    {
        var elsewhere = Directory.CreateTempSubdirectory("forgerems-elsewhere-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(elsewhere, "Audio"));
            File.WriteAllText(Path.Combine(elsewhere, "Audio", "README.txt"), "ForgerEMS Audio Driver Staging");
            Directory.CreateSymbolicLink(At("Drivers"), elsewhere);

            var plan = ToolkitRebuild.Plan(_drive, Manifest);
            ToolkitRebuild.Apply(_drive, plan);

            Assert.Empty(plan.Items);
            Assert.NotEmpty(plan.Problems);
            Assert.True(File.Exists(Path.Combine(elsewhere, "Audio", "README.txt")));
        }
        finally
        {
            Directory.Delete(At("Drivers"));
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [Fact]
    public void ADriveThatGoesAway_EndsTheRunWithoutAnError()
    {
        PutGenerated();
        var plan = ToolkitRebuild.Plan(_drive, Manifest);
        Directory.Delete(_drive, recursive: true);

        var result = ToolkitRebuild.Apply(_drive, plan);

        Assert.True(result.DriveLost);
        Assert.False(Directory.Exists(_drive));
    }

    [Fact]
    public void SetupAfterwards_PutsItsOwnFilesBack_BesideTheUsers()
    {
        PutGenerated();
        Put("README.txt", "mine");
        ToolkitRebuild.Apply(_drive, ToolkitRebuild.Plan(_drive, Manifest));

        var built = ToolkitBuilder.BuildLayout(Manifest, _drive, Manifest.Items.Select(i => i.CategoryId)
            .Concat(Manifest.Readmes.Select(r => r.CategoryId)).Distinct().ToArray());

        Assert.Empty(built.Errors);
        Assert.True(File.Exists(At("ISO/Linux/DOWNLOAD - Vendor.url")));
        Assert.True(File.Exists(At("ISO/Windows/README - Windows.txt")));
        Assert.Equal("mine", File.ReadAllText(At("README.txt")));
    }
}
