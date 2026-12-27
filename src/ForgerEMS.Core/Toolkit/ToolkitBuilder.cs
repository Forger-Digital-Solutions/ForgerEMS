using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Wpf.Services.Resources;

using ForgerEMS.Core.Rebuild;

namespace ForgerEMS.Core.Toolkit;

public sealed record ToolkitBuildResult(
    int FoldersCreated,
    int ReadmesWritten,
    int ShortcutsWritten,
    IReadOnlyList<string> Errors);

public enum ManagedDownloadOutcome
{
    Downloaded,
    AlreadyPresent,

    /// <summary>The vendor offers no verifiable download; a shortcut to the official page was added.</summary>
    ManualStepRequired,
    Failed
}

public sealed record ManagedDownloadReport(ToolkitItem Item, ManagedDownloadOutcome Outcome, string Detail);

/// <summary>
/// Writes a toolkit layout to a folder. It only adds: nothing is formatted, deleted or
/// overwritten.
/// </summary>
public static class ToolkitBuilder
{
    public static ToolkitBuildResult BuildLayout(
        ToolkitManifest manifest,
        string root,
        IReadOnlyCollection<string> categories,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"The toolkit folder does not exist: {root}");
        }

        bool Included(string category) => categories.Contains(category, StringComparer.OrdinalIgnoreCase);

        var folders = 0;
        var readmes = 0;
        var shortcuts = 0;
        var errors = new List<string>();

        foreach (var seed in manifest.SeedDirectories.Where(s => Included(ToolkitCategories.Resolve("", s, "", ""))))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempt(seed, path =>
            {
                if (Directory.Exists(path)) return;
                Directory.CreateDirectory(path);
                folders++;
            });
        }

        foreach (var readme in manifest.Readmes.Where(r => Included(r.CategoryId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(readme.Destination.Replace('\\', '/'));
            if (!extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Refused to write non-text readme: {readme.Destination}");
                continue;
            }

            Attempt(readme.Destination, path =>
            {
                if (File.Exists(path)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                CreateText(path, readme.Body, new UTF8Encoding(false));
                readmes++;
            });
        }

        foreach (var item in manifest.Items.Where(i => i.Kind == ToolkitItemKind.VendorShortcut && Included(i.CategoryId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempt(item.Destination, path =>
            {
                if (WriteShortcut(path, item.Url)) shortcuts++;
            });
        }

        return new ToolkitBuildResult(folders, readmes, shortcuts, errors);

        void Attempt(string relative, Action<string> write)
        {
            if (!ToolkitPaths.TryResolve(root, relative, out var path, out var error))
            {
                errors.Add(error);
                return;
            }

            try
            {
                write(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{relative}: {ex.Message}");
            }
        }
    }

    /// <summary>Writes a Windows/Linux readable .url shortcut. Existing files are kept.</summary>
    private static void CreateText(string path, string body, Encoding encoding)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        var created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(encoding.GetBytes(body));
                stream.Flush(true);
            }
            File.Move(temp, path, overwrite: false);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }

    public static bool WriteShortcut(string path, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"Only https shortcuts are written: {url}");
        }

        if (File.Exists(path))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        CreateText(path, $"[InternetShortcut]\r\nURL={uri.AbsoluteUri}\r\n", Encoding.ASCII);
        return true;
    }
}

/// <summary>Downloads managed files through the shared verified pipeline.</summary>
public sealed class ManagedToolkitDownloader
{
    private readonly ResourceCheckService _resources;
    private readonly ArtifactDownloadService _downloads;
    private readonly VerificationStore _records;

    public ManagedToolkitDownloader(
        ResourceCheckService resources,
        ArtifactDownloadService downloads,
        VerificationStore records)
    {
        _resources = resources;
        _downloads = downloads;
        _records = records;
    }

    public Task<ManagedDownloadReport> DownloadAsync(
        ToolkitItem item,
        string root,
        CancellationToken cancellationToken = default) =>
        DownloadAsync(item, root, updateExisting: false, cancellationToken);

