using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace ForgerEMS.Wpf.Tests;

public sealed class ResourceTrademarkSafetyTests
{
    private static readonly string[] UnsafeDecorativeTerms =
    [
        "windows-logo",
        "microsoft-logo",
        "ubuntu-logo",
        "kali-logo",
        "linux-mint-logo",
        "mint-logo",
        "tux",
        "ventoy-logo",
        "rufus-logo",
        "balenaetcher-logo",
        "etcher-logo",
        "hwinfo-logo",
        "crystaldiskinfo-logo",
        "clonezilla-logo",
        "gparted-logo",
        "systemrescue-logo",
        "rustdesk-logo",
        "angry-ip-scanner-logo",
        "driverstoreexplorer-logo",
        "nvidia-logo",
        "intel-logo",
        "amd-logo",
        "dell-logo",
        "hp-logo",
        "lenovo-logo",
        "msi-logo",
        "asus-logo",
        "acer-logo",
        "realtek-logo",
        "gigabyte-logo",
        "asrock-logo",
        "fedora-logo",
        "fwupd-logo",
        "lvfs-logo"
    ];

    private const string IndependenceDisclaimer =
        "ForgerEMS is independent and is not affiliated with, sponsored by, or endorsed by Microsoft, Linux distributions, hardware vendors, driver vendors, or third-party tools referenced in the app. Names are used only to identify compatibility, official resources, or supported technician workflows.";

    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ForgerEMS.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate ForgerEMS.sln from test base directory.");
        }
    }

    [Fact]
    public void WpfPublicAssets_DoNotUseVendorLogoFilenames()
    {
        var assetsRoot = Path.Combine(RepoRoot, "src", "ForgerEMS.Wpf", "Assets");
        var publicAssetNames = Directory.GetFiles(assetsRoot, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .ToArray();

        foreach (var assetName in publicAssetNames)
        {
            foreach (var term in UnsafeDecorativeTerms)
            {
                Assert.DoesNotContain(term, assetName, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void WpfImageReferences_DoNotPointAtUnsafeLogoAssets()
    {
        var xamlAndProjectFiles = Directory.GetFiles(Path.Combine(RepoRoot, "src", "ForgerEMS.Wpf"), "*.*", SearchOption.TopDirectoryOnly)
            .Where(path => path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var referencePattern = new Regex("(Source|Include)=\"(?<path>[^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var file in xamlAndProjectFiles)
        {
            var text = File.ReadAllText(file);
            foreach (Match match in referencePattern.Matches(text))
            {
                var referencedPath = match.Groups["path"].Value;
                if (!referencedPath.Contains("Assets", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var term in UnsafeDecorativeTerms)
                {
                    Assert.DoesNotContain(term, referencedPath, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void MainWindow_HasNoPosterBackdrop_AndOnlyLocalImages()
    {
        // The old command-center poster was painted with tool buttons that do not exist,
        // so it must not return behind the working screens.
        var xaml = File.ReadAllText(Path.Combine(RepoRoot, "src", "ForgerEMS.Wpf", "MainWindow.xaml"));

        Assert.DoesNotContain("ForgerEMS_CommandCenterBackground", xaml, StringComparison.Ordinal);
        foreach (System.Text.RegularExpressions.Match source in System.Text.RegularExpressions.Regex.Matches(xaml, "<Image[^>]*\\sSource=\"(?<s>[^\"]+)\""))
        {
            Assert.StartsWith("Assets/", source.Groups["s"].Value, StringComparison.Ordinal);
        }

        // Decorative animation stays out of the shell.
        Assert.DoesNotContain("BeginAnimation", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<Storyboard", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("DoubleAnimation", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void WpfProject_PackagesOnlyTheBrandMark()
    {
        var projectText = File.ReadAllText(Path.Combine(RepoRoot, "src", "ForgerEMS.Wpf", "ForgerEMS.Wpf.csproj"));

        Assert.Contains("Assets\\ForgerEMS_Icon.png", projectText, StringComparison.Ordinal);
        Assert.DoesNotContain("Assets\\ForgerEMS_CommandCenterBackground.png", projectText, StringComparison.Ordinal);
        Assert.DoesNotContain("Kyra", projectText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Unsafe", projectText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LegacyBackground", projectText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BackgroundGenerator_IsRemovedSoPackagedImageRemainsSourceOfTruth()
    {
        Assert.False(
            File.Exists(Path.Combine(RepoRoot, "tools", "Generate-SafeCommandCenterBackground.ps1")),
            "The command-center background should not be regenerated by a local script.");
    }

    [Fact]
    public void DocsAndInAppLegal_ContainIndependenceDisclaimer()
    {
        foreach (var relativePath in new[]
                 {
                     Path.Combine("docs", "FAQ.md"),
                     Path.Combine("docs", "LEGAL.md"),
                     Path.Combine("docs", "ABOUT_FORGEREMS.md"),
                     Path.Combine("docs", "DEV_BETA_SMOKE_CHECKLIST_v1.2.4.md")
                 })
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot, relativePath));
            Assert.Contains("ForgerEMS is independent", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not affiliated with, sponsored by, or endorsed by", text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(IndependenceDisclaimer, InfoDocumentTexts.BuildAbout("1.2.4-preview.4", "ForgerEMS v1.2.4 Public Preview", "frontend", "backend"), StringComparison.Ordinal);
        Assert.Contains(IndependenceDisclaimer, InfoDocumentTexts.BuildLegal(), StringComparison.Ordinal);
    }
}
