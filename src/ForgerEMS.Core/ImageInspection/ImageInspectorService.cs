using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Core.ImageInspection;

public sealed record MbrPartitionEntry(
    int Slot,
    byte PartitionType,
    bool Bootable,
    uint FirstLba,
    uint Sectors,
    bool Fits512);

public sealed record GptPartitionEntry(
    int Index,
    string TypeGuid,
    ulong FirstLba,
    ulong LastLba,
    string Name,
    bool FitsUsableRange);

public sealed record GptInspection(
    bool Present,
    bool HeaderCrcValid,
    bool EntriesCrcValid,
    bool UsableBoundsValid,
    bool AllEntriesFit,
    bool HasOverlap,
    ulong FirstUsableLba,
    ulong LastUsableLba,
    IReadOnlyList<GptPartitionEntry> ActivePartitions,
    IReadOnlyList<string> Warnings);

public sealed record IsoInspection(
    bool Present,
    string? VolumeId,
    ushort? LogicalBlockSize,
    uint? VolumeSpaceBlocks,
    bool VolumeSpaceFits,
    bool ElToritoBootable);

public sealed record ImageInspectionReport(
    string FileName,
    long SizeBytes,
    string Sha256,
    bool MatchedExpectedSha256,
    bool HasMbrSignature,
    bool HasGptSignatureAt512,
    bool HasIso9660Descriptor,
    IReadOnlyList<MbrPartitionEntry> MbrPartitions,
    bool MbrHasOverlap,
    GptInspection Gpt,
    IsoInspection Iso,
    IReadOnlyList<string> FilesystemSignatures,
    IReadOnlyList<string> Warnings,
    string SafetyNotice);

/// <summary>
/// Experimental strictly read-only inspector for regular .iso and .img files.
/// Never writes to files or block devices, never mounts, and never extracts archive contents.
/// Enforces symlink/ancestor rejection, regular-file validation, size caps, bounded reads,
/// full GPT header/entry-array IEEE CRC32 validation, ISO 9660 / El Torito bounds checks,
/// filesystem magic detection, and constant-time SHA-256 verification.
/// </summary>
public static class ImageInspectorService
{
    public const long DefaultMaxBytes = 64L * 1024 * 1024 * 1024; // 64 GiB upper safety bound
    private const int MaxGptEntryCount = 1024;
    private const int MaxGptArrayBytes = 512 * 1024;
    private const int MaxIsoDescriptors = 16;
    private const int HeadReadBytes = 32768 + (2048 * MaxIsoDescriptors); // 64 KiB bounded header read
    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static ImageInspectionReport Inspect(
        string filePath,
        string? expectedSha256 = null,
        long maxBytes = DefaultMaxBytes)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new InvalidDataException("Choose a regular .iso or .img file.");

