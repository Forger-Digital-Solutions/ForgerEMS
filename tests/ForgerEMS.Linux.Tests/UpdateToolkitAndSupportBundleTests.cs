using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;
using ForgerEMS.Linux.Platform;
using ForgerEMS.Wpf.Services.Resources;

namespace ForgerEMS.Linux.Tests;

/// <summary>
/// Regression tests for Mode B Update Toolkit (outdated replacement, user file preservation in
/// _forgerems/kept-files, temp cleanup & log rotation), ledger symlink safety, and Linux redacted
/// support bundle export.
/// </summary>
public sealed class UpdateToolkitAndSupportBundleTests
{
    private const string ManifestJson = """
        {
          "coreVersion": "test",
          "items": [
            {"name":"Tool ISO","type":"file","dest":"ISO\\Tools\\tool.iso","url":"https://vendor.example/releases","resourceId":"tool"}
          ],
          "builderCategories":[{"categoryId":"diagnostics","categoryDisplayName":"Diagnostics","defaultIncluded":true}]
        }
        """;

    private static (ManagedToolkitDownloader Downloader, ToolkitItem Item) CreateDownloader(
        TempFolder data, byte[] remoteArtifact, string publishedHash, string tag = "v2.0.0")
    {
        var policy = data.Write("resource-policy.json", """
            {"schemaVersion":1,"defaultChannel":"stable","metadataTimeoutSeconds":5,"maximumAttempts":1,"cacheTtlMinutes":5,
             "policy":{"downloadRequiresExpectedSha256":true,"executeAutomatically":false,"staleMetadataPermitsInstallation":false,
                       "missingProviderPermitsPinnedFallback":false,"officialPageFallbackStatus":"RequiresUserAction","architectureAliases":{}},
             "resources":[{"id":"tool","name":"Tool","provider":"github-stable","source":"https://github.com/acme/tool/releases",
                           "repository":"acme/tool","assetPattern":"^tool\\.iso$","architecture":"x64"}]}
            """);
        var release = $$"""
            {"tag_name":"{{tag}}","draft":false,"prerelease":false,"published_at":"2026-01-01T00:00:00Z",
             "assets":[{"name":"tool.iso","browser_download_url":"https://github.com/acme/tool/releases/download/{{tag}}/tool.iso",
                        "digest":"sha256:{{publishedHash}}","size":{{remoteArtifact.Length}}}]}
            """;
        var client = new OfficialMetadataClient(new HttpClient(new StubServer(release, remoteArtifact)));
        var catalog = ResourceCatalog.Load(policy);
        var records = new VerificationStore(Path.Combine(data.Path, "v.json"));
        var downloader = new ManagedToolkitDownloader(
            new ResourceCheckService(catalog, new ResourceProviderResolver(client, 1), new ResourceMetadataCache(Path.Combine(data.Path, "cache"))),
            new ArtifactDownloadService(client, maxAttempts: 1),
            records);
        var item = ToolkitManifest.Parse(ManifestJson).Items.Single();
        return (downloader, item);
    }

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public async Task UpdateExisting_ReplacesOutdatedOwnedFile_AndSkipsWhenUpToDate()
    {
        using var drive = new TempFolder();
        using var dataV1 = new TempFolder();
        var v1 = Encoding.UTF8.GetBytes("version 1 bytes");
        var (d1, item) = CreateDownloader(dataV1, v1, Sha256Hex(v1), "v1.0.0");

        var initial = await d1.DownloadAsync(item, drive.Path);
        Assert.Equal(ManagedDownloadOutcome.Downloaded, initial.Outcome);

        // Re-running update with same version detects SHA-256 match and skips download.
        var upToDate = await d1.DownloadAsync(item, drive.Path, updateExisting: true);
        Assert.Equal(ManagedDownloadOutcome.AlreadyPresent, upToDate.Outcome);
        Assert.Contains("up to date", upToDate.Detail, StringComparison.OrdinalIgnoreCase);

        // New release replaces ForgerEMS-owned file cleanly and updates ledger.
        using var dataV2 = new TempFolder();
        var v2 = Encoding.UTF8.GetBytes("version 2 bytes — newer!");
        var (d2, _) = CreateDownloader(dataV2, v2, Sha256Hex(v2), "v2.0.0");
        var updated = await d2.DownloadAsync(item, drive.Path, updateExisting: true);

        Assert.Equal(ManagedDownloadOutcome.Downloaded, updated.Outcome);
        var dest = Path.Combine(drive.Path, "ISO", "Tools", "tool.iso");
        Assert.Equal(v2, File.ReadAllBytes(dest));
        Assert.True(OwnedFileLedger.Load(drive.Path).Owns(item.Destination, new FileInfo(dest)));
        Assert.False(Directory.Exists(Path.Combine(drive.Path, "_forgerems", "kept-files")));
    }

