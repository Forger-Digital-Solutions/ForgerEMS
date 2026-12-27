using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgerEMS.Core.Rebuild;

namespace ForgerEMS.Core.Toolkit;

// A portable selection and a record of previously verified files.
// Ownership always comes from the destination's own ledger.
public sealed record ToolkitProfile(int Schema, string Version, string CatalogHash,
    string[] Categories, string[] VerifiedDestinations)
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static string Fingerprint(ToolkitManifest manifest) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(manifest)));

    public static ToolkitProfile Capture(ToolkitManifest manifest, string[] selection, string root)
    {
        var ledger = OwnedFileLedger.Load(root);
        var verified = manifest.Items.Where(i => selection.Contains(i.CategoryId) &&
            ToolkitPaths.TryResolve(root, i.Destination, out var path, out _) &&
            ledger.Owns(i.Destination, new FileInfo(path))).Select(i => i.Destination).ToArray();
        return new(1, manifest.Version, Fingerprint(manifest), selection, verified);
    }

    public void Save(string path)
    {
        var resolved = ResolveSafeFilePath(path, out var directory, out var fileName);
        if (File.Exists(resolved) || Directory.Exists(resolved))
            throw new IOException($"Refused to overwrite existing path: '{resolved}'.");

        if (!ToolkitPaths.TryResolve(directory, $"{fileName}.{Guid.NewGuid():N}.tmp", out var temporary, out var error))
            throw new IOException(error);

        var staged = false;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(output, this, WriteOptions);
                output.Flush(flushToDisk: true);
            }

            if (!ToolkitPaths.TryResolve(directory, fileName, out _, out error))
                throw new IOException(error);

            File.Move(temporary, resolved, overwrite: false);
            staged = false;
        }
        finally
        {
            if (staged && ToolkitPaths.TryResolve(directory, Path.GetFileName(temporary), out _, out _))
                File.Delete(temporary);
        }
    }

    public static ToolkitProfile Read(string path, ToolkitManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidDataException("Profile path is empty.");

        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        var fileName = Path.GetFileName(full);
        var error = string.Empty;
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName) ||
            !ToolkitPaths.TryResolve(directory, fileName, out var resolved, out error))
            throw new InvalidDataException(string.IsNullOrWhiteSpace(error) ? "Unsafe profile path." : error);

        using var stream = File.OpenRead(resolved);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Profile exceeds 1 MiB.");
        var profile = JsonSerializer.Deserialize<ToolkitProfile>(stream, ReadOptions);
        if (profile is not { Schema: 1, Categories.Length: > 0, VerifiedDestinations: not null } ||
            profile.Version != manifest.Version || profile.CatalogHash != Fingerprint(manifest) ||
            profile.Categories.Any(string.IsNullOrWhiteSpace) ||
            profile.VerifiedDestinations.Any(string.IsNullOrWhiteSpace) ||
            profile.Categories.Distinct(StringComparer.Ordinal).Count() != profile.Categories.Length ||
            profile.VerifiedDestinations.Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.VerifiedDestinations.Length ||
            profile.Categories.Except(manifest.Categories.Select(c => c.Id)).Any() ||
            profile.VerifiedDestinations.Except(manifest.Items.Select(i => i.Destination)).Any())
            throw new InvalidDataException("Profile is invalid or belongs to another toolkit catalog.");
        return profile;
    }

    private static string ResolveSafeFilePath(string path, out string directory, out string fileName)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new IOException("Profile path is empty.");

        var full = Path.GetFullPath(path);
        directory = Path.GetDirectoryName(full) ?? string.Empty;
        fileName = Path.GetFileName(full);
        var error = string.Empty;
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName) ||
            !ToolkitPaths.TryResolve(directory, fileName, out var resolved, out error))
            throw new IOException(string.IsNullOrWhiteSpace(error) ? "Unsafe profile path." : error);

        return resolved;
    }
}

