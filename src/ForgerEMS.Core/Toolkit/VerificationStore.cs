using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ForgerEMS.Core.Toolkit;

public sealed record VerificationRecord(string Sha256, long SizeBytes, DateTime LastWriteUtc, DateTimeOffset VerifiedUtc)
{
    public static VerificationRecord For(FileInfo file, string sha256)
    {
        file.Refresh();
        return new VerificationRecord(sha256, file.Length, file.LastWriteTimeUtc, DateTimeOffset.UtcNow);
    }

    public bool Matches(FileInfo file) =>
        file.Length == SizeBytes && file.LastWriteTimeUtc == LastWriteUtc;
}

/// <summary>
/// Remembers which files were verified. Kept on this computer, not on the drive, so
/// that changing a file on the drive cannot also change the record used to check it.
/// </summary>
public sealed class VerificationStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, VerificationRecord>? _records;

    public VerificationStore(string path) => _path = path;

    public VerificationRecord? Find(string root, string destination)
    {
        lock (_gate)
        {
            return Records.TryGetValue(Key(root, destination), out var record) ? record : null;
        }
    }

    public void Save(string root, string destination, VerificationRecord record)
    {
        lock (_gate)
        {
            var next = new Dictionary<string, VerificationRecord>(Records) { [Key(root, destination)] = record };
            Persist(next);
        }
    }

    public void Remove(string root, string destination)
    {
        lock (_gate)
        {
            var next = new Dictionary<string, VerificationRecord>(Records);
            if (next.Remove(Key(root, destination)))
            {
                Persist(next);
            }
        }
    }

    private static string Key(string root, string destination) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + "|" + destination.Replace('/', '\\');

    private Dictionary<string, VerificationRecord> Records => _records ??= Read();

    private Dictionary<string, VerificationRecord> Read()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, VerificationRecord>>(File.ReadAllText(_path))
                       ?? new Dictionary<string, VerificationRecord>();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged record file only means files show as unverified again.
        }

        return new Dictionary<string, VerificationRecord>();
    }

    private void Persist(Dictionary<string, VerificationRecord> next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        var staged = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(stream, next, Options);
                stream.Flush(true);
            }
            File.Move(temporary, _path, overwrite: true);
            staged = false;
            _records = next;
        }
        finally
        {
            if (staged) File.Delete(temporary);
        }
    }
}
