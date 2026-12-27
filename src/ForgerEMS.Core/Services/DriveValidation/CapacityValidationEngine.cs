using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.Storage;

namespace ForgerEMS.Core.Services.DriveValidation;

public enum CapacityFailureKind
{
    None,
    AddressAliasing,
    FakeReportedCapacity,
    DataCorruption,
    ReadWriteError,
    InconsistentCapacity,
    UnexpectedMediaBehavior
}

public enum CapacityCoverageScope
{
    PartialFreeSpace,
    FullFreeSpace
}

public sealed record CapacityRegionOutcome(
    int Index,
    long OffsetBytes,
    long LengthBytes,
    bool Written,
    bool Verified,
    CapacityFailureKind FailureKind,
    int? AliasedFromChunkIndex,
    string Detail);

public sealed record CapacityValidationProgressUpdate(
    string Phase,
    int CompletedChunks,
    int TotalChunks,
    long BytesWritten,
    long BytesVerified,
    double FractionComplete);

public sealed record AdvancedCapacityValidationReport(
    string RunId,
    DateTimeOffset CompletedUtc,
    string TargetName,
    long AdvertisedCapacityBytes,
    long AvailableCapacityBytes,
    long TestedCapacityBytes,
    long VerifiedCapacityBytes,
    long? EstimatedGenuineCapacityBytes,
    long? FirstErrorOffsetBytes,
    long? AliasingStrideBytes,
    bool Passed,
    CapacityFailureKind PrimaryFailure,
    CapacityCoverageScope CoverageScope,
    bool AllReadsBypassedCache,
    double WriteMBps,
    double ReadMBps,
    string Summary,
    string LimitationsNotice,
    IReadOnlyList<string> DetectedErrors,
    IReadOnlyList<CapacityRegionOutcome> Regions);

/// <summary>
/// Abstraction over chunked file/block storage so F3-style counterfeit validation can run identically
/// against real isolated temp files on USB volumes AND deterministic virtual counterfeit-capacity fixtures.
/// </summary>
public interface ICapacityChunkMedium : IDisposable
{
    long AdvertisedCapacityBytes { get; }
    long AvailableCapacityBytes { get; }
    bool ReadBypassesCache { get; }
    Task WriteChunkAsync(int chunkIndex, ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
    Task<int> ReadChunkAsync(int chunkIndex, Memory<byte> destination, CancellationToken cancellationToken);
}

/// <summary>
/// Isolated temporary-file medium for USB volumes. Writes only inside .forgerems-capacity-validator
/// and cleans up all temporary files on dispose without touching user files.
/// </summary>
public sealed class FileSystemCapacityMedium : ICapacityChunkMedium
{
    private readonly string _workDir;
    private readonly List<string> _files = new();
    private bool _bypassedCache = true;

    public FileSystemCapacityMedium(string rootPath, long advertisedCapacityBytes, long availableCapacityBytes)
    {
        if (UsbTargetSafety.IsLinkOrReparsePoint(rootPath))
            throw new IOException("Refused to validate capacity through a symbolic link.");

        AdvertisedCapacityBytes = advertisedCapacityBytes;
        AvailableCapacityBytes = availableCapacityBytes;
        _workDir = Path.Combine(Path.TrimEndingDirectorySeparator(rootPath), ".forgerems-capacity-validator-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_workDir);
    }

    public long AdvertisedCapacityBytes { get; }
    public long AvailableCapacityBytes { get; }
    public bool ReadBypassesCache => _bypassedCache;

    public async Task WriteChunkAsync(int chunkIndex, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var path = ChunkPath(chunkIndex);
        await using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            Math.Min(data.Length, 1024 * 1024), FileOptions.Asynchronous | FileOptions.WriteThrough);
        await fs.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
        fs.Flush(flushToDisk: true);
        _files.Add(path);
    }

    public async Task<int> ReadChunkAsync(int chunkIndex, Memory<byte> destination, CancellationToken cancellationToken)
    {
        var path = ChunkPath(chunkIndex);
        var buf = new byte[destination.Length];
        await using var reader = MediaReader.Open(path, Math.Min(destination.Length, 1024 * 1024));
        _bypassedCache &= reader.BypassesCache;
        var total = 0;
        while (total < destination.Length)
        {
            var chunkBuf = new byte[Math.Min(destination.Length - total, 1024 * 1024)];
            var got = await reader.ReadAsync(chunkBuf, chunkBuf.Length, cancellationToken).ConfigureAwait(false);
            if (got <= 0) break;
            chunkBuf.AsMemory(0, got).CopyTo(destination.Slice(total, got));
            total += got;
        }

        return total;
    }

