using System;
using System.IO;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

public sealed class PhaseSevenPolishRegressionTests
{
    [Fact]
    public void DriverHubEntryView_DoesNotDuplicateOfficialVendorSourceBadge()
    {
        var simpleEntry = new DriverHubEntry
        {
            Id = "test-simple",
            Name = "Vendor App",
            Vendor = "Vendor",
            Category = DriverHubCategory.OemSupport,
            OfficialUrl = "https://example.com/app",
            SourceTrust = DriverHubConstants.OfficialVendorSourceTrust,
            Platforms = new[] { DriverHubPlatform.Windows, DriverHubPlatform.Oem, DriverHubPlatform.ManualPortal }
        };
        var simpleView = new DriverHubEntryView(simpleEntry);
        Assert.False(simpleView.HasDistinctSafetyStatus);
        Assert.Equal("Windows · OEM · Manual Portal", simpleView.PlatformBadgesText);

        var modelLookupEntry = new DriverHubEntry
        {
            Id = "test-lookup",
            Name = "Support Portal",
            Vendor = "Vendor",
            Category = DriverHubCategory.OemSupport,
            OfficialUrl = "https://example.com/support",
            SourceTrust = DriverHubConstants.OfficialVendorSourceTrust,
            RequiresModelLookup = true,
            Platforms = new[] { DriverHubPlatform.Windows, DriverHubPlatform.Gpu }
        };
        var lookupView = new DriverHubEntryView(modelLookupEntry);
        Assert.True(lookupView.HasDistinctSafetyStatus);
        Assert.Equal("Requires model lookup", lookupView.SafetyStatusText);
        Assert.Equal("Windows · GPU", lookupView.PlatformBadgesText);
    }

    [Fact]
    public void InfoDocumentTexts_BuildAbout_DeduplicatesIdenticalDisplayVersion()
    {
        var identical = InfoDocumentTexts.BuildAbout("1.4.0", "ForgerEMS v1.4.0", "fe", "be");
        Assert.Contains("ForgerEMS v1.4.0", identical, StringComparison.Ordinal);
        Assert.DoesNotContain("v1.4.0 — ForgerEMS v1.4.0", identical, StringComparison.Ordinal);

        var distinct = InfoDocumentTexts.BuildAbout("1.4.0-preview.1", "ForgerEMS v1.4.0 Public Preview", "fe", "be");
        Assert.Contains("v1.4.0-preview.1 — ForgerEMS v1.4.0 Public Preview", distinct, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveHardwareSnapshotService_FormatsReadOnlySummaryWithDriversAndErrors()
    {
        var snapshot = new LiveHardwareSnapshotResult(
            Profile: new SystemProfile
            {
                Manufacturer = "Dell Inc.",
                Model = "Precision 5540",
                Cpu = "Intel(R) Core(TM) i7-9850H CPU @ 2.60GHz",
                RamTotal = "31.7 GB",
                OperatingSystem = "Microsoft Windows 11 Pro (10.0.26300)",
                Gpus = new[]
                {
                    new SystemGpuProfile { Name = "Intel(R) UHD Graphics 630", DriverVersion = "31.0.101.2145" },
                    new SystemGpuProfile { Name = "NVIDIA Quadro T2000", DriverVersion = "32.0.16.2147" }
                }
            },
            BiosSummary: "1.44.0 (2026-06-06)",
            ProblemDevices: new[]
            {
                "Intel(R) Wireless-AC 9260 160MHz — failed to start (Code 10)",
                "VirtualBox Host-Only Ethernet Adapter — disabled (Code 22)"
            },
            CollectedAtUtc: new DateTimeOffset(2026, 12, 27, 20, 0, 0, TimeSpan.Zero));

        var summary = LiveHardwareSnapshotService.FormatDriverHubSummary(snapshot);
        Assert.Contains("Dell Inc. Precision 5540", summary, StringComparison.Ordinal);
        Assert.Contains("BIOS 1.44.0 (2026-06-06)", summary, StringComparison.Ordinal);
        Assert.Contains("31.7 GB RAM", summary, StringComparison.Ordinal);
        Assert.Contains("31.0.101.2145", summary, StringComparison.Ordinal);
        Assert.Contains("32.0.16.2147", summary, StringComparison.Ordinal);
        Assert.Contains("10.0.26300", summary, StringComparison.Ordinal);
        Assert.Contains("Intel(R) Wireless-AC 9260 160MHz", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("VirtualBox Host-Only Ethernet Adapter", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowAndDialogs_PreserveVisualHierarchyAccessibilityAndWorkAreaFit()
    {
        var mainXaml = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "MainWindow.xaml"));
        var mainCs = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "MainWindow.xaml.cs"));
        var appCs = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "App.xaml.cs"));
        var imageLabXaml = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "ImageInspectorWindow.xaml"));
        var fullRebuildXaml = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "FullRebuildWindow.xaml"));

        // Compact default height avoids clipping behind the Windows taskbar at 125% DPI.
        Assert.Contains("Height=\"760\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("SourceInitialized += OnSourceInitialized;", mainCs, StringComparison.Ordinal);

        // Keyboard shortcuts & Windows High Contrast support.
        Assert.Contains("PreviewKeyDown += OnMainWindowPreviewKeyDown;", mainCs, StringComparison.Ordinal);
        Assert.Contains("SystemParameters.HighContrast", appCs, StringComparison.Ordinal);

        // Full Logs starts cleanly at the top, Driver Hub avoids duplicate pills, Settings hides unconfigured Support button.
        Assert.Contains("VerticalContentAlignment=\"Top\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("HasDistinctSafetyStatus", mainXaml, StringComparison.Ordinal);
        Assert.Contains("SupportDevelopmentVisibility", mainXaml, StringComparison.Ordinal);
        Assert.Contains("RefreshDriverHubSnapshotCommand", mainXaml, StringComparison.Ordinal);

        // Dialog polish: secondary Browse/Close buttons in Image Lab and bottom-docked Close bar in Full Rebuild.
        Assert.Contains("Style=\"{StaticResource SecondaryButtonStyle}\" Content=\"Browse…\"", imageLabXaml, StringComparison.Ordinal);
        Assert.Contains("Style=\"{StaticResource SecondaryButtonStyle}\" Content=\"Close\"", imageLabXaml, StringComparison.Ordinal);
        Assert.Contains("DockPanel.Dock=\"Bottom\"", fullRebuildXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void UsbServices_SupportUaspDisksAndNativeFastPathWithoutDriveLetterBlacklist()
    {
        var intelCs = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "Services", "Intelligence", "UsbIntelligenceService.cs"));
        var detectCs = File.ReadAllText(FindRepoFile("src", "ForgerEMS.Wpf", "Services", "UsbDetectionService.cs"));

        Assert.Contains("MSFT_Disk WHERE BusType = 7", intelCs, StringComparison.Ordinal);
        Assert.Contains("Replace(\"\\\\\", \"\\\\\\\\\"", intelCs, StringComparison.Ordinal);
        Assert.Contains("TryEnumerateViaNativeWmi", detectCs, StringComparison.Ordinal);
        Assert.Contains("disk.BusTypeCode == 7", detectCs, StringComparison.Ordinal);
        Assert.DoesNotContain("-in @('C', 'K', 'Z')", detectCs, StringComparison.Ordinal);
    }

    private static string FindRepoFile(params string[] segments)
    {
        var current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current is not null)
        {
            var candidate = Path.Combine(new[] { current.FullName }.Concat(segments).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException("Could not locate repo file.", Path.Combine(segments));
    }
}