    public async Task<ManagedDownloadReport> DownloadAsync(
        ToolkitItem item,
        string root,
        bool updateExisting,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task<bool>>? verifyTarget = null)
    {
        if (!ToolkitPaths.TryResolve(root, item.Destination, out var destination, out var error))
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, error);
        }

        var existsBefore = File.Exists(destination);
        if (existsBefore && !updateExisting)
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.AlreadyPresent,
                "Already on the drive. Use Full verify to check it.");
        }

        var resolutions = await _resources.CheckAsync(
            new ResourceCheckRequest { ResourceIds = new[] { item.ResourceId } },
            cancellationToken).ConfigureAwait(false);
        var resolution = resolutions.Count > 0 ? resolutions[0] : null;

        if (verifyTarget is not null && !await verifyTarget(cancellationToken).ConfigureAwait(false))
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, "Target changed during lookup.");
        if (resolution is null || resolution.State == ResourceResolutionState.RequiresUserAction)
        {
            return existsBefore
                ? new ManagedDownloadReport(item, ManagedDownloadOutcome.AlreadyPresent,
                    "Already on the drive (no automated update source listed; kept as is).")
                : ManualStep(item, root, resolution?.Reason ?? "No verified download source is listed for this item.");
        }

        if (!resolution.IsDownloadEligible)
        {
            return existsBefore
                ? new ManagedDownloadReport(item, ManagedDownloadOutcome.AlreadyPresent,
                    resolution.Reason ?? "Update metadata unavailable; kept existing file.")
                : new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                    resolution.Reason ?? "The download could not be verified, so nothing was downloaded.");
        }

        if (existsBefore)
        {
            try
            {
                var existingHash = ComputeSha256(destination);
                if (string.Equals(existingHash, resolution.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    _records.Save(root, item.Destination,
                        VerificationRecord.For(new FileInfo(destination), existingHash));
                    return new ManagedDownloadReport(item, ManagedDownloadOutcome.AlreadyPresent,
                        $"Already up to date (version {resolution.Version ?? "current"}, SHA-256 verified).");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                    $"Could not verify the existing file before updating: {ex.Message}");
            }
        }

        var stagingRelative = "_downloads/staging-" + Guid.NewGuid().ToString("N");
        if (!ToolkitPaths.TryResolve(root, stagingRelative, out var staging, out var stagingError))
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, stagingError);
        }

        string? keptFullPath = null;
        var replacedDestination = false;
        try
        {
            var result = await _downloads.DownloadAsync(
                new ArtifactDownloadService.ArtifactDownloadRequest
                {
                    RequestedId = item.ResourceId,
                    Version = resolution.Version ?? string.Empty,
                    Source = resolution.Descriptor.SourceUri,
                    ArtifactUri = new Uri(resolution.ArtifactUri!),
                    ExpectedSha256 = resolution.ExpectedSha256!,
                    ExpectedSizeBytes = resolution.SizeBytes,
                    AllowedHosts = AllowedHosts(resolution.Descriptor)
                },
                staging,
                cancellationToken).ConfigureAwait(false);

            if (verifyTarget is not null && !await verifyTarget(cancellationToken).ConfigureAwait(false))
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, "Target changed during download.");
            if (!result.VerifiedArtifactPresent)
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                    result.Reason ?? result.State.ToString());
            }

            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(destination))
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                    $"'{destination}' is a symbolic link. ForgerEMS does not write through links.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!ToolkitPaths.TryResolve(root, item.Destination, out _, out var changed) ||
                !ToolkitPaths.TryResolve(root, stagingRelative, out _, out changed))
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, changed);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var replaceOwned = false;
            var ledger = OwnedFileLedger.Load(root);
            string? keptRelative = null;

            if (File.Exists(destination))
            {
                var existingInfo = new FileInfo(destination);
                replaceOwned = ledger.Owns(item.Destination, existingInfo);
                if (!replaceOwned)
                {
                    if (!TryMoveFileAside(root, item.Destination, destination, out keptRelative, out keptFullPath, out var keepError))
                    {
                        return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, keepError);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!ToolkitPaths.TryResolve(root, item.Destination, out _, out changed))
                throw new IOException(changed);
            File.Move(result.FinalPath!, destination, overwrite: replaceOwned);
            replacedDestination = true;
            _records.Save(root, item.Destination,
                VerificationRecord.For(new FileInfo(destination), result.ActualSha256!.ToLowerInvariant()));
            // Recorded on the drive too, so Windows and Linux both know ForgerEMS put it there.
            ledger.Record(item.Destination, destination, result.ActualSha256!);
            ledger.Save();

            var detail = keptRelative is not null
                ? $"Updated to version {resolution.Version ?? "current"}, SHA-256 verified (previous file kept at {keptRelative})"
                : existsBefore
                    ? $"Updated to version {resolution.Version ?? "current"}, SHA-256 verified"
                    : $"Version {resolution.Version ?? "current"}, SHA-256 verified";

            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Downloaded, detail);
        }
        catch (OperationCanceledException)
        {
            TryRestoreKeptFile(replacedDestination, keptFullPath, destination);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UriFormatException)
        {
            TryRestoreKeptFile(replacedDestination, keptFullPath, destination);
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, ex.Message);
        }
        finally
        {
            if (ToolkitPaths.TryResolve(root, stagingRelative, out _, out _) &&
                (verifyTarget is null || await verifyTarget(CancellationToken.None).ConfigureAwait(false)))
                TryDelete(staging);
        }
    }

    private static void TryRestoreKeptFile(bool replacedDestination, string? keptFullPath, string destination)
    {
        if (!replacedDestination && !string.IsNullOrEmpty(keptFullPath) && File.Exists(keptFullPath) && !File.Exists(destination))
        {
            try
            {
                File.Move(keptFullPath, destination, overwrite: false);
            }
            catch (Exception rollbackEx) when (rollbackEx is IOException or UnauthorizedAccessException)
            {
                // Kept copy remains safely in _forgerems/kept-files if rollback cannot complete.
            }
        }
    }

    private static bool TryMoveFileAside(
        string root,
        string relativeDestination,
        string sourcePath,
        out string keptRelative,
        out string keptFullPath,
        out string error)
    {
        keptRelative = string.Empty;
        keptFullPath = string.Empty;
        var normalized = relativeDestination.Replace('\\', '/').Trim('/');
        var folder = normalized.Contains('/') ? normalized[..normalized.LastIndexOf('/')] : string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(normalized);
        var ext = Path.GetExtension(normalized);

        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var candidateName = attempt == 0 ? Path.GetFileName(normalized) : $"{fileName} ({attempt}){ext}";
            var candidateRelative = string.IsNullOrEmpty(folder)
                ? $"_forgerems/kept-files/{candidateName}"
                : $"_forgerems/kept-files/{folder}/{candidateName}";

            if (!ToolkitPaths.TryResolve(root, candidateRelative, out var candidatePath, out error))
            {
                return false;
            }

            if (File.Exists(candidatePath) || Directory.Exists(candidatePath))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(candidatePath)!);
            File.Move(sourcePath, candidatePath, overwrite: false);
            keptRelative = candidateRelative;
            keptFullPath = candidatePath;
            error = string.Empty;
            return true;
        }

        error = "Could not find a free filename inside _forgerems/kept-files to preserve your existing file.";
        return false;
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static ManagedDownloadReport ManualStep(ToolkitItem item, string root, string reason)
    {
        var normalized = item.Destination.Replace('\\', '/').Trim('/');
        var folder = normalized.Contains('/') ? normalized[..normalized.LastIndexOf('/')] + "/" : "";
        var safeName = string.Concat(item.Name.Select(c => "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim();
        if (ToolkitPaths.TryResolve(root, folder + "DOWNLOAD - " + safeName + ".url", out var shortcut, out _))
        {
            try
            {
                ToolkitBuilder.WriteShortcut(shortcut, item.Url);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, ex.Message);
            }
        }

        return new ManagedDownloadReport(item, ManagedDownloadOutcome.ManualStepRequired, reason);
    }

    private static List<string> AllowedHosts(ResourceDescriptor descriptor)
    {
        var hosts = new List<string>(descriptor.AllowedHosts);
        foreach (var value in new[] { descriptor.SourceUri, descriptor.BaseUrl })
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                hosts.Add(uri.Host);
            }
        }

        return hosts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(directory))
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover staging folders are harmless and removed on the next build.
        }
    }
}

