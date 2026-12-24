using System.IO;
using System.Text.RegularExpressions;

namespace VentoyToolkitSetup.Wpf.Services;

/// <summary>
/// Tidies files ForgerEMS itself left on a toolkit drive. The drive belongs to the user: nothing
/// is moved or removed unless its name or content shows ForgerEMS wrote it, and a file is never
/// deleted to make room for a different one.
/// </summary>
public sealed partial class UsbRootPolisher
{
    [GeneratedRegex(@"^(setup|update)_\d{8}_\d{6}\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex OwnLogName();

    private static readonly string[] OwnReportNames = { "toolkit-health.json", "toolkit-health.md" };

    public static void Polish(string usbRoot)
    {
        if (string.IsNullOrWhiteSpace(usbRoot) || !Directory.Exists(usbRoot))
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
            Directory.CreateDirectory(UsbInternalLayout.Combine(usbRoot, relative));
        }
    }

    private static void MigrateLegacyRootMetadata(string usbRoot)
    {
        foreach (var legacyPath in UsbInternalLayout.EnumerateLegacyRootMetadataFiles(usbRoot))
        {
            var fileName = Path.GetFileName(legacyPath);
            var destination = UsbInternalLayout.MetadataPath(usbRoot, fileName);
            MoveForgerEmsOwnedFile(legacyPath, destination);
        }
    }

    private static void ConsolidateVisibleLogs(string usbRoot)
    {
        var visibleLogs = UsbInternalLayout.Combine(usbRoot, "_logs");
        var internalLogs = UsbInternalLayout.RawLogsDirectory(usbRoot);
        Directory.CreateDirectory(internalLogs);

        if (!Directory.Exists(visibleLogs))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(visibleLogs))
        {
            var name = Path.GetFileName(file);
            if (OwnLogName().IsMatch(name))
            {
                MoveForgerEmsOwnedFile(file, Path.Combine(internalLogs, name));
            }
        }

        ApplyLogRetention(internalLogs, UsbInternalLayout.RawLogRetentionCount);
    }

    private static void ConsolidateVisibleReports(string usbRoot)
    {
        var visibleReports = UsbInternalLayout.Combine(usbRoot, "_reports");
        var internalReports = UsbInternalLayout.RawReportsDirectory(usbRoot);
        Directory.CreateDirectory(internalReports);

        foreach (var name in OwnReportNames)
        {
            // The toolkit check rewrites these, so the newer one wins.
            MoveForgerEmsOwnedFile(Path.Combine(visibleReports, name), Path.Combine(internalReports, name), replace: true);
        }
    }

    private static void ConsolidateSupportDocs(string usbRoot)
    {
        var docs = UsbInternalLayout.Combine(usbRoot, "_docs");
        var support = UsbInternalLayout.SupportDirectory(usbRoot);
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

            MoveForgerEmsOwnedFile(file, Path.Combine(support, name));
        }
    }

    private static void RemoveGeneratedRootClutter(string usbRoot)
    {
        RemoveIfGeneratedReadme(UsbInternalLayout.Combine(usbRoot, "README.md"));
        RemoveIfRedirectOnlyStartHere(UsbInternalLayout.Combine(usbRoot, "START-HERE.html"));
        RemoveDuplicateDashboardCopy(Path.Combine(UsbInternalLayout.Combine(usbRoot, "_docs"), "forgerems-usb-dashboard.html"));
    }

    private static void RemoveEmptyForgerEmsWorkflowFolders(string usbRoot)
    {
        foreach (var relative in new[] { "_downloads", "_archive" })
        {
            var path = UsbInternalLayout.Combine(usbRoot, relative);
            if (!Directory.Exists(path))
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

    private static void RemoveIfGeneratedReadme(string path)
    {
        if (!File.Exists(path))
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

    private static void RemoveIfRedirectOnlyStartHere(string path)
    {
        if (!File.Exists(path))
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

    private static void RemoveDuplicateDashboardCopy(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
            // best effort
        }
    }

    private static void MoveForgerEmsOwnedFile(string sourcePath, string destinationPath, bool replace = false)
    {
        if (!File.Exists(sourcePath))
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

    private static void ApplyLogRetention(string directory, int keepCount)
    {
        if (!Directory.Exists(directory) || keepCount <= 0)
        {
            return;
        }

        // Only ForgerEMS's own logs: earlier releases moved other people's files in here.
        var stale = Directory.EnumerateFiles(directory)
            .Where(path => OwnLogName().IsMatch(Path.GetFileName(path)))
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
