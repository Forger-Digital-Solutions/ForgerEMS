using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgerEMS.Linux.Tests;

/// <summary>
/// tools/release/release_set.py decides whether a folder of files may be released. Every
/// publishing path runs it, so a release cannot go out without its Linux or Windows files.
/// </summary>
public sealed class ReleaseSetTests : IDisposable
{
    private const string Setup = "ForgerEMS-Setup-v1.3.1.exe";
    private const string Zip = "ForgerEMS-v1.3.1.zip";
    private const string Tar = "ForgerEMS-v1.3.1-linux-x64.tar.gz";
    private const string Deb = "forgerems_1.3.1_amd64.deb";
    private const string AppImage = "ForgerEMS-v1.3.1-x86_64.AppImage";

    private readonly string _dir = Directory.CreateTempSubdirectory("release-set-").FullName;
    private static readonly string Repo = FindRepo();

    public void Dispose() => Directory.Delete(_dir, true);

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private string At(string name) => Path.Combine(_dir, name);

    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private void WriteChecksums(string file, string separator, params string[] names) =>
        File.WriteAllText(At(file), string.Concat(names.Select(n => $"{Hash(At(n))}{separator}{n}\r\n")));

    /// <summary>What the build jobs leave behind for a complete release.</summary>
    private void CompleteSet(string manifestVersion = "1.3.1", bool signed = false)
    {
        foreach (var name in new[] { Setup, Zip, Tar, Deb, AppImage })
        {
            File.WriteAllText(At(name), "contents of " + name);
        }

        File.WriteAllText(At("DOWNLOAD_BETA.txt"), "read me");
        File.WriteAllText(At("release.json"),
            $$"""{"version":"{{manifestVersion}}","runtime":"win-x64","signed":{{(signed ? "true" : "false")}},"sourceHead":"abc123"}""",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        WriteChecksums("CHECKSUMS.sha256", " *", Setup, Zip, "release.json", "DOWNLOAD_BETA.txt");
        WriteChecksums("CHECKSUMS-linux.sha256", "  ", Tar, Deb, AppImage);
    }

    private (int Exit, string Output) Run(params string[] args)
    {
        var start = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(Repo, "tools", "release", "release_set.py"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    private (int Exit, string Output) Verify(string tag = "v1.3.1") => Run("verify", _dir, "--tag", tag);

    private string Notes()
    {
        var path = At("notes.md");
        File.WriteAllText(path, "# ForgerEMS v1.3.1\n\nThe first stable release,\nin two lines.\n\n## Fixed\n\n- A thing.\n\n## Known limits\n\n- Downloads are **unsigned**.\n- Not tested on\n  real drives.\n\n## Upgrading\n\n- Just install.\n");
        return path;
    }

    [Fact]
    public void ACompleteSet_Passes()
    {
        CompleteSet();

        var (exit, output) = Verify();

        Assert.True(exit == 0, output);
    }

    [Theory]
    [InlineData(Tar)]
    [InlineData(Deb)]
    [InlineData(AppImage)]
    [InlineData("CHECKSUMS-linux.sha256")]
    [InlineData(Setup)]
    [InlineData(Zip)]
    [InlineData("release.json")]
    [InlineData("CHECKSUMS.sha256")]
    public void ASetWithoutAnyOneOfItsFiles_Fails(string missing)
    {
        CompleteSet();
        File.Delete(At(missing));

        var (exit, output) = Verify();

        Assert.Equal(1, exit);
        Assert.Contains(missing, output);
    }

    [Theory]
    [InlineData(Setup)]
    [InlineData(AppImage)]
    public void AChangedFile_Fails(string changed)
    {
        CompleteSet();
        File.AppendAllText(At(changed), "!");

        var (exit, output) = Verify();

        Assert.Equal(1, exit);
        Assert.Contains(changed, output);
    }

    [Fact]
    public void AChecksumListThatLeavesAPackageOut_Fails()
    {
        CompleteSet();
        WriteChecksums("CHECKSUMS-linux.sha256", "  ", Tar, Deb);

        var (exit, output) = Verify();

        Assert.Equal(1, exit);
        Assert.Contains(AppImage, output);
    }

    // Installed copies offer no download unless release.json repeats the whole version.
    [Fact]
    public void APreviewWhoseReleaseJsonDropsTheLabel_Fails()
    {
        CompleteSet(manifestVersion: "1.3.1");

        var (exit, output) = Verify("v1.3.1-preview.1");

        Assert.Equal(1, exit);
        Assert.Contains("1.3.1-preview.1", output);
    }

    // The in-app updater offers any .zip or .exe it finds, so strays must not ship.
    [Theory]
    [InlineData("debug-build.zip")]
    [InlineData("ForgerEMS-Setup-v1.3.0.exe")]
    public void AnUnexpectedProgramFile_Fails(string stray)
    {
        CompleteSet();
        File.WriteAllText(At(stray), "stray");

        var (exit, output) = Verify();

        Assert.Equal(1, exit);
        Assert.Contains(stray, output);
    }

    [Theory]
    [InlineData(false, "unsigned")]
    [InlineData(true, "authenticode")]
    public void TheManifest_RecordsEveryFile_TheNotes_AndTheSigningState(bool signed, string windows)
    {
        CompleteSet(signed: signed);

        var (exit, output) = Run("manifest", _dir, "--tag", "v1.3.1", "--commit", "abc123", "--notes", Notes());

        Assert.True(exit == 0, output);
        var manifest = JsonNode.Parse(File.ReadAllText(At("release-manifest.json")))!;
        Assert.Equal("1.3.1", (string?)manifest["version"]);
        Assert.Equal("stable", (string?)manifest["channel"]);
        Assert.Equal(windows, (string?)manifest["codeSigning"]!["windows"]);
        Assert.Equal("The first stable release, in two lines.", (string?)manifest["summary"]);
        Assert.Equal(
            ["Downloads are unsigned.", "Not tested on real drives."],
            manifest["knownLimitations"]!.AsArray().Select(n => (string)n!));
        var assets = manifest["assets"]!.AsArray();
        foreach (var name in new[] { Setup, Zip, Tar, Deb, AppImage })
        {
            var asset = Assert.Single(assets, a => (string?)a!["name"] == name)!;
            Assert.Equal(Hash(At(name)), (string?)asset["sha256"]);
        }

        Assert.Equal(0, Verify().Exit);
    }

    [Fact]
    public void AManifestThatDisagreesWithTheFiles_Fails()
    {
        CompleteSet();
        Run("manifest", _dir, "--tag", "v1.3.1", "--commit", "abc123", "--notes", Notes());
        File.AppendAllText(At(Deb), "!");
        WriteChecksums("CHECKSUMS-linux.sha256", "  ", Tar, Deb, AppImage);

        var (exit, output) = Verify();

        Assert.Equal(1, exit);
        Assert.Contains("release-manifest.json", output);
    }

    private (string Windows, string Linux, string Out) BuildOutputs()
    {
        CompleteSet();
        var windows = Directory.CreateDirectory(At("windows")).FullName;
        var linux = Directory.CreateDirectory(At("linux")).FullName;
        foreach (var name in new[] { Setup, Zip, "release.json", "CHECKSUMS.sha256", "DOWNLOAD_BETA.txt" })
        {
            File.Move(At(name), Path.Combine(windows, name));
        }

        foreach (var name in new[] { Tar, Deb, AppImage, "CHECKSUMS-linux.sha256" })
        {
            File.Move(At(name), Path.Combine(linux, name));
        }

        File.WriteAllText(Path.Combine(linux, "RELEASE_NOTES_v1.3.1.md"), "not a release asset");
        return (windows, linux, At("set"));
    }

    [Fact]
    public void Assembling_CopiesExactlyTheReleaseFiles()
    {
        var (windows, linux, set) = BuildOutputs();

        var (exit, output) = Run("assemble", set, "--tag", "v1.3.1", "--windows", windows, "--linux", linux);

        Assert.True(exit == 0, output);
        Assert.Equal(9, Directory.GetFiles(set).Length);
        Assert.Equal(0, Run("verify", set, "--tag", "v1.3.1").Exit);
    }

    [Fact]
    public void Assembling_WithoutTheLinuxBuild_Fails()
    {
        var (windows, linux, set) = BuildOutputs();
        Directory.Delete(linux, true);

        var (exit, output) = Run("assemble", set, "--tag", "v1.3.1", "--windows", windows, "--linux", linux);

        Assert.Equal(1, exit);
        Assert.Contains(AppImage, output);
    }

    [Theory]
    [InlineData("preview-release.yml", "gh release create")]
    [InlineData("promote-release.yml", "softprops/action-gh-release")]
    [InlineData("stable-release.yml", "gh release create")]
    public void EveryPublishingWorkflow_ChecksTheSet_BeforeItCreatesARelease(string workflow, string creates)
    {
        var text = File.ReadAllText(Path.Combine(Repo, ".github", "workflows", workflow));

        var check = text.IndexOf("release_set.py verify", StringComparison.Ordinal);
        var publish = text.IndexOf(creates, StringComparison.Ordinal);

        Assert.True(check > 0 && check < publish, workflow + " must run release_set.py verify first");
    }
}
