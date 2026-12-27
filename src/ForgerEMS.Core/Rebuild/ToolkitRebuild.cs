using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using ForgerEMS.Core.Toolkit;

namespace ForgerEMS.Core.Rebuild;

/// <summary>A file ForgerEMS can show it wrote, and why.</summary>
public sealed record RebuildItem(string RelativePath, string Why, long SizeBytes, bool IsDownload)
{
    internal string? Digest { get; init; }
    internal DateTime LastWriteUtc { get; init; }
}

public sealed class RebuildPlan(IReadOnlyList<RebuildItem> items, IReadOnlyList<string> problems)
{
    public IReadOnlyList<RebuildItem> Items { get; } = items;
    public IReadOnlyList<string> Problems { get; } = problems;
    internal string? VerifiedRoot { get; init; }
}

public sealed record RebuildResult(int Removed, IReadOnlyList<string> Failed, bool DriveLost);

/// <summary>
/// "Rebuild toolkit only": removes what ForgerEMS put on a drive so that setup can write it
/// again. A file is removed only when its content or its recorded hash shows ForgerEMS wrote it,
/// or it is one of ForgerEMS's own temporary files or logs. Everything else stays, folders
/// included, and links are never followed.
/// </summary>
public static partial class ToolkitRebuild
{
    private const string PageMarker = "<title>ForgerEMS USB";
    private const string ReadmeMarker = "# ForgerEMS TechBench USB";

    private static readonly string[] Pages =
    {
        "README.html", "START-HERE.html", "_docs/start-here.html", "_docs/manual-media-guide.html",
        "_docs/latest-updates.html", "_docs/forgerems-usb-dashboard.html", "_reports/index.html", "_logs/index.html"
    };

    private static readonly string[] OwnReports =
    {
        "_reports/toolkit-health.json", "_reports/toolkit-health.md",
        "_forgerems/reports/toolkit-health.json", "_forgerems/reports/toolkit-health.md",
        "_forgerems/metadata/ForgerEMS-managed-download-result.json"
    };

    [GeneratedRegex(@"^(setup|update)_\d{8}_\d{6}\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex OwnLogName();

    private static bool HasLinkInAncestors(string root, out string linkPath)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        for (var ancestor = new DirectoryInfo(full); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(ancestor.FullName))
            {
                linkPath = ancestor.FullName;
                return true;
            }
        }

        linkPath = string.Empty;
        return false;
    }

