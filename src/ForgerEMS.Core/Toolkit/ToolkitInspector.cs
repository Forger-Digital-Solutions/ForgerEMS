using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ForgerEMS.Core.Toolkit;

public enum ToolkitItemState
{
    /// <summary>Managed file present and its SHA-256 matches the expected or recorded value.</summary>
    Verified,

    /// <summary>Managed file present, but there is nothing to check it against.</summary>
    Unverified,

    /// <summary>Managed file present and its SHA-256 does not match.</summary>
    Damaged,

    /// <summary>Managed file is not on the drive.</summary>
    Missing,

    /// <summary>Vendor shortcut is on the drive.</summary>
    ShortcutPresent,

    /// <summary>Vendor shortcut has not been added.</summary>
    ShortcutMissing,

    /// <summary>The manifest destination is unsafe for this drive.</summary>
    Blocked
}

public sealed record ToolkitItemHealth(ToolkitItem Item, ToolkitItemState State, long SizeBytes, string Detail);

public sealed record ToolkitHealthReport(IReadOnlyList<ToolkitItemHealth> Items, DateTimeOffset ScannedAt, bool FullVerify)
{
    public int Count(ToolkitItemState state) => Items.Count(item => item.State == state);

    public string Verdict
    {
        get
        {
            if (Items.Count == 0) return "Nothing selected";
            if (Count(ToolkitItemState.Damaged) > 0) return "Damaged files found";
            if (Count(ToolkitItemState.Missing) + Count(ToolkitItemState.ShortcutMissing) == 0)
            {
                return Count(ToolkitItemState.Unverified) > 0 ? "Complete, some files unverified" : "Complete";
            }

            return "Incomplete";
        }
    }
}

public static class ToolkitInspector
{
    /// <summary>
    /// Checks the selected categories against a drive. With <paramref name="fullVerify"/>
    /// every managed file is re-hashed; otherwise a record with unchanged size and
    /// modification time is trusted.
    /// </summary>
    public static async Task<ToolkitHealthReport> InspectAsync(
        ToolkitManifest manifest,
        string root,
        IReadOnlyCollection<string> categories,
        VerificationStore records,
        bool fullVerify = false,
        IProgress<(int Done, int Total, string Name)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var selected = manifest.Items
            .Where(item => categories.Contains(item.CategoryId, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var results = new List<ToolkitItemHealth>(selected.Count);

        foreach (var item in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report((results.Count, selected.Count, item.Name));
            results.Add(await InspectItemAsync(item, root, records, fullVerify, cancellationToken).ConfigureAwait(false));
        }

        return new ToolkitHealthReport(results, DateTimeOffset.Now, fullVerify);
    }

    private static async Task<ToolkitItemHealth> InspectItemAsync(
        ToolkitItem item,
        string root,
        VerificationStore records,
        bool fullVerify,
        CancellationToken cancellationToken)
    {
        if (!ToolkitPaths.TryResolve(root, item.Destination, out var path, out var error))
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Blocked, 0, error);
        }

        var file = new FileInfo(path);
        if (item.Kind == ToolkitItemKind.VendorShortcut)
        {
            return file.Exists
                ? new ToolkitItemHealth(item, ToolkitItemState.ShortcutPresent, file.Length, "Shortcut on drive")
                : new ToolkitItemHealth(item, ToolkitItemState.ShortcutMissing, 0, "Not added yet");
        }

        if (!file.Exists)
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Missing, 0, "Not downloaded");
        }

        var record = records.Find(root, item.Destination);
        if (!fullVerify && record is not null && record.Matches(file))
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Verified, file.Length,
                $"Verified {record.VerifiedUtc.LocalDateTime:d}; unchanged since");
        }

        var expected = record?.Sha256 ?? item.PinnedSha256;
        if (string.IsNullOrWhiteSpace(expected))
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Unverified, file.Length,
                "No recorded checksum for this file");
        }

        if (!fullVerify)
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Unverified, file.Length,
                "Changed or not yet checked. Run Full verify.");
        }

        string actual;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false))
                .ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolkitItemHealth(item, ToolkitItemState.Damaged, file.Length, $"Could not be read: {ex.Message}");
        }

        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            records.Remove(root, item.Destination);
            return new ToolkitItemHealth(item, ToolkitItemState.Damaged, file.Length, "SHA-256 does not match");
        }

        records.Save(root, item.Destination, VerificationRecord.For(file, actual));
        return new ToolkitItemHealth(item, ToolkitItemState.Verified, file.Length, "SHA-256 matches");
    }
}
