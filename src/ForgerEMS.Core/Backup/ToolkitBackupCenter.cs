using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Core.Backup;

public sealed record BackupFileEntry(
    string RelativePath,
    long SizeBytes,
    string Sha256,
    string Kind);

public sealed record ToolkitBackupManifest(
    int Schema,
    string BackupId,
    DateTimeOffset CreatedUtc,
    string SourceVolumeHash,
    string CatalogVersion,
    string CuratedProfileId,
    string[] SelectedCategories,
    string[] SelectedDestinations,
    string CompressionMethod,
    string? CompressedArchiveFile,
    string? CompressedArchiveSha256,
    BackupFileEntry[] Entries,
    string SafetyNote);

public sealed record BackupHistoryEntry(
    string BackupId,
    DateTimeOffset CreatedUtc,
    string BackupDirectory,
    string CuratedProfileId,
    int FileCount,
    long TotalBytes,
    string CompressionMethod,
    string ManifestSha256);

public sealed record BackupVerificationResult(
    bool Valid,
    int CheckedFiles,
    IReadOnlyList<string> MissingFiles,
    IReadOnlyList<string> CorruptFiles,
    string Summary);

public sealed record BackupRestoreResult(
    bool Succeeded,
    int FilesRestored,
    int FilesSkippedUnowned,
    string[] RestoredCategories,
    string Summary);

public sealed record ToolkitMigrationResult(
    bool Succeeded,
    string BackupId,
    int FilesMigrated,
    int FilesSkippedUnowned,
    string Summary);

