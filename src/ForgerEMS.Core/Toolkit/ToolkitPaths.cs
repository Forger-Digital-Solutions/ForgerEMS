using System;
using System.IO;
using System.Linq;

namespace ForgerEMS.Core.Toolkit;

/// <summary>
/// Turns a manifest destination (Windows-style, relative) into a path under the drive
/// root, refusing anything that could land outside it.
/// </summary>
public static class ToolkitPaths
{
    private static readonly char[] Separators = { '\\', '/' };

    public static bool TryResolve(string root, string relative, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            error = "The toolkit folder must be an absolute path.";
            return false;
        }

        var segments = (relative ?? string.Empty).Split(Separators, StringSplitOptions.None);
        if (string.IsNullOrWhiteSpace(relative) || segments.Any(IsUnsafeSegment))
        {
            error = $"Unsafe destination in manifest: '{relative}'.";
            return false;
        }

        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var rootFull = current;
        for (var ancestor = new DirectoryInfo(rootFull); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(ancestor.FullName))
            {
                error = $"'{ancestor.FullName}' is a symbolic link. ForgerEMS does not write through links.";
                return false;
            }
        }

        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);

            // A link or junction already on the drive must not redirect a write somewhere else.
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(current))
            {
                error = $"'{current}' is a symbolic link. ForgerEMS does not write through links.";
                return false;
            }
        }

        var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
        if (!current.StartsWith(prefix, StringComparison.Ordinal))
        {
            error = $"Destination escapes the toolkit folder: '{relative}'.";
            return false;
        }

        fullPath = current;
        return true;
    }

    private static bool IsUnsafeSegment(string segment)
    {
        if (segment.Length == 0 || segment.EndsWith('.') || segment.EndsWith(' ') ||
            segment.IndexOfAny(new[] { ':', '<', '>', '"', '|', '?', '*' }) >= 0 ||
            segment.Any(char.IsControl))
        {
            return true;
        }

        // Windows resolves device names even when an extension is present.
        // Apply the same rules on Linux so a toolkit can move between platforms.
        var stem = segment.Split('.')[0].TrimEnd(' ');
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
             stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            "123456789\u00b9\u00b2\u00b3".Contains(stem[3]);
    }
}
