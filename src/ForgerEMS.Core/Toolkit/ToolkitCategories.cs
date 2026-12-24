using System;

namespace ForgerEMS.Core.Toolkit;

/// <summary>
/// Maps a manifest entry to a USB Builder category. Mirrors
/// Get-UsbBuilderCategoryIdForPath in backend/Update-ForgerEMS.ps1 so a drive built on
/// Linux has the same layout as one built on Windows. Change both together.
/// </summary>
public static class ToolkitCategories
{
    public const string Core = "core";

    private static readonly string[] LegacyWindowsDrops =
    {
        "8.1", "8", "7", "vista", "xp", "2000", "me", "98", "95"
    };

    public static string Resolve(string explicitId, string destination, string name, string family)
    {
        if (!string.IsNullOrWhiteSpace(explicitId))
        {
            return explicitId.Trim().ToLowerInvariant();
        }

        var path = destination.Trim().Replace('/', '\\').ToLowerInvariant();
        var lowerName = name.Trim().ToLowerInvariant();
        var lowerFamily = family.Trim().ToLowerInvariant();

        if (path.Contains("ventoy") || lowerName.Contains("ventoy")) return Core;
        if (Starts(path, @"_apps\forgerems") || Starts(path, @"_docs\forgerems") || Starts(path, @"_logs\forgerems") ||
            lowerName.Contains("forgerems portable")) return "forgerems-portable";
        if (Starts(path, @"iso\macos\")) return "macos";
        if (Starts(path, @"iso\android\") || Starts(path, @"tools\android\")) return "android";
        if (Starts(path, @"iso\ios-ipados\") || Starts(path, @"tools\apple-mobile\")) return "ios-ipados";
        if (Starts(path, @"drivers\")) return "oem-tools";
        if (Starts(path, @"iso\windows-legacy\")) return "legacy-windows";

        foreach (var version in LegacyWindowsDrops)
        {
            if (Starts(path, @"iso\windows\windows-manual-iso-drop\windows " + version)) return "legacy-windows";
        }

        if (Starts(path, @"iso\windows\") || lowerFamily == "windows") return "windows";
        if (Starts(path, @"iso\linux\") || Starts(path, @"iso\bsd\") || lowerFamily is "linux" or "bsd") return "linux-rescue";

        return "diagnostics";
    }

    private static bool Starts(string value, string prefix) => value.StartsWith(prefix, StringComparison.Ordinal);
}