/// <summary>
/// Toolkit Backup and Recovery Center.
/// Backs up and restores ONLY ForgerEMS configuration, ownership ledgers, and verified ForgerEMS-owned
/// files — never raw disk sectors, partition tables, or unowned private user files.
/// Supports optional external zstd compression with verified SHA-256 integrity and ZIP fallback.
/// </summary>
public sealed class ToolkitBackupCenter
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string _backupsRoot;
    private readonly string _historyPath;

    public ToolkitBackupCenter(string backupsRoot)
    {
        _backupsRoot = backupsRoot ?? throw new ArgumentNullException(nameof(backupsRoot));
        _historyPath = Path.Combine(_backupsRoot, "backup-history.json");
    }

    public string BackupsRoot => _backupsRoot;

    public IReadOnlyList<BackupHistoryEntry> LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath)) return Array.Empty<BackupHistoryEntry>();
            return JsonSerializer.Deserialize<List<BackupHistoryEntry>>(File.ReadAllText(_historyPath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Array.Empty<BackupHistoryEntry>();
        }
    }

    public async Task<ToolkitBackupManifest> CreateBackupAsync(
        string sourceToolkitRoot,
        ToolkitManifest catalog,
        string curatedProfileId,
        string[] selectedCategories,
        bool includeOwnedFiles = true,
        bool preferZstdCompression = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (string.IsNullOrWhiteSpace(sourceToolkitRoot) || !Directory.Exists(sourceToolkitRoot))
            throw new IOException("Source toolkit folder does not exist.");
        if (HasSymlinkAncestor(sourceToolkitRoot))
            throw new IOException("Refused to back up from a symbolic link.");

        var backupId = $"bkp-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var backupDir = Path.Combine(_backupsRoot, backupId);
        var filesDir = Path.Combine(backupDir, "files");
        var committed = false;
        Directory.CreateDirectory(filesDir);

        try
        {
            // Capture portable profile and ownership ledger metadata.
            var profile = ToolkitProfile.Capture(catalog, selectedCategories, sourceToolkitRoot);
            var profilePath = Path.Combine(backupDir, "toolkit-profile.json");
            profile.Save(profilePath);

            var entries = new List<BackupFileEntry>
            {
                new("toolkit-profile.json", new FileInfo(profilePath).Length, OwnedFileLedger.Hash(profilePath), "config")
            };

            // Snapshot owned-files ledger if present and safe.
            if (ToolkitPaths.TryResolve(sourceToolkitRoot, OwnedFileLedger.RelativePath, out var ledgerSource, out _) &&
                File.Exists(ledgerSource))
            {
                var ledgerDest = Path.Combine(backupDir, "owned-files-ledger.json");
                File.Copy(ledgerSource, ledgerDest, overwrite: false);
                entries.Add(new("owned-files-ledger.json", new FileInfo(ledgerDest).Length, OwnedFileLedger.Hash(ledgerDest), "ledger"));
            }

            // Copy ONLY verified ForgerEMS-owned files (never private user files).
            var selectedDestinations = new List<string>();
            if (includeOwnedFiles)
            {
                var ledger = OwnedFileLedger.Load(sourceToolkitRoot);
                foreach (var item in catalog.Items.Where(i => selectedCategories.Contains(i.CategoryId)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!ToolkitPaths.TryResolve(sourceToolkitRoot, item.Destination, out var srcFile, out _) ||
                        !File.Exists(srcFile))
                    {
                        continue;
                    }

                    var info = new FileInfo(srcFile);
                    if (!ledger.Owns(item.Destination, info))
                    {
                        continue; // Strictly skip unowned / user-modified files!
                    }

                    var normalizedRel = item.Destination.Replace('\\', '/').Trim('/');
                    if (!ToolkitPaths.TryResolve(filesDir, normalizedRel, out var destFile, out _))
                    {
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
                    File.Copy(srcFile, destFile, overwrite: false);
                    var sha = OwnedFileLedger.Hash(destFile);
                    entries.Add(new($"files/{normalizedRel}", info.Length, sha, "owned-file"));
                    selectedDestinations.Add(item.Destination);
                }
            }

            // Optional compressed payload bundle (zstd via external CLI if requested & available, else lossless zip).
            var compression = "none";
            string? archiveFile = null;
            string? archiveSha = null;

            if (preferZstdCompression)
            {
                var zipStaging = Path.Combine(backupDir, "payload.zip");
                ZipFile.CreateFromDirectory(filesDir, zipStaging, CompressionLevel.NoCompression, includeBaseDirectory: false);
                var zstPath = Path.Combine(backupDir, "payload.zip.zst");
                if (await TryCompressWithZstdAsync(zipStaging, zstPath, cancellationToken).ConfigureAwait(false))
                {
                    File.Delete(zipStaging);
                    compression = "zstd";
                    archiveFile = "payload.zip.zst";
                    archiveSha = OwnedFileLedger.Hash(zstPath);
                }
                else
                {
                    // Fall back to standard compressed ZIP archive when zstd CLI is absent.
                    File.Delete(zipStaging);
                    ZipFile.CreateFromDirectory(filesDir, zipStaging, CompressionLevel.Optimal, includeBaseDirectory: false);
                    compression = "zip";
                    archiveFile = "payload.zip";
                    archiveSha = OwnedFileLedger.Hash(zipStaging);
                }
            }

            var manifest = new ToolkitBackupManifest(
                Schema: 1,
                BackupId: backupId,
                CreatedUtc: DateTimeOffset.UtcNow,
                SourceVolumeHash: StorageTelemetrySnapshot.ComputeIdentityHash(sourceToolkitRoot),
                CatalogVersion: catalog.Version,
                CuratedProfileId: curatedProfileId,
                SelectedCategories: selectedCategories,
                SelectedDestinations: selectedDestinations.ToArray(),
                CompressionMethod: compression,
                CompressedArchiveFile: archiveFile,
                CompressedArchiveSha256: archiveSha,
                Entries: entries.ToArray(),
                SafetyNote: "Contains ForgerEMS configuration, ownership ledger, and verified ForgerEMS-owned files only. No raw sectors or private user files.");

            var manifestPath = Path.Combine(backupDir, "backup-manifest.json");
            var manifestJson = JsonSerializer.Serialize(manifest, WriteOptions);
            StorageTelemetryHistoryStore.SaveAtomic(manifestPath, manifestJson, overwrite: false);
            committed = true;

            var history = LoadHistory().ToList();
            history.Insert(0, new BackupHistoryEntry(
                BackupId: backupId,
                CreatedUtc: manifest.CreatedUtc,
                BackupDirectory: backupDir,
                CuratedProfileId: curatedProfileId,
                FileCount: entries.Count,
                TotalBytes: entries.Sum(e => e.SizeBytes),
                CompressionMethod: compression,
                ManifestSha256: OwnedFileLedger.Hash(manifestPath)));
            if (history.Count > 100) history.RemoveRange(100, history.Count - 100);
            StorageTelemetryHistoryStore.SaveAtomic(_historyPath, JsonSerializer.Serialize(history, WriteOptions), overwrite: true);

            return manifest;
        }
        finally
        {
            if (!committed)
            {
                try
                {
                    if (Directory.Exists(backupDir) && !UsbTargetSafety.IsLinkOrReparsePoint(backupDir))
                        Directory.Delete(backupDir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public static ToolkitBackupManifest LoadManifest(string backupDirectory)
    {
        if (!ToolkitPaths.TryResolve(backupDirectory, "backup-manifest.json", out var manifestPath, out var error))
            throw new InvalidDataException(error);

        var manifest = JsonSerializer.Deserialize<ToolkitBackupManifest>(File.ReadAllText(manifestPath), ReadOptions);
        if (manifest is not { Schema: 1, Entries: not null, SelectedCategories.Length: > 0 })
            throw new InvalidDataException("Invalid or unsupported backup manifest.");

        return manifest;
    }

    public static BackupVerificationResult VerifyBackup(string backupDirectory)
    {
        ToolkitBackupManifest manifest;
        try
        {
            manifest = LoadManifest(backupDirectory);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return new BackupVerificationResult(false, 0, Array.Empty<string>(), [ex.Message], $"Backup manifest unreadable: {ex.Message}");
        }

        var missing = new List<string>();
        var corrupt = new List<string>();
        var checkedCount = 0;

        if (!manifest.Entries.Any(e => string.Equals(e.RelativePath, "toolkit-profile.json", StringComparison.Ordinal)))
        {
            corrupt.Add("toolkit-profile.json is missing from manifest entries.");
        }

        foreach (var entry in manifest.Entries)
        {
            if (!ToolkitPaths.TryResolve(backupDirectory, entry.RelativePath, out var fullPath, out var error))
            {
                corrupt.Add($"{entry.RelativePath}: {error}");
                continue;
            }

            if (!File.Exists(fullPath))
            {
                missing.Add(entry.RelativePath);
                continue;
            }

            checkedCount++;
            var actual = OwnedFileLedger.Hash(fullPath);
            if (!FixedTimeHashEquals(actual, entry.Sha256))
            {
                corrupt.Add($"{entry.RelativePath} (SHA-256 mismatch)");
            }
        }

        if (!string.IsNullOrWhiteSpace(manifest.CompressedArchiveFile))
        {
            if (!ToolkitPaths.TryResolve(backupDirectory, manifest.CompressedArchiveFile, out var archivePath, out var err) ||
                !File.Exists(archivePath))
            {
                missing.Add(manifest.CompressedArchiveFile);
            }
            else
            {
                checkedCount++;
                var actual = OwnedFileLedger.Hash(archivePath);
                if (!FixedTimeHashEquals(actual, manifest.CompressedArchiveSha256 ?? string.Empty))
                {
                    corrupt.Add($"{manifest.CompressedArchiveFile} (archive SHA-256 mismatch)");
                }
            }
        }

        var valid = missing.Count == 0 && corrupt.Count == 0;
        var summary = valid
            ? $"Verified {checkedCount} backup file(s) with matching SHA-256 checksums ({manifest.CompressionMethod})."
            : $"Verification failed: {missing.Count} missing, {corrupt.Count} corrupt.";
        return new BackupVerificationResult(valid, checkedCount, missing, corrupt, summary);
    }

    public static BackupRestoreResult RestoreToTarget(
        string backupDirectory,
        string targetToolkitRoot,
        ToolkitManifest catalog,
        bool restoreOwnedFiles = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var verification = VerifyBackup(backupDirectory);
        if (!verification.Valid)
        {
            return new BackupRestoreResult(false, 0, 0, Array.Empty<string>(),
                $"Restore refused: backup failed integrity verification ({verification.Summary}).");
        }

        if (string.IsNullOrWhiteSpace(targetToolkitRoot) || !Directory.Exists(targetToolkitRoot) ||
            HasSymlinkAncestor(targetToolkitRoot))
        {
            return new BackupRestoreResult(false, 0, 0, Array.Empty<string>(),
                "Target folder does not exist or traverses a symbolic link.");
        }

        if (IsProtectedRestoreRoot(targetToolkitRoot))
        {
            return new BackupRestoreResult(false, 0, 0, Array.Empty<string>(),
                $"Refused to restore toolkit into protected system folder '{targetToolkitRoot}'.");
        }

        var manifest = LoadManifest(backupDirectory);
        if (!ToolkitPaths.TryResolve(backupDirectory, "toolkit-profile.json", out var profilePath, out var profileErr))
        {
            return new BackupRestoreResult(false, 0, 0, Array.Empty<string>(), $"Restore refused: {profileErr}");
        }

        var profile = ToolkitProfile.Read(profilePath, catalog);

        var restored = 0;
        var skippedUnowned = 0;

        if (restoreOwnedFiles)
        {
            var destLedger = OwnedFileLedger.Load(targetToolkitRoot);
            foreach (var entry in manifest.Entries.Where(e => e.Kind == "owned-file"))
            {
                var relDest = entry.RelativePath.StartsWith("files/", StringComparison.Ordinal)
                    ? entry.RelativePath["files/".Length..]
                    : entry.RelativePath;

                if (!ToolkitPaths.TryResolve(backupDirectory, entry.RelativePath, out var srcPath, out _) ||
                    !ToolkitPaths.TryResolve(targetToolkitRoot, relDest, out var dstPath, out _))
                {
                    skippedUnowned++;
                    continue;
                }

                if (File.Exists(dstPath) && !destLedger.Owns(relDest, new FileInfo(dstPath)))
                {
                    // Never overwrite user-created or externally modified files!
                    skippedUnowned++;
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
                var tmp = dstPath + $".{Guid.NewGuid():N}.tmp";
                var staged = false;
                try
                {
                    File.Copy(srcPath, tmp, overwrite: false);
                    staged = true;
                    File.Move(tmp, dstPath, overwrite: true);
                    staged = false;
                    destLedger.Record(relDest, dstPath, entry.Sha256);
                    restored++;
                }
                finally
                {
                    if (staged && File.Exists(tmp)) File.Delete(tmp);
                }
            }

            if (restored > 0) destLedger.Save();
        }

        return new BackupRestoreResult(
            Succeeded: true,
            FilesRestored: restored,
            FilesSkippedUnowned: skippedUnowned,
            RestoredCategories: profile.Categories,
            Summary: $"Restored {profile.Categories.Length} category selection(s) and {restored} verified ForgerEMS file(s) ({skippedUnowned} unowned destination file(s) preserved).");
    }

    public async Task<ToolkitMigrationResult> MigrateToolkitAsync(
        string sourceRoot,
        string destinationRoot,
        ToolkitManifest catalog,
        string curatedProfileId,
        string[] selectedCategories,
        bool preferZstd = false,
        CancellationToken cancellationToken = default)
    {
        if (IsProtectedRestoreRoot(destinationRoot))
        {
            return new ToolkitMigrationResult(false, string.Empty, 0, 0,
                $"Refused to migrate toolkit into protected system folder '{destinationRoot}'.");
        }

        var fullSrc = Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullDst = Path.GetFullPath(destinationRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(fullSrc, fullDst, StringComparison.OrdinalIgnoreCase))
        {
            return new ToolkitMigrationResult(false, string.Empty, 0, 0, "Source and destination folders must be different.");
        }

        var backup = await CreateBackupAsync(sourceRoot, catalog, curatedProfileId, selectedCategories,
            includeOwnedFiles: true, preferZstdCompression: preferZstd, cancellationToken).ConfigureAwait(false);
        var backupDir = Path.Combine(_backupsRoot, backup.BackupId);
        var restore = RestoreToTarget(backupDir, destinationRoot, catalog, restoreOwnedFiles: true);
        return new ToolkitMigrationResult(
            restore.Succeeded,
            backup.BackupId,
            restore.FilesRestored,
            restore.FilesSkippedUnowned,
            restore.Succeeded
                ? $"Migrated via verified backup {backup.BackupId}: {restore.Summary}"
                : $"Migration stopped: {restore.Summary}");
    }

    public static async Task<bool> IsZstdAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            var start = new ProcessStartInfo("zstd")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("--version");
            using var proc = Process.Start(start);
            if (proc is null) return false;
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
                return proc.ExitCode == 0;
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return false;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<bool> TryCompressWithZstdAsync(string sourceFile, string destZst, CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(2));
            var start = new ProcessStartInfo("zstd")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-q");
            start.ArgumentList.Add("-3");
            start.ArgumentList.Add("-f");
            start.ArgumentList.Add("-o");
            start.ArgumentList.Add(destZst);
            start.ArgumentList.Add(sourceFile);

            using var proc = Process.Start(start);
            if (proc is null) return false;
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
                return proc.ExitCode == 0 && File.Exists(destZst);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                if (cancellationToken.IsCancellationRequested) throw;
                return false;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool HasSymlinkAncestor(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        for (var dir = new DirectoryInfo(full); dir is not null; dir = dir.Parent)
        {
            if (UsbTargetSafety.IsLinkOrReparsePoint(dir.FullName)) return true;
        }

        return false;
    }

    private static bool IsProtectedRestoreRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        var trimmed = path.Trim();
        if (trimmed.StartsWith('/'))
        {
            return UsbTargetSafety.IsProtectedUnixMountPoint(trimmed);
        }

        var full = Path.GetFullPath(trimmed).TrimEnd('\\', '/');
        var systemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\', '/');
        if (full.Length == 2 && full[1] == ':' &&
            (full.Equals("C:", StringComparison.OrdinalIgnoreCase) ||
             full.Equals(systemDrive, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(winDir) &&
            (full.Equals(winDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
             full.StartsWith(winDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static bool FixedTimeHashEquals(string actual, string expected)
    {
        var a = (actual ?? string.Empty).Trim();
        var b = (expected ?? string.Empty).Trim();
        if (a.Length != 64 || b.Length != 64 || !a.All(Uri.IsHexDigit) || !b.All(Uri.IsHexDigit))
            return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a), Convert.FromHexString(b));
    }
}
