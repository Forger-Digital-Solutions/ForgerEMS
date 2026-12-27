using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.Tests;

/// <summary>
/// Which installed version is offered which release. Both apps share this code, and copies
/// already installed cannot be changed, so these also pin what a release must contain for
/// them to accept it.
/// </summary>
public class UpdatePathTests
{
    private static readonly string Fixtures = Path.Combine(RepoRoot(), "tests", "ForgerEMS.Linux.Tests", "Fixtures");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>The releases GitHub really listed after v1.3.0-preview.1 was published.</summary>
    private static JsonArray PublishedReleases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures, "published-releases-2026-12-24.json")))!.AsArray();

    private static byte[] PublishedPreviewManifest() =>
        File.ReadAllBytes(Path.Combine(Fixtures, "release-v1.3.0-preview.1.json"));

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static byte[] Manifest(string version) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            product = "ForgerEMS", version, runtime = "win-x64",
            channel = version.Contains('-') ? "preview" : "stable", signed = false
        });

    /// <summary>A release shaped like the pipeline's output, with its release.json.</summary>
    private static (JsonObject Release, string ManifestUrl, byte[] Manifest) Release(string tag, string manifestVersion)
    {
        var version = tag[1..];
        var core = version.Split('-')[0];
        var manifest = Manifest(manifestVersion);
        var baseUrl = $"https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/{tag}/";
        JsonObject Asset(string name, byte[] content) => new()
        {
            ["name"] = name,
            ["size"] = content.Length,
            ["digest"] = "sha256:" + Sha256(content),
            ["browser_download_url"] = baseUrl + name
        };

        var release = new JsonObject
        {
            ["tag_name"] = tag,
            ["name"] = "ForgerEMS " + tag,
            ["draft"] = false,
            ["prerelease"] = version.Contains('-'),
            ["published_at"] = "2027-01-15T00:00:00Z",
            ["html_url"] = "https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/tag/" + tag,
            ["assets"] = new JsonArray(
                Asset($"ForgerEMS-Setup-v{core}.exe", "setup"u8.ToArray()),
                Asset($"ForgerEMS-v{core}.zip", "zip"u8.ToArray()),
                Asset($"ForgerEMS-v{core}-linux-x64.tar.gz", "tar"u8.ToArray()),
                Asset($"forgerems_{core}_amd64.deb", "deb"u8.ToArray()),
                Asset($"ForgerEMS-v{core}-x86_64.AppImage", "appimage"u8.ToArray()),
                Asset("release.json", manifest))
        };
        return (release, baseUrl + "release.json", manifest);
    }

    private static async Task<UpdateCheckResult> CheckAsync(
        string installed,
        UpdateReleaseChannel channel,
        params (JsonObject Release, string ManifestUrl, byte[] Manifest)[] extra)
    {
        var releases = PublishedReleases();
        var files = new Dictionary<string, byte[]>
        {
            ["https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1/release.json"] =
                PublishedPreviewManifest()
        };
        foreach (var (release, url, manifest) in extra)
        {
            releases.Add(release);
            files[url] = manifest;
        }

        var list = Encoding.UTF8.GetBytes(releases.ToJsonString());
        using var http = new HttpClient(new Stub(request =>
        {
            var url = request.RequestUri!.ToString();
            var body = request.RequestUri.Host == "api.github.com" ? list : files.GetValueOrDefault(url);
            return body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }));
        using var service = new GitHubReleaseUpdateCheckService(http);
        return await service.CheckForNewerReleaseAsync(installed, null, channel);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = respond(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    // v1.3.0-preview.1 reports "1.3.0"; the published 1.2.4 preview reports "1.2.4".
    [Theory]
    [InlineData("1.3.0", UpdateReleaseChannel.StableOnly)]
    [InlineData("1.3.0", UpdateReleaseChannel.BetaRcAllowed)]
    [InlineData("1.2.4", UpdateReleaseChannel.StableOnly)]
    [InlineData("1.2.4", UpdateReleaseChannel.BetaRcAllowed)]
    public async Task AlreadyInstalledPreviews_AreOffered_Stable131(string installed, UpdateReleaseChannel channel)
    {
        var result = await CheckAsync(installed, channel, Release("v1.3.1", "1.3.1"));

        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Equal("1.3.1", result.LatestVersionLabel);
        Assert.EndsWith("/v1.3.1/ForgerEMS-Setup-v1.3.1.exe", result.InstallerDownloadUrl);
        Assert.EndsWith("/v1.3.1/ForgerEMS-v1.3.1.zip", result.RecommendedZipDownloadUrl);
    }

    [Fact]
    public async Task AStable130_WouldNotReach_ThePreviewThatCallsItself130()
    {
        var result = await CheckAsync("1.3.0", UpdateReleaseChannel.StableOnly, Release("v1.3.0", "1.3.0"));

        Assert.False(result.UpdateAvailable);
    }

    [Fact]
    public async Task APreviewBuildThatSaysSo_IsOffered_TheStableOfTheSameNumber()
    {
        var result = await CheckAsync("1.3.2-preview.1", UpdateReleaseChannel.StableOnly, Release("v1.3.2", "1.3.2"));

        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
    }

    [Fact]
    public async Task AStableInstall_IsNotMovedBack_ToAPreviewOfItsOwnNumber()
    {
        var result = await CheckAsync(
            "1.3.1", UpdateReleaseChannel.BetaRcAllowed,
            Release("v1.3.1", "1.3.1"), Release("v1.3.1-preview.1", "1.3.1-preview.1"));

        Assert.Equal(UpdateCheckOutcome.AlreadyLatest, result.Outcome);
    }

    // Installed copies require release.json to carry the whole version of the tag. The
    // published v1.3.0-preview.1 says "1.3.0", so they see it but are offered no files.
    [Fact]
    public async Task PublishedPreview_WhoseManifestDropsThePreviewLabel_OffersNoFiles()
    {
        var result = await CheckAsync("1.2.4", UpdateReleaseChannel.BetaRcAllowed);

        Assert.Equal("1.3.0-preview.1", result.LatestVersionLabel);
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Null(result.InstallerDownloadUrl);
        Assert.Null(result.RecommendedZipDownloadUrl);
    }

    [Theory]
    [InlineData("1.3.2-preview.1", true)]
    [InlineData("1.3.2", false)]
    public async Task AFuturePreview_IsDownloadable_OnlyWhenItsManifestCarriesTheLabel(string manifestVersion, bool offered)
    {
        var result = await CheckAsync(
            "1.3.1", UpdateReleaseChannel.BetaRcAllowed, Release("v1.3.2-preview.1", manifestVersion));

        Assert.Equal(offered, result.InstallerDownloadUrl is not null);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("preview.1", "-preview.1")]
    public void ABuild_ReportsItsPreviewLabel(string label, string suffix)
    {
        var version = File.ReadAllText(Path.Combine(RepoRoot(), "VERSION")).Trim();
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = RepoRoot(),
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        foreach (var arg in new[]
                 {
                     "msbuild", "src/ForgerEMS.Core/ForgerEMS.Core.csproj", "-nologo",
                     "-getProperty:InformationalVersion", "-getProperty:FileVersion",
                     $"-p:ForgerEMSPrereleaseLabel={label}"
                 })
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var properties = JsonNode.Parse(process.StandardOutput.ReadToEnd())!["Properties"]!;
        process.WaitForExit();

        Assert.Equal(version + suffix, (string?)properties["InformationalVersion"]);
        // Windows file versions are numbers only.
        Assert.Equal(version + ".0", (string?)properties["FileVersion"]);
    }
}