        var ext = Path.GetExtension(filePath);
        if (!ext.Equals(".iso", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".img", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Only regular .iso and .img files are supported for read-only inspection.");
        }

        var full = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(full);
        var name = Path.GetFileName(full);
        var pathErr = string.Empty;
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) ||
            !ToolkitPaths.TryResolve(dir, name, out var resolved, out pathErr))
        {
            throw new InvalidDataException(string.IsNullOrWhiteSpace(pathErr)
                ? "Choose a regular ISO or IMG file without symbolic links."
                : pathErr);
        }

        if (!File.Exists(resolved) || Directory.Exists(resolved) || UsbTargetSafety.IsLinkOrReparsePoint(resolved))
        {
            throw new InvalidDataException("Choose an existing regular .iso or .img file without symbolic links.");
        }

        string? normalizedExpected = null;
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var trimmed = expectedSha256.Trim().ToLowerInvariant();
            if (trimmed.Length != 64 || !trimmed.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("Expected SHA-256 must be 64 hexadecimal characters.");
            }

            normalizedExpected = trimmed;
        }

        var startInfo = new FileInfo(resolved);
        if (startInfo.Length <= 0)
            throw new InvalidDataException("Image file is empty.");
        if (startInfo.Length > maxBytes)
            throw new InvalidDataException($"Image exceeds inspection limit ({maxBytes:N0} bytes).");

        var startLength = startInfo.Length;
        var startWriteUtc = startInfo.LastWriteTimeUtc;

        byte[] head;
        GptInspection gpt;
        string digest;
        List<string> fsSigs;

        using (var stream = new FileStream(resolved, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var fileSize = stream.Length;
            if (fileSize <= 0) throw new InvalidDataException("Image file is empty.");
            if (fileSize > maxBytes) throw new InvalidDataException($"Image exceeds inspection limit ({maxBytes:N0} bytes).");

            var headLen = (int)Math.Min(HeadReadBytes, fileSize);
            head = new byte[headLen];
            var readHead = ReadExactUpTo(stream, head);
            if (readHead < headLen) Array.Resize(ref head, readHead);

            gpt = ParseGpt(stream, head, fileSize);
            fsSigs = DetectFilesystemSignatures(stream, head, fileSize);

            stream.Position = 0;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[81920];
            int got;
            while ((got = stream.Read(buf, 0, buf.Length)) > 0)
            {
                hasher.AppendData(buf, 0, got);
            }

            digest = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }

        var endInfo = new FileInfo(resolved);
        if (endInfo.Length != startLength || endInfo.LastWriteTimeUtc != startWriteUtc)
        {
            throw new InvalidDataException("The image changed during read-only inspection.");
        }

        if (normalizedExpected is not null &&
            !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(normalizedExpected),
                Convert.FromHexString(digest)))
        {
            throw new InvalidDataException("SHA-256 mismatch against expected digest.");
        }

        var (mbrEntries, mbrOverlap, hasMbrSig) = ParseMbr(head, startLength);
        var iso = ParseIso(head, startLength);

        var warnings = new List<string>();
        if (mbrOverlap) warnings.Add("MBR partition entries overlap.");
        if (mbrEntries.Any(e => !e.Fits512)) warnings.Add("One or more MBR partitions exceed the image file size.");
        warnings.AddRange(gpt.Warnings);
        if (gpt.Present && !gpt.HeaderCrcValid) warnings.Add("GPT header CRC32 is invalid.");
        if (gpt.Present && !gpt.EntriesCrcValid) warnings.Add("GPT partition entry array CRC32 is invalid.");
        if (gpt.Present && gpt.HasOverlap) warnings.Add("GPT partition entries overlap.");
        if (iso.Present && !iso.VolumeSpaceFits) warnings.Add("ISO 9660 declared volume size exceeds image file size (truncated image).");

        return new ImageInspectionReport(
            FileName: name,
            SizeBytes: startLength,
            Sha256: digest,
            MatchedExpectedSha256: normalizedExpected is not null,
            HasMbrSignature: hasMbrSig,
            HasGptSignatureAt512: head.Length >= 520 && head.AsSpan(512, 8).SequenceEqual("EFI PART"u8),
            HasIso9660Descriptor: iso.Present,
            MbrPartitions: mbrEntries,
            MbrHasOverlap: mbrOverlap,
            Gpt: gpt,
            Iso: iso,
            FilesystemSignatures: fsSigs,
            Warnings: warnings.Distinct(StringComparer.Ordinal).ToArray(),
            SafetyNotice: "Experimental strictly read-only inspection only: no mounting, no archive extraction, and no raw disk writes.");
    }

    public static void ExportJson(ImageInspectionReport report, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(report);
        StorageTelemetryHistoryStore.SaveAtomic(destinationPath, JsonSerializer.Serialize(report, JsonOptions), overwrite: false);
    }

    private static (List<MbrPartitionEntry> Entries, bool Overlap, bool HasSignature) ParseMbr(byte[] head, long fileSize)
    {
        var entries = new List<MbrPartitionEntry>();
        var ranges = new List<(ulong Start, ulong End)>();
        var hasSig = head.Length >= 512 && head[510] == 0x55 && head[511] == 0xAA;
        if (hasSig)
        {
            for (var i = 0; i < 4; i++)
            {
                var off = 446 + (16 * i);
                var status = head[off];
                var kind = head[off + 4];
                var first = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(off + 8, 4));
                var sectors = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(off + 12, 4));
                if (kind == 0) continue;

                var endByte = ((ulong)first + sectors) * 512UL;
                var fits = first > 0 && sectors > 0 && endByte <= (ulong)fileSize;
                entries.Add(new MbrPartitionEntry(i + 1, kind, status == 0x80, first, sectors, fits));
                if (first > 0 && sectors > 0)
                {
                    ranges.Add((first, (ulong)first + sectors - 1UL));
                }
            }
        }

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var overlap = false;
        for (var i = 0; i < ranges.Count - 1; i++)
        {
            if (ranges[i].End >= ranges[i + 1].Start)
            {
                overlap = true;
                break;
            }
        }

        return (entries, overlap, hasSig);
    }

    private static GptInspection ParseGpt(Stream stream, byte[] head, long fileSize)
    {
        if (head.Length < 604 || !head.AsSpan(512, 8).SequenceEqual("EFI PART"u8))
        {
            return new GptInspection(false, false, false, false, false, false, 0, 0,
                Array.Empty<GptPartitionEntry>(), Array.Empty<string>());
        }

        var warnings = new List<string>();
        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(524, 4));
        var headerCrc = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(528, 4));
        var reserved = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(532, 4));
        var currentLba = BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(536, 8));
        var backupLba = BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(544, 8));
        var firstUsable = BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(552, 8));
        var lastUsable = BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(560, 8));
        var entriesLba = BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(584, 8));
        var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(592, 4));
        var entrySize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(596, 4));
        var entriesCrc = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(600, 4));

        var headerSizeValid = headerSize is >= 92 and <= 512 && (512 + (int)headerSize) <= head.Length;
        var headerCrcValid = false;
        if (headerSizeValid)
        {
            var rawHeader = head.AsSpan(512, (int)headerSize).ToArray();
            rawHeader[16] = rawHeader[17] = rawHeader[18] = rawHeader[19] = 0;
            headerCrcValid = ComputeCrc32(rawHeader) == headerCrc;
        }
        else
        {
            warnings.Add("GPT header size is outside valid bounds (92..512 bytes).");
        }

        if (reserved != 0) warnings.Add("GPT header reserved field is non-zero.");
        if (currentLba != 1) warnings.Add($"GPT current LBA is {currentLba} instead of 1.");

        var totalSectors = (ulong)(fileSize / 512L);
        var usableBoundsValid = firstUsable > 0 && lastUsable >= firstUsable && lastUsable < totalSectors && backupLba < totalSectors;

        var entriesCrcValid = false;
        var allFit = true;
        var hasOverlap = false;
        var active = new List<GptPartitionEntry>();

        if (entryCount == 0 || entryCount > MaxGptEntryCount || entrySize < 128 || entrySize > 512 || (entrySize % 8) != 0)
        {
            warnings.Add($"GPT partition table dimensions ({entryCount} x {entrySize} bytes) exceed safe bounds.");
            allFit = false;
        }
        else
        {
            var arrayBytes = (ulong)entryCount * entrySize;
            var arrayOffset = entriesLba * 512UL;
            if (arrayBytes > MaxGptArrayBytes || entriesLba > (ulong)(long.MaxValue / 512) ||
                arrayOffset + arrayBytes > (ulong)fileSize)
            {
                warnings.Add("GPT partition entry array exceeds image size or 512 KiB safety cap.");
                allFit = false;
            }
            else
            {
                var tableBuf = new byte[(int)arrayBytes];
                stream.Position = (long)arrayOffset;
                var got = ReadExactUpTo(stream, tableBuf);
                if (got == tableBuf.Length)
                {
                    entriesCrcValid = ComputeCrc32(tableBuf) == entriesCrc;
                    var ranges = new List<(ulong Start, ulong End)>();
                    for (var i = 0; i < (int)entryCount; i++)
                    {
                        var off = i * (int)entrySize;
                        var typeSpan = tableBuf.AsSpan(off, 16);
                        var isZero = true;
                        foreach (var b in typeSpan)
                        {
                            if (b != 0) { isZero = false; break; }
                        }

                        if (isZero) continue;

                        var pFirst = BinaryPrimitives.ReadUInt64LittleEndian(tableBuf.AsSpan(off + 32, 8));
                        var pLast = BinaryPrimitives.ReadUInt64LittleEndian(tableBuf.AsSpan(off + 40, 8));
                        var nameBytes = tableBuf.AsSpan(off + 56, Math.Min(72, (int)entrySize - 56));
                        var pName = Encoding.Unicode.GetString(nameBytes).TrimEnd('\0', ' ');
                        var fits = pFirst >= firstUsable && pLast >= pFirst && pLast <= lastUsable &&
                                   (pLast + 1UL) * 512UL <= (ulong)fileSize;
                        if (!fits) allFit = false;
                        ranges.Add((pFirst, pLast));
                        active.Add(new GptPartitionEntry(i + 1, new Guid(typeSpan).ToString(), pFirst, pLast, pName, fits));
                    }

                    ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
                    for (var i = 0; i < ranges.Count - 1; i++)
                    {
                        if (ranges[i].End >= ranges[i + 1].Start)
                        {
                            hasOverlap = true;
                            break;
                        }
                    }
                }
            }
        }

        return new GptInspection(
            Present: true,
            HeaderCrcValid: headerCrcValid,
            EntriesCrcValid: entriesCrcValid,
            UsableBoundsValid: usableBoundsValid,
            AllEntriesFit: allFit,
            HasOverlap: hasOverlap,
            FirstUsableLba: firstUsable,
            LastUsableLba: lastUsable,
            ActivePartitions: active,
            Warnings: warnings);
    }

    private static IsoInspection ParseIso(byte[] head, long fileSize)
    {
        if (head.Length < 32774 || !head.AsSpan(32769, 5).SequenceEqual("CD001"u8))
        {
            return new IsoInspection(false, null, null, null, false, false);
        }

        string? volumeId = null;
        ushort? logicalBlockSize = null;
        uint? volumeSpaceBlocks = null;
        var volumeSpaceFits = false;
        var elTorito = false;

        for (var i = 0; i < MaxIsoDescriptors; i++)
        {
            var off = 32768 + (i * 2048);
            if (off + 2048 > head.Length) break;
            if (!head.AsSpan(off + 1, 5).SequenceEqual("CD001"u8)) break;

            var kind = head[off];
            if (kind == 255) break;
            if (kind == 1 && volumeId is null)
            {
                volumeId = Encoding.ASCII.GetString(head, off + 40, 32).Trim('\0', ' ');
                volumeSpaceBlocks = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(off + 80, 4));
                logicalBlockSize = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(off + 128, 2));
                volumeSpaceFits = logicalBlockSize is 512 or 1024 or 2048 &&
                                  volumeSpaceBlocks > 0 &&
                                  (ulong)volumeSpaceBlocks.Value * logicalBlockSize.Value <= (ulong)fileSize;
            }
            else if (kind == 0)
            {
                var bootSys = Encoding.ASCII.GetString(head, off + 7, 32).TrimEnd('\0', ' ');
                if (bootSys.StartsWith("EL TORITO SPECIFICATION", StringComparison.Ordinal))
                {
                    elTorito = true;
                }
            }
        }

        return new IsoInspection(true, volumeId, logicalBlockSize, volumeSpaceBlocks, volumeSpaceFits, elTorito);
    }

    private static List<string> DetectFilesystemSignatures(Stream stream, byte[] head, long fileSize)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        InspectFsHeader(head.AsSpan(), found);

        // Also inspect the first sector of valid MBR partitions (read-only bounded probe).
        if (head.Length >= 512 && head[510] == 0x55 && head[511] == 0xAA)
        {
            var probe = new byte[2048];
            for (var i = 0; i < 4; i++)
            {
                var off = 446 + (16 * i);
                var kind = head[off + 4];
                var first = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(off + 8, 4));
                if (kind is 0 or 0xEE || first == 0) continue;
                var byteOffset = (long)first * 512L;
                if (byteOffset + 1088 > fileSize) continue;
                stream.Position = byteOffset;
                var got = ReadExactUpTo(stream, probe);
                if (got >= 512) InspectFsHeader(probe.AsSpan(0, got), found);
            }
        }

        if (head.Length >= 32774 && head.AsSpan(32769, 5).SequenceEqual("CD001"u8))
            found.Add("ISO 9660");

        return found.OrderBy(s => s, StringComparer.Ordinal).ToList();
    }

    private static void InspectFsHeader(ReadOnlySpan<byte> buf, HashSet<string> found)
    {
        if (buf.Length >= 11 && buf.Slice(3, 8).SequenceEqual("EXFAT   "u8)) found.Add("exFAT");
        if (buf.Length >= 11 && buf.Slice(3, 8).SequenceEqual("NTFS    "u8)) found.Add("NTFS");
        if (buf.Length >= 90 && buf.Slice(82, 8).SequenceEqual("FAT32   "u8)) found.Add("FAT32");
        if (buf.Length >= 62 && (buf.Slice(54, 8).SequenceEqual("FAT16   "u8) || buf.Slice(54, 8).SequenceEqual("FAT12   "u8)))
            found.Add("FAT12/16");
        if (buf.Length >= 1082 && buf[1080] == 0x53 && buf[1081] == 0xEF) found.Add("ext2/3/4");
        if (buf.Length >= 4 && buf.Slice(0, 4).SequenceEqual("hsqs"u8)) found.Add("SquashFS");
    }

    private static int ReadExactUpTo(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = stream.Read(buffer, total, buffer.Length - total);
            if (n <= 0) break;
            total += n;
        }

        return total;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }
}