public sealed record ToolkitMaintenanceResult(int TempItemsRemoved, int OldLogsRemoved, IReadOnlyList<string> Warnings);

/// <summary>
/// Cleans ForgerEMS-owned temporary files and rotates ForgerEMS-owned logs during toolkit updates,
/// leaving user files, user reports, and symbolic links untouched.
/// </summary>
public static partial class ToolkitMaintenance
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(setup|update)_\d{8}_\d{6}\.log$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex OwnLogName();

    public static ToolkitMaintenanceResult CleanTemporaryFilesAndRotateLogs(string root, int keepLogs = 10)
    {
        var tempRemoved = 0;
        var logsRemoved = 0;
        var warnings = new List<string>();

        if (!Directory.Exists(root) ||
            VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(root) ||
            VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsProtectedSystemDrive(
                new VentoyToolkitSetup.Wpf.Models.UsbTargetInfo { RootPath = root }))
        {
            return new ToolkitMaintenanceResult(0, 0, warnings);
        }

        // Remove leftover benchmark temporary files at drive root.
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, ".forgerems-benchmark-*.tmp"))
            {
                if (!VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(file))
                {
                    File.Delete(file);
                    tempRemoved++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Could not clear leftover benchmark temp files: {ex.Message}");
        }

        // Remove leftover unfinished downloads and staging directories under _downloads.
        if (ToolkitPaths.TryResolve(root, "_downloads", out var downloadsDir, out var downloadsError))
        {
            if (Directory.Exists(downloadsDir))
            {
                try
                {
                    foreach (var partial in Directory.EnumerateFiles(downloadsDir, "*.download"))
                    {
                        if (!VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(partial))
                        {
                            File.Delete(partial);
                            tempRemoved++;
                        }
                    }

                    foreach (var staging in Directory.EnumerateDirectories(downloadsDir, "staging-*"))
                    {
                        if (Guid.TryParseExact(Path.GetFileName(staging)["staging-".Length..], "N", out _) &&
                            !VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(staging) &&
                            !Directory.EnumerateFileSystemEntries(staging).Any())
                        {
                            Directory.Delete(staging, recursive: false);
                            tempRemoved++;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Could not clear unfinished downloads: {ex.Message}");
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(downloadsError))
        {
            warnings.Add(downloadsError);
        }

        // Remove leftover drive validator sample files safely without following links.
        if (ToolkitPaths.TryResolve(root, ".forgerems-drive-validator", out var validatorDir, out var validatorError))
        {
            if (Directory.Exists(validatorDir))
            {
                try
                {
                    foreach (var sample in Directory.EnumerateFiles(validatorDir, "sample-*.bin"))
                    {
                        if (!VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(sample))
                        {
                            File.Delete(sample);
                            tempRemoved++;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Could not clear leftover drive-validator temp files: {ex.Message}");
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(validatorError))
        {
            warnings.Add(validatorError);
        }

        // Rotate ForgerEMS's own setup/update logs only; unrelated logs and reports are preserved.
        if (keepLogs > 0)
        {
            foreach (var relative in new[] { "_forgerems/logs", "_logs" })
            {
                if (!ToolkitPaths.TryResolve(root, relative, out var logDir, out var logError))
                {
                    if (!string.IsNullOrWhiteSpace(logError))
                    {
                        warnings.Add(logError);
                    }

                    continue;
                }

                if (!Directory.Exists(logDir))
                {
                    continue;
                }

                try
                {
                    var stale = Directory.EnumerateFiles(logDir, "*.log")
                        .Where(path => OwnLogName().IsMatch(Path.GetFileName(path)) &&
                                       !VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(path))
                        .OrderByDescending(path =>
                        {
                            var name = Path.GetFileName(path);
                            var idx = name.IndexOf('_');
                            return idx >= 0 ? name[(idx + 1)..] : name;
                        }, StringComparer.OrdinalIgnoreCase)
                        .Skip(keepLogs)
                        .ToList();

                    foreach (var oldLog in stale)
                    {
                        File.Delete(oldLog);
                        logsRemoved++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Could not rotate logs in {relative}: {ex.Message}");
                }
            }
        }

        return new ToolkitMaintenanceResult(tempRemoved, logsRemoved, warnings);
    }
}