    [Fact]
    public async Task UpdateExisting_MovesUnownedUserFileToKeptFiles_AndNeverDestroysIt()
    {
        using var drive = new TempFolder();
        using var data = new TempFolder();
        var userFile = drive.Write(Path.Combine("ISO", "Tools", "tool.iso"), "my custom image");
        var remote = Encoding.UTF8.GetBytes("official release bytes");
        var (downloader, item) = CreateDownloader(data, remote, Sha256Hex(remote), "v2.0.0");

        var report = await downloader.DownloadAsync(item, drive.Path, updateExisting: true);

        Assert.Equal(ManagedDownloadOutcome.Downloaded, report.Outcome);
        Assert.Contains("kept-files", report.Detail, StringComparison.Ordinal);
        Assert.Equal(remote, File.ReadAllBytes(userFile));
        var kept = Path.Combine(drive.Path, "_forgerems", "kept-files", "ISO", "Tools", "tool.iso");
        Assert.True(File.Exists(kept));
        Assert.Equal("my custom image", File.ReadAllText(kept));
    }

    [Fact]
    public async Task UpdateExisting_HashMismatchLeavesExistingFileUntouched()
    {
        using var drive = new TempFolder();
        using var data = new TempFolder();
        var existing = drive.Write(Path.Combine("ISO", "Tools", "tool.iso"), "working copy");
        var badArtifact = Encoding.UTF8.GetBytes("corrupted download");
        var wrongHash = Sha256Hex(Encoding.UTF8.GetBytes("expected genuine bytes"));
        var (downloader, item) = CreateDownloader(data, badArtifact, wrongHash, "v2.0.0");

        var report = await downloader.DownloadAsync(item, drive.Path, updateExisting: true);

        Assert.Equal(ManagedDownloadOutcome.Failed, report.Outcome);
        Assert.Equal("working copy", File.ReadAllText(existing));
        Assert.False(Directory.Exists(Path.Combine(drive.Path, "_forgerems", "kept-files")));
    }

    [LinuxFact]
    public void OwnedFileLedgerAndToolkitRebuild_RefuseSymlinkedMetadataOrRoot()
    {
        using var drive = new TempFolder();
        using var outside = new TempFolder();
        Directory.CreateSymbolicLink(Path.Combine(drive.Path, "_forgerems"), outside.Path);

        var ledger = OwnedFileLedger.Load(drive.Path);
        var sample = drive.Write("ISO/Tools/tool.iso", "abc");
        ledger.Record("ISO/Tools/tool.iso", sample, Sha256Hex(Encoding.UTF8.GetBytes("abc")));
        Assert.Throws<IOException>(() => ledger.Save());
        Assert.Empty(Directory.GetFileSystemEntries(outside.Path));

        using var linkHolder = new TempFolder();
        var linkedRoot = Path.Combine(linkHolder.Path, "linked-drive");
        Directory.CreateSymbolicLink(linkedRoot, outside.Path);
        var plan = ToolkitRebuild.Plan(linkedRoot, ToolkitManifest.Parse(ManifestJson));
        Assert.Empty(plan.Items);
        Assert.NotEmpty(plan.Problems);
    }

