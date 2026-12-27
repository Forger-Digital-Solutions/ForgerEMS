using System.Net;
using System.Security.Cryptography;
using System.Text;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;
using ForgerEMS.Wpf.Services.Resources;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.Tests;

public sealed class ToolkitTests
{
    private static readonly string[] Core = { "core", "diagnostics" };

    private const string Manifest = """
        {
          "coreVersion": "test",
          "items": [
            {"name":"Tool ISO","type":"file","dest":"ISO\\Tools\\tool.iso","url":"https://vendor.example/releases","resourceId":"tool"},
            {"name":"Vendor page","type":"page","dest":"ISO\\Tools\\DOWNLOAD - Vendor.url","url":"https://vendor.example/download"},
            {"name":"Off","type":"page","enabled":false,"dest":"ISO\\Tools\\Off.url","url":"https://vendor.example/off"}
          ],
          "builderCategories":[{"categoryId":"diagnostics","categoryDisplayName":"Diagnostics","defaultIncluded":true}],
          "extras":{"seedDirectories":["ISO\\Tools\\Drop"],
                    "readmes":[{"dest":"ISO\\Tools\\README.txt","body":["one","two"]},
                               {"dest":"ISO\\Tools\\payload.exe","body":["no"]}]}
        }
        """;

    [Fact]
    public void RepositoryManifest_Loads()
    {
        var manifest = ToolkitManifest.Load(Repo.File("manifests", "ForgerEMS.updates.json"));

        Assert.True(manifest.Items.Count > 150);
        Assert.Contains(manifest.Items, i => i.Kind == ToolkitItemKind.ManagedFile);
        Assert.All(manifest.Items, i => Assert.Contains(manifest.Categories, c => c.Id == i.CategoryId));
        using var folder = new TempFolder();
        Assert.All(manifest.Items, i => Assert.True(ToolkitPaths.TryResolve(folder.Path, i.Destination, out _, out _), i.Destination));
    }

    [Theory]
    [InlineData(@"ISO\Linux\x.iso", "linux-rescue")]
    [InlineData(@"ISO\Windows\x.url", "windows")]
    [InlineData(@"ISO\Windows\Windows-Manual-ISO-Drop\Windows 7", "legacy-windows")]
    [InlineData(@"ISO\Windows-Legacy\x.url", "legacy-windows")]
    [InlineData(@"Drivers\Graphics\x.url", "oem-tools")]
    [InlineData(@"Tools\Android\x.url", "android")]
    [InlineData(@"MediCat.USB\x", "diagnostics")]
    [InlineData(@"ISO\Tools\ventoy.zip", "core")]
    public void Categories_MatchTheWindowsBackendRules(string destination, string expected)
    {
        Assert.Equal(expected, ToolkitCategories.Resolve("", destination, "", ""));
    }