    private string ChunkPath(int index) => Path.Combine(_workDir, $"chunk-{index:D6}.bin");

    public void Dispose()
    {
        foreach (var file in _files)
        {
            try
            {
                if (File.Exists(file) && !UsbTargetSafety.IsLinkOrReparsePoint(file)) File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        try
        {
            if (Directory.Exists(_workDir) && !UsbTargetSafety.IsLinkOrReparsePoint(_workDir))
                Directory.Delete(_workDir, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// F3-methodology-inspired capacity validator using run-unique LBA-tagged payloads to distinguish
/// address aliasing (wraparound fake capacity), black-hole/zero-fill fake capacity, silent bit-flip
/// corruption, I/O errors, and inconsistent capacity.
/// </summary>
public static class CapacityValidationEngine
{
    private static readonly byte[] HeaderMagic = "FEMSCAP1"u8.ToArray(); // 8 bytes
    private const int HeaderSize = 40; // 8 magic + 16 nonce + 4 chunkIndex + 4 length + 8 fnv64

    public static async Task<AdvancedCapacityValidationReport> RunAsync(
        ICapacityChunkMedium medium,
        string targetName,
        long bytesToTest,
        int chunkSizeBytes,
        CapacityCoverageScope coverageScope,
        IProgress<CapacityValidationProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(medium);
        if (chunkSizeBytes < 4096) throw new ArgumentOutOfRangeException(nameof(chunkSizeBytes), "Chunk size must be at least 4 KiB.");
        if (bytesToTest < chunkSizeBytes) throw new ArgumentOutOfRangeException(nameof(bytesToTest), "Bytes to test must be at least one chunk.");

        var runId = Guid.NewGuid().ToString("N")[..12];
        var runNonce = RandomNumberGenerator.GetBytes(16);
        var totalChunks = (int)Math.Max(1, bytesToTest / chunkSizeBytes);
        var plannedBytes = (long)totalChunks * chunkSizeBytes;

        var writeBuf = new byte[chunkSizeBytes];
        var readBuf = new byte[chunkSizeBytes];
        var errors = new List<string>();
        var regions = new List<CapacityRegionOutcome>(totalChunks);

        var writtenChunks = 0;
        long bytesWritten = 0;
        long bytesVerified = 0;
        long? firstErrorOffset = null;
        long? aliasingStride = null;
        long? estimatedGenuineBytes = null;
        var primaryFailure = CapacityFailureKind.None;

        var writeWatch = Stopwatch.StartNew();
        for (var i = 0; i < totalChunks; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BuildTaggedChunk(writeBuf, runNonce, i);
            try
            {
                await medium.WriteChunkAsync(i, writeBuf, cancellationToken).ConfigureAwait(false);
                writtenChunks++;
                bytesWritten += chunkSizeBytes;
                progress?.Report(new CapacityValidationProgressUpdate(
                    $"Writing verification chunk {i + 1}/{totalChunks}",
                    i + 1, totalChunks, bytesWritten, 0, 0.5 * (i + 1) / totalChunks));
            }
            catch (IOException ex)
            {
                var kind = ex.Message.Contains("space", StringComparison.OrdinalIgnoreCase)
                    ? CapacityFailureKind.InconsistentCapacity
                    : CapacityFailureKind.ReadWriteError;
                if (primaryFailure == CapacityFailureKind.None) primaryFailure = kind;
                firstErrorOffset ??= (long)i * chunkSizeBytes;
                errors.Add($"Write error at chunk {i} (offset {(long)i * chunkSizeBytes:N0}): {ex.Message}");
                regions.Add(new CapacityRegionOutcome(i, (long)i * chunkSizeBytes, chunkSizeBytes, false, false, kind, null, ex.Message));
                break;
            }
        }
        writeWatch.Stop();

        var readWatch = Stopwatch.StartNew();
        for (var i = 0; i < writtenChunks; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = (long)i * chunkSizeBytes;
            try
            {
                var got = await medium.ReadChunkAsync(i, readBuf, cancellationToken).ConfigureAwait(false);
                if (got != chunkSizeBytes)
                {
                    RecordFailure(CapacityFailureKind.FakeReportedCapacity, offset, null,
                        $"Short read at chunk {i}: expected {chunkSizeBytes:N0} bytes, read {got:N0} bytes.");
                    regions.Add(new CapacityRegionOutcome(i, offset, chunkSizeBytes, true, false,
                        CapacityFailureKind.FakeReportedCapacity, null, $"Short read ({got} bytes)."));
                    continue;
                }

                var outcome = InspectReadChunk(readBuf, runNonce, i);
                if (outcome.Kind == CapacityFailureKind.None)
                {
                    bytesVerified += chunkSizeBytes;
                    regions.Add(new CapacityRegionOutcome(i, offset, chunkSizeBytes, true, true,
                        CapacityFailureKind.None, null, "Verified"));
                }
                else
                {
                    long? stride = outcome.AliasedChunkIndex is int aliasIdx && aliasIdx > i
                        ? (long)(aliasIdx - i) * chunkSizeBytes
                        : null;
                    RecordFailure(outcome.Kind, offset, stride, outcome.Message);
                    regions.Add(new CapacityRegionOutcome(i, offset, chunkSizeBytes, true, false,
                        outcome.Kind, outcome.AliasedChunkIndex, outcome.Message));
                }
            }
            catch (IOException ex)
            {
                RecordFailure(CapacityFailureKind.ReadWriteError, offset, null, $"Read I/O error at chunk {i}: {ex.Message}");
                regions.Add(new CapacityRegionOutcome(i, offset, chunkSizeBytes, true, false,
                    CapacityFailureKind.ReadWriteError, null, ex.Message));
            }

            progress?.Report(new CapacityValidationProgressUpdate(
                $"Verifying chunk {i + 1}/{writtenChunks}",
                i + 1, writtenChunks, bytesWritten, bytesVerified, 0.5 + 0.5 * (i + 1) / Math.Max(1, writtenChunks)));
        }
        readWatch.Stop();

        void RecordFailure(CapacityFailureKind kind, long offsetBytes, long? strideBytes, string message)
        {
            if (primaryFailure == CapacityFailureKind.None ||
                (primaryFailure == CapacityFailureKind.DataCorruption && kind is CapacityFailureKind.AddressAliasing or CapacityFailureKind.FakeReportedCapacity))
            {
                primaryFailure = kind;
            }

            firstErrorOffset ??= offsetBytes;
            if (strideBytes is > 0)
            {
                aliasingStride = aliasingStride is null
                    ? strideBytes.Value
                    : GreatestCommonDivisor(aliasingStride.Value, strideBytes.Value);
                estimatedGenuineBytes = aliasingStride;
            }
            else if (kind == CapacityFailureKind.FakeReportedCapacity && estimatedGenuineBytes is null)
            {
                estimatedGenuineBytes = bytesVerified;
            }

            if (errors.Count < 32) errors.Add(message);
        }

        var passed = primaryFailure == CapacityFailureKind.None && bytesVerified == plannedBytes;
        var writeMBps = Math.Round((bytesWritten / (1024.0 * 1024.0)) / Math.Max(writeWatch.Elapsed.TotalSeconds, 0.0005), 2);
        var readMBps = Math.Round((bytesVerified / (1024.0 * 1024.0)) / Math.Max(readWatch.Elapsed.TotalSeconds, 0.0005), 2);

        var limitations = coverageScope == CapacityCoverageScope.PartialFreeSpace
            ? "Partial free-space test only: verifies the tested bytes written into free space and does NOT certify full raw-device capacity."
            : "Full free-space test covers available free space only; occupied files and unpartitioned sectors are outside file-level verification.";
        if (!medium.ReadBypassesCache)
        {
            limitations += " Direct cache-bypass reads were unavailable; reconnect media to rule out OS page cache.";
        }

        var summary = passed
            ? $"Verified {UsbTargetInfo.FormatBytes(bytesVerified)} of {UsbTargetInfo.FormatBytes(plannedBytes)} tested with zero errors."
            : primaryFailure switch
            {
                CapacityFailureKind.AddressAliasing =>
                    $"COUNTERFEIT / ADDRESS ALIASING DETECTED: data wrapped around (stride ~{UsbTargetInfo.FormatBytes(aliasingStride ?? bytesVerified)} vs advertised {UsbTargetInfo.FormatBytes(medium.AdvertisedCapacityBytes)}).",
                CapacityFailureKind.FakeReportedCapacity =>
                    $"FAKE REPORTED CAPACITY DETECTED: unbacked zero/0xFF fill at offset {UsbTargetInfo.FormatBytes(firstErrorOffset ?? 0)}; verified {UsbTargetInfo.FormatBytes(bytesVerified)}.",
                CapacityFailureKind.DataCorruption =>
                    $"DATA CORRUPTION DETECTED: readback mismatch starting at offset {UsbTargetInfo.FormatBytes(firstErrorOffset ?? 0)}.",
                CapacityFailureKind.InconsistentCapacity =>
                    $"INCONSISTENT CAPACITY: free space exhausted unexpectedly after writing {UsbTargetInfo.FormatBytes(bytesWritten)}.",
                _ => $"CAPACITY VALIDATION FAILED ({primaryFailure}): {errors.FirstOrDefault() ?? "See error log."}"
            };

        return new AdvancedCapacityValidationReport(
            RunId: runId,
            CompletedUtc: DateTimeOffset.UtcNow,
            TargetName: targetName,
            AdvertisedCapacityBytes: medium.AdvertisedCapacityBytes,
            AvailableCapacityBytes: medium.AvailableCapacityBytes,
            TestedCapacityBytes: bytesWritten,
            VerifiedCapacityBytes: bytesVerified,
            EstimatedGenuineCapacityBytes: passed ? bytesVerified : estimatedGenuineBytes,
            FirstErrorOffsetBytes: firstErrorOffset,
            AliasingStrideBytes: aliasingStride,
            Passed: passed,
            PrimaryFailure: primaryFailure,
            CoverageScope: coverageScope,
            AllReadsBypassedCache: medium.ReadBypassesCache,
            WriteMBps: writeMBps,
            ReadMBps: readMBps,
            Summary: summary,
            LimitationsNotice: limitations,
            DetectedErrors: errors,
            Regions: regions);
    }

    private static long GreatestCommonDivisor(long a, long b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }

        return a;
    }

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static void ExportJson(AdvancedCapacityValidationReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        StorageTelemetryHistoryStore.SaveAtomic(
            path,
            JsonSerializer.Serialize(report, ExportJsonOptions),
            overwrite: false);
    }

    internal static void BuildTaggedChunk(byte[] buffer, byte[] runNonce, int chunkIndex)
    {
        HeaderMagic.CopyTo(buffer, 0);
        runNonce.CopyTo(buffer, 8);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(24, 4), chunkIndex);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(28, 4), buffer.Length);

        var seed = BinaryPrimitives.ReadUInt64LittleEndian(runNonce.AsSpan(0, 8))
                   ^ ((ulong)(uint)chunkIndex * 0x9E3779B97F4A7C15UL);
        var state = seed;
        var payloadSpan = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan(HeaderSize));
        for (var i = 0; i < payloadSpan.Length; i++)
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            payloadSpan[i] = z ^ (z >> 31);
        }

        var fnv = ComputeFnv64(buffer.AsSpan(HeaderSize));
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(32, 8), fnv);
    }

