using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Core.Rebuild;

/// <summary>
/// What ForgerEMS itself downloaded onto a drive, kept on the drive so it travels with it. A file
/// is ForgerEMS's only while its content still matches the entry; a changed or replaced file is
/// the user's. The toolkit updater writes the same format.
/// </summary>
public sealed class OwnedFileLedger
{
    public const string RelativePath = "_forgerems/metadata/owned-files.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _root;
    private readonly string _path;
    private readonly bool _isSafePath;
    private readonly Dictionary<string, Entry> _files;

    private OwnedFileLedger(string root, string path, bool isSafePath, Dictionary<string, Entry> files)
    {
        _root = root;
        _path = path;
        _isSafePath = isSafePath;
        _files = files;
    }

    public sealed record Entry(
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("size")] long Size);

    private sealed record Document(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("files")] Dictionary<string, Entry>? Files);

    public IReadOnlyCollection<string> Paths => _files.Keys;

    public static OwnedFileLedger Load(string root)
    {
        var files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        if (!ToolkitPaths.TryResolve(root, RelativePath, out var path, out _))
        {
            return new OwnedFileLedger(root, string.Empty, isSafePath: false, files);
        }

        try
        {
            if (File.Exists(path) && !UsbTargetSafety.IsLinkOrReparsePoint(path))
            {
                foreach (var (key, value) in JsonSerializer.Deserialize<Document>(File.ReadAllText(path))?.Files
                                             ?? new Dictionary<string, Entry>())
                {
                    files[Normalize(key)] = value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // An unreadable record means nothing is claimed, so nothing is removed on its say-so.
        }

        return new OwnedFileLedger(root, path, isSafePath: true, files);
    }

    /// <summary>True only when the file is byte for byte what was recorded.</summary>
    public bool Owns(string relative, FileInfo file)
    {
        if (!_files.TryGetValue(Normalize(relative), out var entry) ||
            !file.Exists ||
            UsbTargetSafety.IsLinkOrReparsePoint(file.FullName) ||
            file.Length != entry.Size)
        {
            return false;
        }

        return string.Equals(Hash(file.FullName), entry.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public void Record(string relative, string fullPath, string sha256)
    {
        if (UsbTargetSafety.IsLinkOrReparsePoint(fullPath))
        {
            throw new IOException($"Refused to record symbolic link in owned-files ledger: {fullPath}");
        }

        _files[Normalize(relative)] = new Entry(sha256.ToLowerInvariant(), new FileInfo(fullPath).Length);
    }

    public void Forget(string relative) => _files.Remove(Normalize(relative));

    public void Save()
    {
        var error = string.Empty;
        if (!_isSafePath ||
            !ToolkitPaths.TryResolve(_root, RelativePath, out var resolved, out error) ||
            !ToolkitPaths.TryResolve(_root, RelativePath + $".{Guid.NewGuid():N}.tmp", out var temporary, out error))
        {
            throw new IOException(string.IsNullOrWhiteSpace(error)
                ? "Owned file ledger path is unsafe or contains a symbolic link."
                : error);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(resolved)!);
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, new Document(1, _files), Options);
                stream.Flush(true);
            }
            if (!ToolkitPaths.TryResolve(_root, RelativePath, out _, out error))
                throw new IOException(error);
            File.Move(temporary, resolved, overwrite: true);
            created = false;
        }
        finally
        {
            if (created && ToolkitPaths.TryResolve(_root, RelativePath, out _, out _))
                File.Delete(temporary);
        }
    }

    private static string Normalize(string relative) => relative.Replace('\\', '/').Trim('/');

    internal string RecordedDigest(string relative) => _files[Normalize(relative)].Sha256;

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
