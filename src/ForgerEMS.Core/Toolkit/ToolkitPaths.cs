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
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);

            // A link already on the drive must not redirect a write somewhere else.
            var info = new FileInfo(current);
            if (info.LinkTarget is not null)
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

    private static bool IsUnsafeSegment(string segment) =>
        segment.Length == 0 ||
        segment is "." or ".." ||
        segment.Contains(':') ||
        segment.Any(char.IsControl);
}
