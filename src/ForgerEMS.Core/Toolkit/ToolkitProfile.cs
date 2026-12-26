using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using ForgerEMS.Core.Rebuild;

namespace ForgerEMS.Core.Toolkit;

// A portable selection and a record of previously verified files.
// Ownership always comes from the destination's own ledger.
public sealed record ToolkitProfile(int Schema, string Version, string CatalogHash,
    string[] Categories, string[] VerifiedDestinations)
{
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
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, this, new JsonSerializerOptions { WriteIndented = true });
    }

    public static ToolkitProfile Read(string path, ToolkitManifest manifest)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Profile exceeds 1 MiB.");
        var profile = JsonSerializer.Deserialize<ToolkitProfile>(stream,
            new JsonSerializerOptions { AllowDuplicateProperties = false });
        if (profile is not { Schema: 1, Categories.Length: > 0, VerifiedDestinations: not null } ||
            profile.Version != manifest.Version || profile.CatalogHash != Fingerprint(manifest) ||
            profile.Categories.Distinct().Count() != profile.Categories.Length ||
            profile.Categories.Except(manifest.Categories.Select(c => c.Id)).Any() ||
            profile.VerifiedDestinations.Except(manifest.Items.Select(i => i.Destination)).Any())
            throw new InvalidDataException("Profile is invalid or belongs to another toolkit catalog.");
        return profile;
    }
}
