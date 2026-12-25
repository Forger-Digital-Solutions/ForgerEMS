using System.Text.RegularExpressions;
using ForgerEMS.Core.Toolkit;

namespace ForgerEMS.Linux.Tests;

/// <summary>
/// Guards cross-platform parity between C# ToolkitCategories.Resolve (Linux + Core)
/// and PowerShell Get-UsbBuilderCategoryIdForPath in backend/Update-ForgerEMS.ps1.
/// </summary>
public sealed class ToolkitCategoryParityTests
{
    [Theory]
    [InlineData(@"Tools\Ventoy\ventoy.zip", "Ventoy", "", "core")]
    [InlineData(@"_apps\ForgerEMS\ForgerEMS.exe", "ForgerEMS Portable", "", "forgerems-portable")]
    [InlineData(@"ISO\macOS\README.txt", "macOS Drop", "", "macos")]
    [InlineData(@"Tools\Android\platform-tools.zip", "Platform Tools", "", "android")]
    [InlineData(@"ISO\iOS-iPadOS\README.txt", "iOS Drop", "", "ios-ipados")]
    [InlineData(@"Drivers\Network\README.txt", "Network Drivers", "", "oem-tools")]
    [InlineData(@"ISO\Windows-Legacy\Win7.iso", "Windows 7", "Windows", "legacy-windows")]
    [InlineData(@"ISO\Windows\Windows-Manual-ISO-Drop\Windows 8.1\README.txt", "Windows 8.1", "Windows", "legacy-windows")]
    [InlineData(@"ISO\Windows\Win11.iso", "Windows 11", "Windows", "windows")]
    [InlineData(@"ISO\Linux\ubuntu.iso", "Ubuntu", "Linux", "linux-rescue")]
    [InlineData(@"ISO\Tools\systemrescue.iso", "SystemRescue", "", "diagnostics")]
    public void ToolkitCategories_MatchesWindowsPowerShellRules(string destination, string name, string family, string expectedCategory)
    {
        Assert.Equal(expectedCategory, ToolkitCategories.Resolve(string.Empty, destination, name, family));
    }

    [Fact]
    public void UpdateScriptCategoryFunction_DeclaresSameCategoriesAsToolkitCategories()
    {
        var script = File.ReadAllText(Repo.File("backend", "Update-ForgerEMS.ps1"));
        var match = Regex.Match(script, @"function Get-UsbBuilderCategoryIdForPath\s*\{(?<body>[\s\S]*?)^\}", RegexOptions.Multiline);
        Assert.True(match.Success, "Get-UsbBuilderCategoryIdForPath not found in backend/Update-ForgerEMS.ps1");

        var body = match.Groups["body"].Value;
        var psCategories = Regex.Matches(body, @"return\s+""([a-z0-9\-]+)""")
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var manifest = ToolkitManifest.Load(Repo.File("manifests", "ForgerEMS.updates.json"));
        foreach (var item in manifest.Items)
        {
            Assert.Contains(item.CategoryId, psCategories);
        }

        foreach (var expected in new[]
                 {
                     "core", "forgerems-portable", "macos", "android", "ios-ipados",
                     "oem-tools", "legacy-windows", "windows", "linux-rescue", "diagnostics"
                 })
        {
            Assert.Contains(expected, psCategories);
        }
    }
}
