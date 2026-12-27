using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Core.Toolkit;

public sealed record CuratedToolkitProfile(
    string Id,
    string DisplayName,
    string Description,
    string[] CategoryIds,
    string[] KeywordTags,
    bool IncludeAllCategoryItems);

public sealed record ToolkitStoragePlan(
    int SelectedItemCount,
    int ManagedDownloadCount,
    int AlreadyVerifiedCount,
    long EstimatedRequiredBytes,
    long AlreadyOnDriveBytes,
    long AdditionalNeededBytes,
    long SafetyMarginBytes,
    long? AvailableFreeBytes,
    bool FitsWithMargin);

public sealed record ComponentInspectionDetail(
    ToolkitItem Item,
    ToolkitItemState State,
    bool ExistsOnDrive,
    bool OwnedByForgerEms,
    long SizeBytes,
    string? ObservedSha256,
    string? RecordedSha256,
    bool CachedLocally,
    string StatusNote);

public sealed record ComponentRemovalResult(bool Removed, string Message);

/// <summary>
/// 10 curated technician toolkit profiles mapped cleanly onto verified official catalog entries.
/// No unauthorized commercial software or copyrighted OS images are bundled.
/// </summary>
public static class CuratedToolkitProfiles
{
    public static readonly IReadOnlyList<CuratedToolkitProfile> All =
    [
        new("general-emergency", "General Emergency Maintenance",
            "Core USB boot layout, rescue Linux tools, core diagnostics, and OEM support shortcuts.",
            ["core", "diagnostics", "linux-rescue", "oem-tools"],
            ["ventoy", "rufus", "systemrescue", "gparted", "testdisk", "memtest", "smartmontools", "crystaldisk"],
            IncludeAllCategoryItems: true),

        new("windows-recovery", "Windows Recovery",
            "Core USB layout, official Windows recovery links, OEM driver shortcuts, and Windows repair utilities.",
            ["core", "windows", "oem-tools"],
            ["windows", "rufus", "ventoy", "hiren", "ddu", "net", "driver", "recovery"],
            IncludeAllCategoryItems: true),

        new("linux-recovery", "Linux Recovery",
            "Core layout plus live Linux rescue distributions, partitioning, GRUB repair, and data recovery tools.",
            ["core", "linux-rescue"],
            ["systemrescue", "gparted", "debian", "grub", "ubuntu", "fedora", "arch", "rescuezilla", "clonezilla", "testdisk"],
            IncludeAllCategoryItems: true),

        new("storage-diagnostics", "Storage Diagnostics",
            "SMART, NVMe, USB, partition, and disk health utilities from verified official publishers.",
            ["core", "diagnostics"],
            ["disk", "smart", "nvme", "crystal", "hddscan", "seatools", "magician", "wd ", "crucial", "sandisk", "gparted", "rufus", "ventoy", "usb"],
            IncludeAllCategoryItems: false),

        new("hardware-diagnostics", "Hardware Diagnostics",
            "CPU, GPU, thermal, motherboard, and OEM hardware inspection utilities.",
            ["core", "diagnostics", "oem-tools"],
            ["hardware", "cpu-z", "hwinfo", "gpu", "sensor", "intel", "amd", "nvidia", "dell", "lenovo", "hp", "asus", "msi", "surface"],
            IncludeAllCategoryItems: false),

        new("memory-diagnostics", "Memory Diagnostics",
            "Bootable RAM validation tools (MemTest86+, MemTest86 UEFI) and rescue environments.",
            ["core", "diagnostics", "linux-rescue"],
            ["memtest", "memory", "systemrescue"],
            IncludeAllCategoryItems: false),

        new("network-diagnostics", "Network Diagnostics",
            "Packet analysis, port inspection, SSH/SFTP utilities, and official Ethernet/Wi-Fi driver shortcuts.",
            ["core", "diagnostics", "oem-tools"],
            ["network", "wireshark", "nmap", "putty", "winscp", "angry ip", "ip scanner", "ethernet", "realtek", "intel ethernet", "wifi", "wireless"],
            IncludeAllCategoryItems: false),

        new("backup-recovery", "Backup and Recovery",
            "Disk imaging, partition recovery, file carving, and safe backup utilities (Clonezilla, Rescuezilla, TestDisk/PhotoRec).",
            ["core", "diagnostics", "linux-rescue"],
            ["clonezilla", "rescuezilla", "testdisk", "photorec", "recuva", "recovery", "backup", "macrium", "gparted", "systemrescue"],
            IncludeAllCategoryItems: false),

        new("advanced-it-technician", "Advanced IT Technician",
            "Complete cross-platform technician suite spanning Windows, Linux rescue, diagnostics, and OEM drivers.",
            ["core", "windows", "linux-rescue", "diagnostics", "oem-tools"],
            Array.Empty<string>(),
            IncludeAllCategoryItems: true),

        new("custom", "Custom Toolkit",
            "Start with the required core layout and pick individual components manually.",
            ["core"],
            Array.Empty<string>(),
            IncludeAllCategoryItems: false)
    ];