    public static RebuildPlan Plan(string root, ToolkitManifest manifest, bool includeDownloads = false,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"The drive folder does not exist: {root}");
        }

        if (HasLinkInAncestors(root, out var linkPath))
        {
            return new RebuildPlan(
                Array.Empty<RebuildItem>(),
                new[] { $"'{linkPath}' is a symbolic link. ForgerEMS does not rebuild through links." });
        }

        if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsProtectedSystemDrive(
                new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo { RootPath = root }))
        {
            return new RebuildPlan(
                Array.Empty<RebuildItem>(),
                new[] { $"'{root}' is a protected system location and cannot be rebuilt." });
        }

        var items = new Dictionary<string, RebuildItem>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var ledger = OwnedFileLedger.Load(root);

        foreach (var (relative, why, isDownload) in Candidates(root, manifest, ledger, includeDownloads, problems))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (items.ContainsKey(relative))
            {
                continue;
            }

            if (!ToolkitPaths.TryResolve(root, relative, out var path, out var error))
            {
                problems.Add(error);
                continue;
            }

            try
            {
                var file = new FileInfo(path);
                if (file.Exists && !VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(path) && why(file) is { } reason)
                {
                    items[relative] = new RebuildItem(relative, reason, file.Length, isDownload)
                    {
                        Digest = isDownload ? ledger.RecordedDigest(relative) : OwnedFileLedger.Hash(path),
                        LastWriteUtc = file.LastWriteTimeUtc
                    };
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{relative}: {ex.Message}");
            }
        }

        return new RebuildPlan(
            items.Values.OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly(),
            problems.Distinct().ToList().AsReadOnly())
        {
            VerifiedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))
        };
    }

    /// <summary>
    /// Deletes what the plan lists. A file that changed since the plan was made is left alone, and
    /// a drive that goes away ends the run; running it again finishes the job.
    /// </summary>
    public static RebuildResult Apply(string root, RebuildPlan plan, CancellationToken cancellationToken = default) =>
        Apply(root, plan, beforeDelete: null, cancellationToken);

    internal static RebuildResult Apply(
        string root,
        RebuildPlan plan,
        Action<RebuildItem>? beforeDelete,
        CancellationToken cancellationToken = default)
    {
        if (HasLinkInAncestors(root, out var linkPath))
        {
            return new RebuildResult(0, new[] { $"'{linkPath}' is a symbolic link. ForgerEMS does not rebuild through links." }, DriveLost: false);
        }

        if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsProtectedSystemDrive(
                new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo { RootPath = root }))
        {
            return new RebuildResult(0, new[] { $"'{root}' is a protected system location and cannot be rebuilt." }, DriveLost: false);
        }

        if (plan.VerifiedRoot != Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))
        {
            return new RebuildResult(0, new[] { "The folder differs from the preview. Preview again." }, DriveLost: true);
        }

        var ledger = OwnedFileLedger.Load(root);
        var removed = 0;
        var forgotten = false;
        var failed = new List<string>();
        var driveLost = false;

        try
        {
            foreach (var item in plan.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(root))
                {
                    driveLost = true;
                    break;
                }

                if (!ToolkitPaths.TryResolve(root, item.RelativePath, out var path, out var error))
                {
                    failed.Add(error);
                    continue;
                }

                try
                {
                    beforeDelete?.Invoke(item);
                    var file = new FileInfo(path);
                    if (!file.Exists)
                    {
                        continue;
                    }

                    if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(path) ||
                        file.Length != item.SizeBytes ||
                        file.LastWriteTimeUtc != item.LastWriteUtc ||
                        !string.Equals(item.Digest, OwnedFileLedger.Hash(path), StringComparison.OrdinalIgnoreCase))
                    {
                        failed.Add($"{item.RelativePath}: changed since it was listed, so it was left alone.");
                        continue;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    file.Delete();
                    removed++;
                    ledger.Forget(item.RelativePath);
                    forgotten |= item.IsDownload;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add($"{item.RelativePath}: {ex.Message}");
                }
            }
        }
        finally
        {
            // Persist ownership removals even when cancelled mid-rebuild so the ledger stays truthful.
            if (forgotten && Directory.Exists(root))
            {
                try
                {
                    ledger.Save();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add($"{OwnedFileLedger.RelativePath}: {ex.Message}");
                }
            }
        }

        return new RebuildResult(removed, failed, DriveLost: driveLost || !Directory.Exists(root));
    }

    private static IEnumerable<(string Relative, Func<FileInfo, string?> Why, bool IsDownload)> Candidates(
        string root, ToolkitManifest manifest, OwnedFileLedger ledger, bool includeDownloads, List<string> problems)
    {
        foreach (var page in Pages)
        {
            yield return (page, file => Contains(file, PageMarker) ? "Page ForgerEMS generated" : null, false);
        }

        yield return ("README.md", file => StartsWith(file, ReadmeMarker) ? "Readme ForgerEMS generated" : null, false);

        foreach (var item in manifest.Items)
        {
            var destination = item.Destination.Replace('\\', '/');
            if (item.Kind == ToolkitItemKind.VendorShortcut)
            {
                yield return (destination, file => IsShortcutTo(file, item.Url) ? "Shortcut ForgerEMS wrote" : null, false);
                continue;
            }

            var folder = destination.Contains('/') ? destination[..(destination.LastIndexOf('/') + 1)] : string.Empty;
            var safeName = SafeFileName(item.Name);
            yield return ($"{folder}DOWNLOAD - {safeName}.url",
                file => IsShortcutTo(file, item.Url) ? "Shortcut ForgerEMS wrote" : null, false);
            yield return ($"_downloads/{safeName}.download", _ => "Unfinished download", false);
        }

        foreach (var readme in manifest.Readmes)
        {
            var body = Lines(readme.Body);
            yield return (readme.Destination.Replace('\\', '/'),
                file => file.Length < 64 * 1024 && Lines(File.ReadAllText(file.FullName)).SequenceEqual(body)
                    ? "Guide ForgerEMS wrote" : null, false);
        }

        // Driver guides open with "ForgerEMS "; a README of the user's own does not.
        Func<FileInfo, string?> guide = file => StartsWith(file, "ForgerEMS ") ? "Driver guide ForgerEMS wrote" : null;
        yield return ("Drivers/README.txt", guide, false);
        foreach (var folder in Subfolders(root, "Drivers", problems))
        {
            yield return ($"Drivers/{folder}/README.txt", guide, false);
        }

        foreach (var name in Files(root, "_forgerems/support", "ForgerEMS-*", problems))
        {
            yield return ($"_forgerems/support/{name}", _ => "ForgerEMS support file", false);
        }

        foreach (var folder in new[] { "_forgerems/logs", "_logs" })
        {
            foreach (var name in Files(root, folder, "*.log", problems).Where(n => OwnLogName().IsMatch(n)))
            {
                yield return ($"{folder}/{name}", _ => "ForgerEMS log", false);
            }
        }

        foreach (var report in OwnReports)
        {
            yield return (report, _ => "ForgerEMS report", false);
        }

        foreach (var name in Files(root, ".forgerems-drive-validator", "sample-*.bin", problems))
        {
            yield return ($".forgerems-drive-validator/{name}", _ => "Drive check temporary file", false);
        }

        foreach (var name in Files(root, string.Empty, ".forgerems-benchmark-*.tmp", problems))
        {
            yield return (name, _ => "Speed check temporary file", false);
        }

        if (includeDownloads)
        {
            foreach (var recorded in ledger.Paths.ToList())
            {
                yield return (recorded, file => ledger.Owns(recorded, file) ? "Downloaded by ForgerEMS" : null, true);
            }
        }
    }

    private static IEnumerable<string> Subfolders(string root, string relative, List<string> problems) =>
        Entries(root, relative, problems, path => Directory.EnumerateDirectories(path));

    private static IEnumerable<string> Files(string root, string relative, string pattern, List<string> problems) =>
        Entries(root, relative, problems, path => Directory.EnumerateFiles(path, pattern));

    private static IEnumerable<string> Entries(
        string root, string relative, List<string> problems, Func<string, IEnumerable<string>> list)
    {
        var path = root;
        if (relative.Length > 0 && !ToolkitPaths.TryResolve(root, relative, out path, out var error))
        {
            problems.Add(error);
            return Array.Empty<string>();
        }

        try
        {
            return Directory.Exists(path)
                ? list(path).Select(entry => Path.GetFileName(entry)).ToList()
                : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{relative}: {ex.Message}");
            return Array.Empty<string>();
        }
    }

    private static bool Contains(FileInfo file, string marker) =>
        file.Length < 4 * 1024 * 1024 && File.ReadAllText(file.FullName).Contains(marker, StringComparison.Ordinal);

    private static bool StartsWith(FileInfo file, string marker) =>
        file.Length < 64 * 1024 && File.ReadAllText(file.FullName).TrimStart().StartsWith(marker, StringComparison.Ordinal);

    /// <summary>Exactly the two lines ForgerEMS writes; a shortcut saved by a browser has more.</summary>
    private static bool IsShortcutTo(FileInfo file, string url)
    {
        if (file.Length > 4096)
        {
            return false;
        }

        var lines = Lines(File.ReadAllText(file.FullName));
        if (lines.Count != 2 || lines[0] != "[InternetShortcut]" || !lines[1].StartsWith("URL=", StringComparison.Ordinal))
        {
            return false;
        }

        var written = lines[1][4..];
        return string.Equals(written, url, StringComparison.Ordinal) ||
               (Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.Equals(written, uri.AbsoluteUri, StringComparison.Ordinal));
    }

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(line => line.TrimEnd('\r', ' ')).Where(line => line.Length > 0).ToList();

    private static string SafeFileName(string name) => Regex.Replace(name, "[\\\\/:*?\"<>|]+", "_").Trim();
}