    [Fact]
    public void ToolkitMaintenance_CleansTempFilesValidatorSamplesAndRotatesOwnLogsOnly()
    {
        using var drive = new TempFolder();
        drive.Write(".forgerems-benchmark-123.tmp", "tmp");
        drive.Write("_downloads/partial.download", "half");
        drive.Write("_downloads/staging-abc/part.bin", "half");
        drive.Write(".forgerems-drive-validator/sample-0001.bin", "sample");
        drive.Write("_logs/user-notes.log", "keep me");
        drive.Write("_reports/customer-report.pdf", "keep report");

        for (var day = 10; day < 25; day++)
        {
            drive.Write($"_forgerems/logs/update_202601{day}_120000.log", $"log {day}");
        }

        var result = ToolkitMaintenance.CleanTemporaryFilesAndRotateLogs(drive.Path, keepLogs: 10);

        Assert.Equal(3, result.TempItemsRemoved);
        Assert.Equal("half", File.ReadAllText(Path.Combine(drive.Path, "_downloads/staging-abc/part.bin")));
        Assert.Equal(5, result.OldLogsRemoved);
        Assert.False(File.Exists(Path.Combine(drive.Path, ".forgerems-drive-validator", "sample-0001.bin")));
        Assert.Equal(10, Directory.GetFiles(Path.Combine(drive.Path, "_forgerems", "logs"), "update_*.log").Length);
        Assert.True(File.Exists(Path.Combine(drive.Path, "_forgerems", "logs", "update_20260124_120000.log")));
        Assert.False(File.Exists(Path.Combine(drive.Path, "_forgerems", "logs", "update_20260110_120000.log")));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(drive.Path, "_logs", "user-notes.log")));
        Assert.Equal("keep report", File.ReadAllText(Path.Combine(drive.Path, "_reports", "customer-report.pdf")));
    }

    [LinuxFact]
    public void OwnedFileLedger_RefusesRecordingSymlinkTarget()
    {
        using var drive = new TempFolder();
        using var outside = new TempFolder();
        var realFile = outside.Write("secret.iso", "abc");
        var linkedFile = Path.Combine(drive.Path, "ISO", "Tools", "tool.iso");
        Directory.CreateDirectory(Path.GetDirectoryName(linkedFile)!);
        File.CreateSymbolicLink(linkedFile, realFile);

        var ledger = OwnedFileLedger.Load(drive.Path);
        Assert.Throws<IOException>(() => ledger.Record("ISO/Tools/tool.iso", linkedFile, Sha256Hex(Encoding.UTF8.GetBytes("abc"))));
    }

    [Fact]
    public void SupportBundleExporter_CreatesRedactedZip_HandlesRapidCalls_AndRedactsExpandedSecrets()
    {
        using var home = new TempFolder();
        var paths = new LinuxPaths(environment: _ => null, home: home.Path);
        Directory.CreateDirectory(paths.StateDirectory);
        Directory.CreateDirectory(paths.ConfigDirectory);

        var fakeUser = Environment.UserName;
        var fakeHost = Environment.MachineName;
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        File.WriteAllText(paths.LogFile,
            $"User {fakeUser} on {fakeHost} at {userHome}/secret-project\n" +
            "Contact: tech@example.org\n" +
            "Serial: SN-99887766\n" +
            "Authorization: Bearer supersecretvalue123456\n" +
            "Authorization: Basic dXNlcjpwYXNzMTIzNDU=\n" +
            "https://example.org/dl?token=querysecret123&ok=1\n" +
            "api_key=mysecretkey987654\n" +
            "sk-ant-1234567890abcdef\n" +
            "AIzaSyD123456789012345678901234567\n" +
            "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEF\n-----END PRIVATE KEY-----");
        File.WriteAllText(paths.PreferencesFile, $"{{\"ToolkitFolder\":\"{userHome}/usb\"}}");

        var first = SupportBundleExporter.Export(paths, new SystemInfoReader());
        var second = SupportBundleExporter.Export(paths, new SystemInfoReader());

        Assert.True(first.Succeeded, first.Message);
        Assert.True(second.Succeeded, second.Message);
        Assert.NotEqual(first.BundlePath, second.BundlePath);
        Assert.True(File.Exists(first.BundlePath));
        Assert.True(File.Exists(second.BundlePath));

        using var zip = ZipFile.OpenRead(first.BundlePath);
        Assert.NotNull(zip.GetEntry("README.txt"));
        Assert.NotNull(zip.GetEntry("version.txt"));
        Assert.NotNull(zip.GetEntry("system-summary.txt"));
        Assert.Null(zip.GetEntry("preferences.json"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(first.BundlePath));
        var logEntry = zip.GetEntry("forgerems.log");
        Assert.NotNull(logEntry);
        using var reader = new StreamReader(logEntry!.Open());
        var redactedLog = reader.ReadToEnd();
        Assert.DoesNotContain("supersecretvalue123456", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("dXNlcjpwYXNzMTIzNDU=", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("querysecret123", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("mysecretkey987654", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-1234567890abcdef", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("AIzaSyD123456789012345678901234567", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("tech@example.org", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("SN-99887766", redactedLog, StringComparison.Ordinal);
        Assert.DoesNotContain("MIIEvQIBADANBgkqhkiG9w0BAQEF", redactedLog, StringComparison.Ordinal);
        Assert.Contains("<redacted>", redactedLog, StringComparison.Ordinal);
        Assert.Contains("<email-redacted>", redactedLog, StringComparison.Ordinal);
        Assert.Contains("<id-redacted>", redactedLog, StringComparison.Ordinal);
        Assert.Contains("<private-key-redacted>", redactedLog, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotedCredentialsAreRemovedEvenWithSpacesAndEscapedQuotes()
    {
        var output = SupportBundleExporter.Redact("""{"password":"two \"words\" here","token":"abc"}""", null, null, null);
        Assert.DoesNotContain("words", output);
        Assert.DoesNotContain("abc", output);
    }

    [LinuxFact]
    public void SupportBundleExporter_RefusesSymlinkedOutputDirectory()
    {
        using var home = new TempFolder();
        using var outside = new TempFolder();
        var paths = new LinuxPaths(environment: _ => null, home: home.Path);
        var linkedOut = Path.Combine(home.Path, "linked-bundles");
        Directory.CreateSymbolicLink(linkedOut, outside.Path);

        var result = SupportBundleExporter.Export(paths, new SystemInfoReader(), linkedOut);

        Assert.False(result.Succeeded);
        Assert.Contains("symbolic link", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(outside.Path));
    }

    private sealed class StubServer(string releaseJson, byte[] artifact) : HttpMessageHandler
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
