using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    private readonly string _path;
    private readonly Dictionary<string, Entry> _files;

    private OwnedFileLedger(string path, Dictionary<string, Entry> files)
    {
        _path = path;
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
        var path = Path.Combine(root, "_forgerems", "metadata", "owned-files.json");
        var files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path))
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

        return new OwnedFileLedger(path, files);
    }

    /// <summary>True only when the file is byte for byte what was recorded.</summary>
    public bool Owns(string relative, FileInfo file)
    {
        if (!_files.TryGetValue(Normalize(relative), out var entry) || !file.Exists || file.Length != entry.Size)
        {
            return false;
        }

        return string.Equals(Hash(file.FullName), entry.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public void Record(string relative, string fullPath, string sha256) =>
        _files[Normalize(relative)] = new Entry(sha256.ToLowerInvariant(), new FileInfo(fullPath).Length);

    public void Forget(string relative) => _files.Remove(Normalize(relative));

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Document(1, _files), Options));
        File.Move(temporary, _path, overwrite: true);
    }

    private static string Normalize(string relative) => relative.Replace('\\', '/').Trim('/');

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
