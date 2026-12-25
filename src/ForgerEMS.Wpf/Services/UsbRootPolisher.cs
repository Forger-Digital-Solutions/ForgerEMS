using System.IO;
using System.Text.RegularExpressions;
using VentoyToolkitSetup.Wpf.Models;

namespace VentoyToolkitSetup.Wpf.Services;

/// <summary>
/// Tidies files ForgerEMS itself left on a toolkit drive. The drive belongs to the user: nothing
/// is moved or removed unless its name or content shows ForgerEMS wrote it, and a file is never
/// deleted to make room for a different one. Symbolic links and junctions are never followed.
/// </summary>
public sealed partial class UsbRootPolisher
{
    [GeneratedRegex(@"^(setup|update)_\d{8}_\d{6}\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex OwnLogName();

    private static readonly string[] OwnReportNames = { "toolkit-health.json", "toolkit-health.md" };

    public static void Polish(string usbRoot)
    {
        if (string.IsNullOrWhiteSpace(usbRoot) || !Directory.Exists(usbRoot) || UsbTargetSafety.IsLinkOrReparsePoint(usbRoot))
        {
            return;
        }

        EnsureInternalDirectories(usbRoot);
        MigrateLegacyRootMetadata(usbRoot);
        ConsolidateVisibleLogs(usbRoot);
        ConsolidateVisibleReports(usbRoot);
        ConsolidateSupportDocs(usbRoot);
        RemoveGeneratedRootClutter(usbRoot);
        RemoveEmptyForgerEmsWorkflowFolders(usbRoot);
    }

    private static bool PathContainsLink(string usbRoot, string targetPath)
    {
        try
        {
            var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(usbRoot));
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath));
            var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
            if (!full.Equals(rootFull, StringComparison.OrdinalIgnoreCase) &&
                !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (UsbTargetSafety.IsLinkOrReparsePoint(rootFull))
            {
                return true;
            }

            var relative = Path.GetRelativePath(rootFull, full);
            if (relative == ".")
            {
                return false;
            }

            var current = rootFull;
            foreach (var segment in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (UsbTargetSafety.IsLinkOrReparsePoint(current))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    private static void EnsureInternalDirectories(string usbRoot)
    {
        foreach (var relative in new[]
                 {
                     UsbInternalLayout.MetadataFolder,
                     UsbInternalLayout.RawLogsFolder,
                     UsbInternalLayout.RawReportsFolder,
                     UsbInternalLayout.SupportFolder,
                     UsbInternalLayout.CacheFolder
                 })
        {
            var path = UsbInternalLayout.Combine(usbRoot, relative);
            if (!PathContainsLink(usbRoot, path))
            {
                Directory.CreateDirectory(path);
            }
        }
    }

    private static void MigrateLegacyRootMetadata(string usbRoot)
    {
        foreach (var legacyPath in UsbInternalLayout.EnumerateLegacyRootMetadataFiles(usbRoot))
        {
            var fileName = Path.GetFileName(legacyPath);
            var destination = UsbInternalLayout.MetadataPath(usbRoot, fileName);
            MoveForgerEmsOwnedFile(usbRoot, legacyPath, destination);
        }
    }

    private static void ConsolidateVisibleLogs(string usbRoot)
    {
        var visibleLogs = UsbInternalLayout.Combine(usbRoot, "_logs");
        var internalLogs = UsbInternalLayout.RawLogsDirectory(usbRoot);
        if (PathContainsLink(usbRoot, internalLogs))
        {
            return;
        }

        Directory.CreateDirectory(internalLogs);

        if (!Directory.Exists(visibleLogs) || PathContainsLink(usbRoot, visibleLogs))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(visibleLogs))
        {
            var name = Path.GetFileName(file);
            if (OwnLogName().IsMatch(name))
            {
                MoveForgerEmsOwnedFile(usbRoot, file, Path.Combine(internalLogs, name));
            }
        }

        ApplyLogRetention(usbRoot, internalLogs, UsbInternalLayout.RawLogRetentionCount);
    }

    private static void ConsolidateVisibleReports(string usbRoot)
    {
        var visibleReports = UsbInternalLayout.Combine(usbRoot, "_reports");
        var internalReports = UsbInternalLayout.RawReportsDirectory(usbRoot);
        if (PathContainsLink(usbRoot, internalReports) || PathContainsLink(usbRoot, visibleReports))
        {
            return;
        }

        Directory.CreateDirectory(internalReports);

        foreach (var name in OwnReportNames)
        {
            // The toolkit check rewrites these, so the newer one wins.
            MoveForgerEmsOwnedFile(usbRoot, Path.Combine(visibleReports, name), Path.Combine(internalReports, name), replace: true);
        }
    }

    private static void ConsolidateSupportDocs(string usbRoot)
    {
        var docs = UsbInternalLayout.Combine(usbRoot, "_docs");
        var support = UsbInternalLayout.SupportDirectory(usbRoot);
        if (PathContainsLink(usbRoot, support) || PathContainsLink(usbRoot, docs))
        {
            return;
        }

        Directory.CreateDirectory(support);

        if (!Directory.Exists(docs))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(docs))
        {
            var name = Path.GetFileName(file);
            if (!UsbInternalLayout.IsSupportDocFileName(name))
            {
                continue;
            }

            MoveForgerEmsOwnedFile(usbRoot, file, Path.Combine(support, name));
        }
    }

    private static void RemoveGeneratedRootClutter(string usbRoot)
    {
        RemoveIfGeneratedReadme(usbRoot, UsbInternalLayout.Combine(usbRoot, "README.md"));
        RemoveIfRedirectOnlyStartHere(usbRoot, UsbInternalLayout.Combine(usbRoot, "START-HERE.html"));
        RemoveDuplicateDashboardCopy(usbRoot, Path.Combine(UsbInternalLayout.Combine(usbRoot, "_docs"), "forgerems-usb-dashboard.html"));
    }

    private static void RemoveEmptyForgerEmsWorkflowFolders(string usbRoot)
    {
        foreach (var relative in new[] { "_downloads", "_archive" })
        {
            var path = UsbInternalLayout.Combine(usbRoot, relative);
            if (!Directory.Exists(path) || PathContainsLink(usbRoot, path))
            {
                continue;
            }

            if (!Directory.EnumerateFileSystemEntries(path).Any())
            {
                try
                {
                    Directory.Delete(path, recursive: false);
                }
                catch
                {
                    // best effort
                }
            }
        }
    }

    private static void RemoveIfGeneratedReadme(string usbRoot, string path)
    {
        if (!File.Exists(path) || PathContainsLink(usbRoot, path))
        {
            return;
        }

        try
        {
            var text = File.ReadAllText(path);
            if (text.TrimStart().StartsWith(UsbInternalLayout.ForgerEmsGeneratedReadmeMarker, StringComparison.Ordinal))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // never delete user files on read failure
        }
    }

    private static void RemoveIfRedirectOnlyStartHere(string usbRoot, string path)
    {
        if (!File.Exists(path) || PathContainsLink(usbRoot, path))
        {
            return;
        }

        try
        {
            var text = File.ReadAllText(path);
            if (text.Contains("<title>ForgerEMS USB</title>", StringComparison.Ordinal) &&
                text.Contains("url=README.html", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort
        }
    }

    private static void RemoveDuplicateDashboardCopy(string usbRoot, string path)
    {
        if (!File.Exists(path) || PathContainsLink(usbRoot, path))
        {
            return;
        }

        try
        {
            // Only remove a copy whose HTML proves ForgerEMS generated it.
            var text = File.ReadAllText(path);
            if (text.Contains("<title>ForgerEMS USB", StringComparison.Ordinal))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // never delete user files on read failure
        }
    }

    private static void MoveForgerEmsOwnedFile(string usbRoot, string sourcePath, string destinationPath, bool replace = false)
    {
        if (!File.Exists(sourcePath) || PathContainsLink(usbRoot, sourcePath) || PathContainsLink(usbRoot, destinationPath))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            if (!replace && File.Exists(destinationPath))
            {
                // Only an identical copy is redundant; anything else stays where it is.
                if (File.ReadAllBytes(sourcePath).AsSpan().SequenceEqual(File.ReadAllBytes(destinationPath)))
                {
                    File.Delete(sourcePath);
                }

                return;
            }

            File.Move(sourcePath, destinationPath, overwrite: replace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tidying is optional; the file stays where it was.
        }
    }

    private static void ApplyLogRetention(string usbRoot, string directory, int keepCount)
    {
        if (!Directory.Exists(directory) || keepCount <= 0 || PathContainsLink(usbRoot, directory))
        {
            return;
        }

        // Only ForgerEMS's own logs: earlier releases moved other people's files in here.
        var stale = Directory.EnumerateFiles(directory)
            .Where(path => OwnLogName().IsMatch(Path.GetFileName(path)) && !UsbTargetSafety.IsLinkOrReparsePoint(path))
            .Select(path => new FileInfo(path))
            .OrderByDescending(info => info.LastWriteTimeUtc)
            .Skip(keepCount)
            .ToList();

        foreach (var file in stale)
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // best effort retention
            }
        }
    }
}
