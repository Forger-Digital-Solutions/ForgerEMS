using System;
using System.Buffers;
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
    private static readonly SearchValues<char> InvalidSegmentChars = SearchValues.Create(":<>\"|?*");

    /// <summary>
    /// Validates a manifest relative path across Windows and Linux portability rules
    /// (no traversal, no empty segments, no reserved Windows device names, no colons/ADS,
    /// no trailing dots or spaces, and no control characters).
    /// </summary>
    public static bool TryValidateRelativePath(string? relative, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(relative))
        {
            error = $"Unsafe destination in manifest: '{relative}'.";
            return false;
        }

        var segments = relative.Split(Separators, StringSplitOptions.None);
        if (segments.Any(IsUnsafeSegment))
        {
            error = $"Unsafe destination in manifest: '{relative}'.";
            return false;
        }

        return true;
    }

    public static bool TryResolve(string root, string relative, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            error = "The toolkit folder must be an absolute path.";
            return false;
        }

        if (!TryValidateRelativePath(relative, out error))
        {
            return false;
        }

        var segments = relative.Split(Separators, StringSplitOptions.None);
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
        if (segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' ') ||
            segment.AsSpan().IndexOfAny(InvalidSegmentChars) >= 0 ||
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