    [Theory]
    [InlineData(@"..\outside.txt")]
    [InlineData(@"ISO\..\..\outside.txt")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\Windows\x")]
    [InlineData("")]
    [InlineData("ISO/.. /outside.txt")]
    [InlineData("ISO/file.")]
    [InlineData("ISO/file ")]
    [InlineData("ISO/CON.txt")]
    [InlineData("ISO/nul")]
    [InlineData("ISO/COM\u00b9.log")]
    [InlineData("ISO/lpt9.txt")]
    [InlineData("ISO/CONOUT$")]
    [InlineData("ISO/file?.txt")]
    public void UnsafeDestinations_AreRefused(string destination)
    {
        using var folder = new TempFolder();

        Assert.False(ToolkitPaths.TryResolve(folder.Path, destination, out _, out var error));
        Assert.NotEmpty(error);
    }

    [LinuxFact]
    public void LinkInRootAncestors_IsNotWrittenThrough()
    {
        using var drive = new TempFolder();
        using var elsewhere = new TempFolder();
        Directory.CreateDirectory(Path.Combine(elsewhere.Path, "nested"));
        Directory.CreateSymbolicLink(Path.Combine(drive.Path, "link"), elsewhere.Path);
        var root = Path.Combine(drive.Path, "link", "nested");
        Assert.False(ToolkitPaths.TryResolve(root, "README.html", out _, out var error));
        Assert.Contains("symbolic link", error);
    }

    [LinuxFact]
    public void LinkOnTheDrive_IsNotWrittenThrough()
    {
        using var drive = new TempFolder();
        using var elsewhere = new TempFolder();
        Directory.CreateSymbolicLink(Path.Combine(drive.Path, "ISO"), elsewhere.Path);

        var result = ToolkitBuilder.BuildLayout(ToolkitManifest.Parse(Manifest), drive.Path, Core);

        Assert.NotEmpty(result.Errors);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere.Path));
    }

    [Fact]
    public void BuildLayout_AddsOnce_AndNeverOverwrites()
    {
        using var drive = new TempFolder();
        var manifest = ToolkitManifest.Parse(Manifest);
        var readme = drive.Write(Path.Combine("ISO", "Tools", "README.txt"), "mine");

        var first = ToolkitBuilder.BuildLayout(manifest, drive.Path, Core);
        var second = ToolkitBuilder.BuildLayout(manifest, drive.Path, Core);

        Assert.Equal(1, first.ShortcutsWritten);
        Assert.Equal(0, second.ShortcutsWritten + second.FoldersCreated + second.ReadmesWritten);
        Assert.Equal("mine", File.ReadAllText(readme));
        Assert.True(Directory.Exists(Path.Combine(drive.Path, "ISO", "Tools", "Drop")));
        Assert.False(File.Exists(Path.Combine(drive.Path, "ISO", "Tools", "payload.exe")));
        Assert.False(File.Exists(Path.Combine(drive.Path, "ISO", "Tools", "Off.url")));
        Assert.Contains("URL=https://vendor.example/download",
            File.ReadAllText(Path.Combine(drive.Path, "ISO", "Tools", "DOWNLOAD - Vendor.url")));
    }

    [Fact]
    public async Task Inspector_ReportsMissing_Verified_AndDamaged()
    {
        using var drive = new TempFolder();
        using var data = new TempFolder();
        var manifest = ToolkitManifest.Parse(Manifest);
        var records = new VerificationStore(Path.Combine(data.Path, "v.json"));
        ToolkitBuilder.BuildLayout(manifest, drive.Path, Core);

        var before = await ToolkitInspector.InspectAsync(manifest, drive.Path, Core, records);
        Assert.Equal(1, before.Count(ToolkitItemState.Missing));
        Assert.Equal(1, before.Count(ToolkitItemState.ShortcutPresent));
        Assert.Equal("Incomplete", before.Verdict);

        var file = drive.Write(Path.Combine("ISO", "Tools", "tool.iso"), "genuine");
        var unknown = await ToolkitInspector.InspectAsync(manifest, drive.Path, Core, records);
        Assert.Equal(1, unknown.Count(ToolkitItemState.Unverified));

        records.Save(drive.Path, @"ISO\Tools\tool.iso",
            VerificationRecord.For(new FileInfo(file), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("genuine"))).ToLowerInvariant()));
        var verified = await ToolkitInspector.InspectAsync(manifest, drive.Path, Core, records, fullVerify: true);
        Assert.Equal(1, verified.Count(ToolkitItemState.Verified));

        File.WriteAllText(file, "tampered");
        var damaged = await ToolkitInspector.InspectAsync(manifest, drive.Path, Core, records, fullVerify: true);
        Assert.Equal(1, damaged.Count(ToolkitItemState.Damaged));
        Assert.Equal("Damaged files found", damaged.Verdict);
    }

    [Theory]
    [InlineData(true, ManagedDownloadOutcome.Downloaded, false)]
    [InlineData(true, ManagedDownloadOutcome.Failed, true)]
    [InlineData(false, ManagedDownloadOutcome.Failed, false)]
    public async Task ManagedDownload_KeepsAFileOnlyWhenItsHashMatches(bool honest, ManagedDownloadOutcome expected, bool swapped)
    {
        using var drive = new TempFolder();
        using var data = new TempFolder();
        var artifact = Encoding.UTF8.GetBytes("release bytes");
        var published = Convert.ToHexString(SHA256.HashData(honest ? artifact : Encoding.UTF8.GetBytes("something else"))).ToLowerInvariant();
        var policy = data.Write("resource-policy.json", """
            {"schemaVersion":1,"defaultChannel":"stable","metadataTimeoutSeconds":5,"maximumAttempts":1,"cacheTtlMinutes":5,
             "policy":{"downloadRequiresExpectedSha256":true,"executeAutomatically":false,"staleMetadataPermitsInstallation":false,
                       "missingProviderPermitsPinnedFallback":false,"officialPageFallbackStatus":"RequiresUserAction","architectureAliases":{}},
             "resources":[{"id":"tool","name":"Tool","provider":"github-stable","source":"https://github.com/acme/tool/releases",
                           "repository":"acme/tool","assetPattern":"^tool\\.iso$","architecture":"x64"}]}
            """);
        var release = $$"""
            {"tag_name":"v2.0.0","draft":false,"prerelease":false,"published_at":"2026-01-01T00:00:00Z",
             "assets":[{"name":"tool.iso","browser_download_url":"https://github.com/acme/tool/releases/download/v2.0.0/tool.iso",
                        "digest":"sha256:{{published}}","size":{{artifact.Length}}}]}
            """;
        var client = new OfficialMetadataClient(new HttpClient(new FakeServer(release, artifact)));
        var catalog = ResourceCatalog.Load(policy);
        var records = new VerificationStore(Path.Combine(data.Path, "v.json"));
        var downloader = new ManagedToolkitDownloader(
            new ResourceCheckService(catalog, new ResourceProviderResolver(client, 1), new ResourceMetadataCache(Path.Combine(data.Path, "cache"))),
            new ArtifactDownloadService(client, maxAttempts: 1),
            records);
        var item = ToolkitManifest.Parse(Manifest).Items.Single(i => i.Kind == ToolkitItemKind.ManagedFile);

        var checks = 0;
        var report = await downloader.DownloadAsync(item, drive.Path, false, default,
            _ => Task.FromResult(!swapped || ++checks == 1));
        if (swapped)
        {
            Assert.Equal(ManagedDownloadOutcome.Failed, report.Outcome);
            Assert.False(File.Exists(Path.Combine(drive.Path, item.Destination.Replace('\\','/'))));
            Assert.Null(records.Find(drive.Path,item.Destination));
            return;
        }

        Assert.True(expected == report.Outcome, report.Detail);
        var destination = Path.Combine(drive.Path, "ISO", "Tools", "tool.iso");
        Assert.Equal(honest, File.Exists(destination));
        Assert.Equal(honest, records.Find(drive.Path, item.Destination) is not null);
        // The drive remembers what ForgerEMS put on it, and nothing else is left behind.
        var ledger = OwnedFileLedger.Load(drive.Path);
        Assert.Equal(honest, honest && ledger.Owns(item.Destination, new FileInfo(destination)));
        Assert.Equal(honest, ledger.Paths.Count == 1);
        var record = Path.Combine(drive.Path, "_forgerems", "metadata", "owned-files.json");
        Assert.DoesNotContain(Directory.EnumerateFiles(drive.Path, "*", SearchOption.AllDirectories), f => f != destination && f != record);
    }

    [Fact]
    public void DriverHubShortcut_CreatesRealFolders_FromWindowsStylePaths()
    {
        using var drive = new TempFolder();
        var entry = DriverHubCatalog.All.First(e => e.UsbShortcutRelativePath.Contains('\\'));

        var result = DriverHubUsbShortcutService.CreateShortcut(drive.Path, entry);

        Assert.True(result.Succeeded, result.Message);
        var expected = Path.Combine(entry.UsbShortcutRelativePath.Split('\\').Prepend(drive.Path).ToArray());
        Assert.True(File.Exists(expected), expected);
    }

    private sealed class FakeServer(string releaseJson, byte[] artifact) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.RequestUri!.Host == "api.github.com"
                ? (HttpContent)new StringContent(releaseJson, Encoding.UTF8, "application/json")
                : new ByteArrayContent(artifact);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request });
        }
    }
}