    private static (CapacityFailureKind Kind, int? AliasedChunkIndex, string Message) InspectReadChunk(
        byte[] actual, byte[] runNonce, int expectedIndex)
    {
        if (IsUniformFill(actual, 0x00) || IsUniformFill(actual, 0xFF))
        {
            return (CapacityFailureKind.FakeReportedCapacity, null,
                $"Chunk {expectedIndex} read back uniform 0x{actual[0]:X2} fill (unbacked/fake flash sector).");
        }

        var magicMatches = actual.AsSpan(0, 8).SequenceEqual(HeaderMagic);
        var nonceMatches = magicMatches && actual.AsSpan(8, 16).SequenceEqual(runNonce);
        if (nonceMatches)
        {
            var observedIndex = BinaryPrimitives.ReadInt32LittleEndian(actual.AsSpan(24, 4));
            var observedLen = BinaryPrimitives.ReadInt32LittleEndian(actual.AsSpan(28, 4));
            var storedFnv = BinaryPrimitives.ReadUInt64LittleEndian(actual.AsSpan(32, 8));
            var actualFnv = ComputeFnv64(actual.AsSpan(HeaderSize));

            if (observedIndex != expectedIndex)
            {
                return (CapacityFailureKind.AddressAliasing, observedIndex,
                    $"Address aliasing at chunk {expectedIndex}: found intact signature from later chunk {observedIndex} (capacity wraparound).");
            }

            if (observedLen != actual.Length || storedFnv != actualFnv)
            {
                return (CapacityFailureKind.DataCorruption, null,
                    $"Payload checksum mismatch in chunk {expectedIndex} (bit corruption detected).");
            }

            return (CapacityFailureKind.None, null, "OK");
        }

        return (CapacityFailureKind.DataCorruption, null,
            $"Chunk {expectedIndex} header corrupted or overwritten by unknown data.");
    }

    private static bool IsUniformFill(byte[] data, byte fill)
    {
        for (var i = 0; i < data.Length; i++)
        {
            if (data[i] != fill) return false;
        }

        return true;
    }

    private static ulong ComputeFnv64(ReadOnlySpan<byte> data)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offsetBasis;
        // Process 8 bytes per step for fast verification throughput.
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(data);
        for (var i = 0; i < words.Length; i++)
        {
            hash ^= words[i];
            hash *= prime;
        }

        return hash;
    }
}