    public static CuratedToolkitProfile Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static IReadOnlyList<ToolkitItem> ResolveItems(ToolkitManifest manifest, CuratedToolkitProfile profile)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(profile);

        if (profile.Id == "custom")
        {
            return manifest.Items.Where(i => i.CategoryId == ToolkitCategories.Core).ToArray();
        }

        var selected = new List<ToolkitItem>();
        var catSet = new HashSet<string>(profile.CategoryIds, StringComparer.OrdinalIgnoreCase);

        foreach (var item in manifest.Items)
        {
            if (item.CategoryId == ToolkitCategories.Core)
            {
                selected.Add(item);
                continue;
            }

            if (profile.IncludeAllCategoryItems && catSet.Contains(item.CategoryId))
            {
                selected.Add(item);
                continue;
            }

            if (profile.KeywordTags.Length > 0)
            {
                var haystack = $"{item.Name} {item.Destination} {item.Family} {item.CategoryId}".ToLowerInvariant();
                if (profile.KeywordTags.Any(tag => haystack.Contains(tag, StringComparison.OrdinalIgnoreCase)))
                {
                    selected.Add(item);
                }
            }
        }

        return selected.DistinctBy(i => i.Destination, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

/// <summary>
/// Toolkit Manager 3.0 per-component catalog filtering, storage planning, verification,
/// and ledger-verified safe single-component removal.
/// </summary>
public static class ToolkitComponentManager
{
    public const long DefaultSafetyMarginBytes = 256L * 1024 * 1024;
    private const long EstimatedDefaultManagedItemBytes = 32L * 1024 * 1024;
    private const long EstimatedShortcutBytes = 4096;

    public static IReadOnlyList<ToolkitItem> Filter(
        IEnumerable<ToolkitItem> items,
        string? searchQuery = null,
        string? categoryId = null,
        ToolkitItemKind? kind = null)
    {
        var query = (searchQuery ?? string.Empty).Trim();
        return items.Where(item =>
        {
            if (!string.IsNullOrWhiteSpace(categoryId) &&
                !string.Equals(categoryId, "all", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (kind is ToolkitItemKind k && item.Kind != k)
            {
                return false;
            }

            if (query.Length > 0 &&
                !item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Destination.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Family.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.CategoryId.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }).ToArray();
    }

    public static ToolkitStoragePlan CalculateStoragePlan(
        IReadOnlyCollection<ToolkitItem> selectedItems,
        string? driveRoot,
        long? availableFreeBytes = null,
        long safetyMarginBytes = DefaultSafetyMarginBytes)
    {
        ArgumentNullException.ThrowIfNull(selectedItems);
        var managedCount = 0;
        var verifiedCount = 0;
        long requiredBytes = 0;
        long onDriveBytes = 0;

        OwnedFileLedger? ledger = !string.IsNullOrWhiteSpace(driveRoot) && Directory.Exists(driveRoot)
            ? OwnedFileLedger.Load(driveRoot)
            : null;

        foreach (var item in selectedItems)
        {
            if (item.Kind == ToolkitItemKind.ManagedFile) managedCount++;
            long estimate = item.Kind == ToolkitItemKind.ManagedFile ? EstimatedDefaultManagedItemBytes : EstimatedShortcutBytes;

            if (!string.IsNullOrWhiteSpace(driveRoot) &&
                ToolkitPaths.TryResolve(driveRoot, item.Destination, out var fullPath, out _) &&
                File.Exists(fullPath) &&
                !UsbTargetSafety.IsLinkOrReparsePoint(fullPath))
            {
                var info = new FileInfo(fullPath);
                estimate = Math.Max(info.Length, 1);
                onDriveBytes += info.Length;
                if (ledger is not null && ledger.Owns(item.Destination, info))
                {
                    verifiedCount++;
                }
            }

            requiredBytes += estimate;
        }

        var additional = Math.Max(0, requiredBytes - onDriveBytes);
        var fits = availableFreeBytes is null || availableFreeBytes.Value >= additional + safetyMarginBytes;
        return new ToolkitStoragePlan(
            SelectedItemCount: selectedItems.Count,
            ManagedDownloadCount: managedCount,
            AlreadyVerifiedCount: verifiedCount,
            EstimatedRequiredBytes: requiredBytes,
            AlreadyOnDriveBytes: onDriveBytes,
            AdditionalNeededBytes: additional,
            SafetyMarginBytes: safetyMarginBytes,
            AvailableFreeBytes: availableFreeBytes,
            FitsWithMargin: fits);
    }

    public static ComponentInspectionDetail InspectComponent(
        string driveRoot,
        ToolkitItem item,
        VerificationStore? verificationStore = null,
        ToolkitDownloadCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!ToolkitPaths.TryResolve(driveRoot, item.Destination, out var fullPath, out var error))
        {
            return new ComponentInspectionDetail(item, ToolkitItemState.Blocked, false, false, 0, null, null, false, error);
        }

        var record = verificationStore?.Find(driveRoot, item.Destination);
        var cachedLocally = record is not null && cache is not null && cache.HasVerified(record.Sha256);

        if (!File.Exists(fullPath))
        {
            var missingState = item.Kind == ToolkitItemKind.ManagedFile
                ? ToolkitItemState.Missing
                : ToolkitItemState.ShortcutMissing;
            return new ComponentInspectionDetail(item, missingState, false, false, 0, null, record?.Sha256, cachedLocally,
                cachedLocally ? "Missing on drive (verified copy available in local cache)." : "Not present on drive.");
        }

        var info = new FileInfo(fullPath);
        var ledger = OwnedFileLedger.Load(driveRoot);
        var owned = ledger.Owns(item.Destination, info);

        if (item.Kind != ToolkitItemKind.ManagedFile)
        {
            return new ComponentInspectionDetail(item, ToolkitItemState.ShortcutPresent, true, owned, info.Length, null, null, false,
                owned ? "Verified ForgerEMS shortcut." : "Present (user-created or modified shortcut).");
        }

        var observedHash = OwnedFileLedger.Hash(fullPath);
        if (record is not null)
        {
            var matches = string.Equals(observedHash, record.Sha256, StringComparison.OrdinalIgnoreCase);
            return new ComponentInspectionDetail(
                item,
                matches ? ToolkitItemState.Verified : ToolkitItemState.Damaged,
                true,
                owned,
                info.Length,
                observedHash,
                record.Sha256,
                cache?.HasVerified(record.Sha256) ?? false,
                matches ? "SHA-256 verified against recorded download." : "SHA-256 mismatch — component is damaged or modified.");
        }

        return new ComponentInspectionDetail(item, ToolkitItemState.Unverified, true, owned, info.Length, observedHash, null,
            cache?.HasVerified(observedHash) ?? false,
            owned ? "Present and owned by ForgerEMS ledger." : "Present on drive, not recorded by ForgerEMS.");
    }

    /// <summary>
    /// Safely removes a single component ONLY if the OwnedFileLedger proves byte-for-byte that ForgerEMS wrote it.
    /// User-created or modified files are never deleted.
    /// </summary>
    public static ComponentRemovalResult RemoveOwnedComponent(
        string driveRoot,
        ToolkitItem item,
        VerificationStore? verificationStore = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!ToolkitPaths.TryResolve(driveRoot, item.Destination, out var fullPath, out var error))
        {
            return new ComponentRemovalResult(false, $"Refused removal: {error}");
        }

        if (!File.Exists(fullPath))
        {
            return new ComponentRemovalResult(false, $"{item.Name} is not present on the drive.");
        }

        var info = new FileInfo(fullPath);
        var ledger = OwnedFileLedger.Load(driveRoot);
        if (!ledger.Owns(item.Destination, info))
        {
            return new ComponentRemovalResult(false,
                $"Refused to remove {item.Name}: file is not owned byte-for-byte by ForgerEMS (user data preserved).");
        }

        File.Delete(fullPath);
        ledger.Forget(item.Destination);
        ledger.Save();
        verificationStore?.Remove(driveRoot, item.Destination);
        return new ComponentRemovalResult(true, $"Safely removed ForgerEMS-owned component: {item.Name}.");
    }
}

public sealed record ResumableDownloadResult(
    bool Succeeded,
    bool UsedCache,
    bool ResumedFromPartial,
    long BytesWritten,
    string? VerifiedPath,
    string? ActualSha256,
    string Message);

/// <summary>
/// Content-addressed local download cache with HTTP Range resumable transfers.
/// Partial transfers are never trusted until the complete file matches the expected SHA-256.
/// </summary>
public sealed class ToolkitDownloadCache
{
    private readonly string _cacheRoot;

    public ToolkitDownloadCache(string cacheRoot)
    {
        _cacheRoot = cacheRoot ?? throw new ArgumentNullException(nameof(cacheRoot));
    }

    public string CacheRoot => _cacheRoot;

    public bool HasVerified(string? sha256)
    {
        if (!TryNormalizeSha256(sha256, out var hex)) return false;
        var path = VerifiedPath(hex);
        return File.Exists(path) && !UsbTargetSafety.IsLinkOrReparsePoint(path);
    }

    public bool TryCopyVerifiedTo(string expectedSha256, string destinationRoot, string relativeDestination, out string detail)
    {
        detail = string.Empty;
        if (!TryNormalizeSha256(expectedSha256, out var hex))
        {
            detail = "Invalid SHA-256 format.";
            return false;
        }

        if (HasSymlinkInCachePath(_cacheRoot))
        {
            detail = "Refused to read from a symbolic-link download cache.";
            return false;
        }

        var cached = VerifiedPath(hex);
        if (!File.Exists(cached) || UsbTargetSafety.IsLinkOrReparsePoint(cached))
        {
            detail = "Artifact is not in the local download cache.";
            return false;
        }

        var actual = OwnedFileLedger.Hash(cached);
        if (!FixedTimeHexEquals(actual, hex))
        {
            TryDelete(cached);
            detail = "Cached file failed SHA-256 re-verification and was purged.";
            return false;
        }

        if (!ToolkitPaths.TryResolve(destinationRoot, relativeDestination, out var resolved, out var pathError))
        {
            detail = pathError;
            return false;
        }

        var ledger = OwnedFileLedger.Load(destinationRoot);
        if (File.Exists(resolved) && !ledger.Owns(relativeDestination, new FileInfo(resolved)))
        {
            detail = "Refused to overwrite existing user-owned or externally modified file at destination.";
            return false;
        }

        var dir = Path.GetDirectoryName(resolved)!;
        Directory.CreateDirectory(dir);
        var temp = resolved + $".{Guid.NewGuid():N}.tmp";
        var staged = false;
        try
        {
            File.Copy(cached, temp, overwrite: false);
            staged = true;
            if (!ToolkitPaths.TryResolve(destinationRoot, relativeDestination, out _, out pathError))
            {
                detail = pathError;
                return false;
            }

            File.Move(temp, resolved, overwrite: true);
            staged = false;
            ledger.Record(relativeDestination, resolved, hex);
            ledger.Save();
            detail = "Restored SHA-256 verified file from local download cache.";
            return true;
        }
        finally
        {
            if (staged) TryDelete(temp);
        }
    }

    public async Task<ResumableDownloadResult> DownloadWithResumeAsync(
        HttpClient client,
        Uri uri,
        string expectedSha256,
        long maxBytes = 8L * 1024 * 1024 * 1024,
        IProgress<long>? bytesProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(uri);

        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
        {
            return new(false, false, false, 0, null, null, "Only HTTPS downloads are permitted.");
        }

        if (!TryNormalizeSha256(expectedSha256, out var hex))
        {
            return new(false, false, false, 0, null, null, "Expected SHA-256 must be 64 hexadecimal characters.");
        }

        if (HasSymlinkInCachePath(_cacheRoot))
        {
            return new(false, false, false, 0, null, null, "Refused to write to a symbolic-link download cache.");
        }

        Directory.CreateDirectory(_cacheRoot);
        var finalPath = VerifiedPath(hex);
        if (UsbTargetSafety.IsLinkOrReparsePoint(finalPath))
        {
            return new(false, false, false, 0, null, null, "Refused to use a symbolic-link cache artifact.");
        }

        if (File.Exists(finalPath))
        {
            var cachedHash = OwnedFileLedger.Hash(finalPath);
            if (FixedTimeHexEquals(cachedHash, hex))
            {
                return new(true, UsedCache: true, ResumedFromPartial: false, new FileInfo(finalPath).Length,
                    finalPath, cachedHash, "Served verified artifact from local download cache.");
            }

            TryDelete(finalPath);
        }

        var partPath = Path.Combine(_cacheRoot, hex + ".part");
        var metaPath = Path.Combine(_cacheRoot, hex + ".part.json");
        if (UsbTargetSafety.IsLinkOrReparsePoint(partPath) || UsbTargetSafety.IsLinkOrReparsePoint(metaPath))
        {
            return new(false, false, false, 0, null, null, "Refused to write through a symbolic link in the download cache.");
        }

        long existingBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        string? savedEtag = ReadSavedEtag(metaPath);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existingBytes > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingBytes, null);
            if (!string.IsNullOrWhiteSpace(savedEtag))
            {
                request.Headers.TryAddWithoutValidation("If-Range", savedEtag);
            }
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return new(false, false, false, existingBytes, null, null, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        var resumed = false;
        FileMode mode;
        if (existingBytes > 0 && response.StatusCode == HttpStatusCode.PartialContent &&
            response.Content.Headers.ContentRange is { From: long from } && from == existingBytes)
        {
            resumed = true;
            mode = FileMode.Append;
        }
        else
        {
            existingBytes = 0;
            mode = FileMode.Create;
        }

        var responseEtag = response.Headers.ETag?.ToString();
        if (!string.IsNullOrWhiteSpace(responseEtag))
        {
            StorageTelemetryHistoryStore.SaveAtomic(metaPath, JsonSerializer.Serialize(new PartMetadata(responseEtag)), overwrite: true);
        }

        long totalWritten = existingBytes;
        var exceededLimit = false;
        try
        {
            await using var remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var local = new FileStream(partPath, mode, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buf = new byte[81920];
            int read;
            while ((read = await remote.ReadAsync(buf.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                totalWritten += read;
                if (totalWritten > maxBytes)
                {
                    exceededLimit = true;
                    throw new IOException($"Download exceeded maximum allowed size ({maxBytes:N0} bytes).");
                }

                await local.WriteAsync(buf.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                bytesProgress?.Report(totalWritten);
            }

            await local.FlushAsync(cancellationToken).ConfigureAwait(false);
            local.Flush(flushToDisk: true);
        }
        catch when (exceededLimit)
        {
            TryDelete(partPath);
            TryDelete(metaPath);
            throw;
        }

        var actualHash = OwnedFileLedger.Hash(partPath);
        if (!FixedTimeHexEquals(actualHash, hex))
        {
            TryDelete(partPath);
            TryDelete(metaPath);
            return new(false, false, resumed, totalWritten, null, actualHash,
                $"SHA-256 mismatch after download (expected {hex[..12]}…, got {actualHash[..12]}…). Partial file removed.");
        }

        if (UsbTargetSafety.IsLinkOrReparsePoint(finalPath))
        {
            TryDelete(partPath);
            TryDelete(metaPath);
            return new(false, false, resumed, totalWritten, null, null, "Refused to overwrite symbolic-link cache artifact.");
        }

        File.Move(partPath, finalPath, overwrite: true);
        TryDelete(metaPath);
        return new(true, UsedCache: false, ResumedFromPartial: resumed, totalWritten, finalPath, actualHash,
            resumed ? "Resumed download completed and passed SHA-256 verification." : "Download completed and passed SHA-256 verification.");
    }

    public (int VerifiedFiles, long TotalBytes) GetCacheSummary()
    {
        if (!Directory.Exists(_cacheRoot)) return (0, 0);
        var files = Directory.GetFiles(_cacheRoot, "*.bin");
        return (files.Length, files.Sum(f => new FileInfo(f).Length));
    }

    private string VerifiedPath(string hex) => Path.Combine(_cacheRoot, hex + ".bin");

    private static bool HasSymlinkInCachePath(string cacheRoot)
    {
        if (string.IsNullOrWhiteSpace(cacheRoot)) return true;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheRoot));
        for (var dir = new DirectoryInfo(full); dir is not null; dir = dir.Parent)
        {
            if (UsbTargetSafety.IsLinkOrReparsePoint(dir.FullName)) return true;
        }

        return false;
    }

    private static bool FixedTimeHexEquals(string actual, string expected)
    {
        if (!TryNormalizeSha256(actual, out var a) || !TryNormalizeSha256(expected, out var b))
            return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a), Convert.FromHexString(b));
    }

    private static bool TryNormalizeSha256(string? value, out string hex)
    {
        hex = (value ?? string.Empty).Trim().ToLowerInvariant();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit);
    }

    private static string? ReadSavedEtag(string metaPath)
    {
        try
        {
            if (!File.Exists(metaPath) || UsbTargetSafety.IsLinkOrReparsePoint(metaPath)) return null;
            return JsonSerializer.Deserialize<PartMetadata>(File.ReadAllText(metaPath))?.ETag;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private sealed record PartMetadata(string ETag);
}
