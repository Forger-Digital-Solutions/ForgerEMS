using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.Storage;

namespace ForgerEMS.Core.Services.Intelligence;

public enum BenchmarkWorkload
{
    SequentialReadWrite,
    RandomReadWrite,
    SequentialRead,
    SequentialWrite,
    RandomRead,
    RandomWrite
}

public sealed record BenchmarkRunConfig(
    BenchmarkWorkload Workload = BenchmarkWorkload.SequentialReadWrite,
    int BlockSizeKiB = 1024,
    int TestSizeMiB = 64,
    int MaxDurationSeconds = 30)
{
    public static readonly int[] SupportedBlockSizesKiB = [4, 64, 256, 1024, 4096];

    public void Validate()
    {
        if (!Enum.IsDefined(Workload))
            throw new ArgumentOutOfRangeException(nameof(Workload));
        if (!SupportedBlockSizesKiB.Contains(BlockSizeKiB))
            throw new ArgumentOutOfRangeException(nameof(BlockSizeKiB), "Supported block sizes (KiB): 4, 64, 256, 1024, 4096.");
        if (TestSizeMiB is < 1 or > 2048)
            throw new ArgumentOutOfRangeException(nameof(TestSizeMiB), "Test size must be between 1 and 2048 MiB.");
        if (MaxDurationSeconds is < 1 or > 300)
            throw new ArgumentOutOfRangeException(nameof(MaxDurationSeconds), "Duration must be between 1 and 300 seconds.");
    }
}

public sealed record LatencyStats(
    double AverageMs,
    double MinMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    int SampleCount)
{
    public static LatencyStats FromSamples(List<double> samplesMs)
    {
        if (samplesMs is null || samplesMs.Count == 0)
            return new(0, 0, 0, 0, 0, 0, 0);

        samplesMs.Sort();
        double Percentile(double p)
        {
            var idx = (int)Math.Ceiling(p * samplesMs.Count) - 1;
            idx = Math.Clamp(idx, 0, samplesMs.Count - 1);
            return Math.Round(samplesMs[idx], 3);
        }

        return new(
            AverageMs: Math.Round(samplesMs.Average(), 3),
            MinMs: Math.Round(samplesMs[0], 3),
            P50Ms: Percentile(0.50),
            P95Ms: Percentile(0.95),
            P99Ms: Percentile(0.99),
            MaxMs: Math.Round(samplesMs[^1], 3),
            SampleCount: samplesMs.Count);
    }
}

public sealed record BenchmarkPhaseMetrics(
    double ThroughputMBps,
    double Iops,
    long BytesTransferred,
    long ElapsedMs,
    LatencyStats Latency,
    bool BypassedCache,
    bool CacheSuspected,
    int UniqueBlocksTouched);

public sealed record BenchmarkIntegrityCheck(
    bool Passed,
    bool IncompleteReadDetected,
    bool DuplicateOffsetsDetected,
    bool SparseOrZeroFillDetected,
    bool CacheInflationSuspected,
    IReadOnlyList<string> Warnings);

public sealed record BenchmarkRunRecord(
    string RunId,
    DateTimeOffset CompletedUtc,
    string VolumeIdentityHash,
    string TargetDisplayName,
    BenchmarkRunConfig Config,
    bool Succeeded,
    string Summary,
    BenchmarkPhaseMetrics? Write,
    BenchmarkPhaseMetrics? Read,
    BenchmarkIntegrityCheck Integrity);

public sealed record BenchmarkComparisonResult(
    bool Comparable,
    string Note,
    double? WriteThroughputDeltaPercent,
    double? ReadThroughputDeltaPercent,
    double? WriteIopsDeltaPercent,
    double? ReadIopsDeltaPercent,
    double? WriteP95LatencyDeltaMs,
    double? ReadP95LatencyDeltaMs);

/// <summary>
/// Professional isolated-file storage benchmark suite measuring throughput, IOPS, and latency
/// percentiles (avg/P50/P95/P99) with non-compressible per-block patterns, sparse/zero-fill detection,
/// duplicate-offset verification, and cache-bypass accounting. Never modifies existing user files.
/// </summary>
public static class BenchmarkSuiteEngine
{
    public static Task<BenchmarkRunRecord> RunOnUsbAsync(
        UsbTargetInfo target,
        BenchmarkRunConfig config,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        if (!UsbTargetSafety.IsSafeForBenchmark(target, out var blockReason))
        {
            return Task.FromResult(FailedRecord(target, config, blockReason));
        }

        var marginBytes = 128L * 1024 * 1024;
        var requestedBytes = (long)config.TestSizeMiB * 1024 * 1024;
        if (target.FreeBytes < requestedBytes + marginBytes)
        {
            return Task.FromResult(FailedRecord(target, config,
                $"Not enough free space for a {config.TestSizeMiB} MiB benchmark plus 128 MiB safety margin."));
        }

        return RunInDirectoryAsync(
            target.RootPath,
            StorageTelemetrySnapshot.ComputeIdentityHash(target.VolumeSerialNumber, target.DeviceSerialNumber, target.DeviceModel),
            target.DisplayName,
            config,
            progress,
            cancellationToken);
    }

    /// <summary>Runs an isolated temporary-file benchmark inside a verified writable directory.</summary>
    public static async Task<BenchmarkRunRecord> RunInDirectoryAsync(
        string rootDirectory,
        string volumeIdentityHash,
        string targetDisplayName,
        BenchmarkRunConfig config,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return FailedRecord(volumeIdentityHash, targetDisplayName, config, "Target directory does not exist.");
        }

        if (UsbTargetSafety.IsLinkOrReparsePoint(rootDirectory))
        {
            return FailedRecord(volumeIdentityHash, targetDisplayName, config, "Refused to benchmark through a symbolic link.");
        }

        var blockBytes = config.BlockSizeKiB * 1024;
        var totalBytes = (long)config.TestSizeMiB * 1024L * 1024L;
        // Align totalBytes down to exact multiple of blockBytes (at least 1 block).
        var blockCount = (int)Math.Max(1, totalBytes / blockBytes);
        totalBytes = (long)blockCount * blockBytes;

        var runId = Guid.NewGuid().ToString("N")[..12];
        var tempPath = Path.Combine(Path.TrimEndingDirectorySeparator(rootDirectory), $".forgerems-benchsuite-{runId}.tmp");
        var seedBase = (ulong)BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) ^ 0x9E3779B97F4A7C15UL;

        var warnings = new List<string>();
        var incompleteRead = false;
        var duplicateOffsets = false;
        var sparseOrZero = false;
        var cacheInflation = false;

        var isRandom = config.Workload is BenchmarkWorkload.RandomReadWrite or BenchmarkWorkload.RandomRead or BenchmarkWorkload.RandomWrite;
        var measureWrite = config.Workload is BenchmarkWorkload.SequentialReadWrite or BenchmarkWorkload.RandomReadWrite
            or BenchmarkWorkload.SequentialWrite or BenchmarkWorkload.RandomWrite;
        var measureRead = config.Workload is BenchmarkWorkload.SequentialReadWrite or BenchmarkWorkload.RandomReadWrite
            or BenchmarkWorkload.SequentialRead or BenchmarkWorkload.RandomRead;

        var offsets = BuildOffsets(blockCount, blockBytes, isRandom, out var offsetUniqueOk);
        if (!offsetUniqueOk) duplicateOffsets = true;

        var buffer = new byte[blockBytes];
        BenchmarkPhaseMetrics? writeMetrics = null;
        BenchmarkPhaseMetrics? readMetrics = null;
        var durationBudget = TimeSpan.FromSeconds(config.MaxDurationSeconds);

        try
        {
            // Always prepare/write the isolated file with non-compressible per-block patterns.
            progress?.Report(measureWrite
                ? $"Running {(isRandom ? "random" : "sequential")} write ({config.BlockSizeKiB} KiB blocks)…"
                : "Preparing isolated test file with non-compressible data…");

            var writeSamples = new List<double>(Math.Min(blockCount, 4096));
            var writeTouched = new HashSet<long>();
            long writtenBytes = 0;
            var phaseWatch = Stopwatch.StartNew();
            var opWatch = new Stopwatch();

            await using (var fs = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                blockBytes,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                if (isRandom)
                {
                    fs.SetLength(totalBytes);
                }

                for (var i = 0; i < offsets.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (measureWrite && i > 0 && phaseWatch.Elapsed >= durationBudget)
                    {
                        warnings.Add($"Write phase reached {config.MaxDurationSeconds}s duration cap after {i} of {offsets.Length} blocks.");
                        break;
                    }

                    var offset = offsets[i];
                    var blockIndex = (int)(offset / blockBytes);
                    FillDeterministicPattern(buffer, seedBase, blockIndex);

                    if (!writeTouched.Add(offset)) duplicateOffsets = true;

                    opWatch.Restart();
                    if (isRandom) fs.Position = offset;
                    await fs.WriteAsync(buffer.AsMemory(0, blockBytes), cancellationToken).ConfigureAwait(false);
                    opWatch.Stop();

                    writtenBytes += blockBytes;
                    if (measureWrite)
                    {
                        writeSamples.Add(opWatch.Elapsed.TotalMilliseconds);
                    }
                }

                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            phaseWatch.Stop();
            if (measureWrite && writtenBytes > 0)
            {
                var elapsedSec = Math.Max(phaseWatch.Elapsed.TotalSeconds, 0.0005);
                var mbps = Math.Round((writtenBytes / (1024.0 * 1024.0)) / elapsedSec, 2);
                var iops = Math.Round(writeSamples.Count / elapsedSec, 1);
                writeMetrics = new BenchmarkPhaseMetrics(
                    ThroughputMBps: mbps,
                    Iops: iops,
                    BytesTransferred: writtenBytes,
                    ElapsedMs: phaseWatch.ElapsedMilliseconds,
                    Latency: LatencyStats.FromSamples(writeSamples),
                    BypassedCache: true,
                    CacheSuspected: false,
                    UniqueBlocksTouched: writeTouched.Count);
            }

            // Read phase (only over blocks actually written)
            if (measureRead)
            {
                progress?.Report($"Running {(isRandom ? "random" : "sequential")} read ({config.BlockSizeKiB} KiB blocks)…");
                var readableOffsets = writeTouched.ToArray();
                if (isRandom)
                {
                    Shuffle(readableOffsets, new Random(unchecked((int)seedBase) ^ 0x5A5A5A5A));
                }
                else
                {
                    Array.Sort(readableOffsets);
                }

                var readSamples = new List<double>(Math.Min(readableOffsets.Length, 4096));
                var readTouched = new HashSet<long>();
                long readBytes = 0;
                var bypassed = false;
                var readWatch = Stopwatch.StartNew();

                await using (var reader = MediaReader.Open(tempPath, blockBytes))
                {
                    bypassed = reader.BypassesCache;
                    if (!bypassed)
                    {
                        cacheInflation = true;
                        warnings.Add("OS did not permit unbuffered direct reads; read throughput may include page cache.");
                    }

                    for (var i = 0; i < readableOffsets.Length; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (i > 0 && readWatch.Elapsed >= durationBudget)
                        {
                            warnings.Add($"Read phase reached {config.MaxDurationSeconds}s duration cap after {i} of {readableOffsets.Length} blocks.");
                            break;
                        }

                        var offset = readableOffsets[i];
                        var blockIndex = (int)(offset / blockBytes);
                        if (!readTouched.Add(offset)) duplicateOffsets = true;

                        opWatch.Restart();
                        reader.Seek(offset);
                        var received = await reader.ReadAsync(buffer, blockBytes, cancellationToken).ConfigureAwait(false);
                        opWatch.Stop();

                        if (received != blockBytes)
                        {
                            incompleteRead = true;
                            warnings.Add($"Incomplete read at offset {offset}: expected {blockBytes} bytes, received {received}.");
                            break;
                        }

                        if (!VerifyDeterministicSample(buffer, seedBase, blockIndex))
                        {
                            sparseOrZero = true;
                            warnings.Add($"Readback integrity mismatch or zero/sparse fill detected at block {blockIndex} (offset {offset}).");
                            break;
                        }

                        readBytes += received;
                        readSamples.Add(opWatch.Elapsed.TotalMilliseconds);
                    }
                }

                readWatch.Stop();
                if (readBytes > 0)
                {
                    var elapsedSec = Math.Max(readWatch.Elapsed.TotalSeconds, 0.0005);
                    var mbps = Math.Round((readBytes / (1024.0 * 1024.0)) / elapsedSec, 2);
                    var iops = Math.Round(readSamples.Count / elapsedSec, 1);
                    if (writeMetrics is not null && writeMetrics.ThroughputMBps > 1 && mbps > 800 && mbps / writeMetrics.ThroughputMBps >= 8.0)
                    {
                        cacheInflation = true;
                        warnings.Add("Read throughput is >= 8x write throughput above 800 MB/s; OS cache inflation suspected.");
                    }

                    readMetrics = new BenchmarkPhaseMetrics(
                        ThroughputMBps: mbps,
                        Iops: iops,
                        BytesTransferred: readBytes,
                        ElapsedMs: readWatch.ElapsedMilliseconds,
                        Latency: LatencyStats.FromSamples(readSamples),
                        BypassedCache: bypassed,
                        CacheSuspected: cacheInflation,
                        UniqueBlocksTouched: readTouched.Count);
                }
            }

            var integrityPassed = !incompleteRead && !duplicateOffsets && !sparseOrZero;
            var integrity = new BenchmarkIntegrityCheck(
                Passed: integrityPassed,
                IncompleteReadDetected: incompleteRead,
                DuplicateOffsetsDetected: duplicateOffsets,
                SparseOrZeroFillDetected: sparseOrZero,
                CacheInflationSuspected: cacheInflation,
                Warnings: warnings);

            var summaryParts = new List<string>();
            if (writeMetrics is not null)
                summaryParts.Add($"Write {writeMetrics.ThroughputMBps:0.0} MB/s ({writeMetrics.Iops:0.0} IOPS, P95 {writeMetrics.Latency.P95Ms:0.00} ms)");
            if (readMetrics is not null)
                summaryParts.Add($"Read {readMetrics.ThroughputMBps:0.0} MB/s ({readMetrics.Iops:0.0} IOPS, P95 {readMetrics.Latency.P95Ms:0.00} ms{(readMetrics.CacheSuspected ? ", cache suspected" : string.Empty)})");
            if (!integrityPassed)
                summaryParts.Add("INTEGRITY WARNING");

            return new BenchmarkRunRecord(
                RunId: runId,
                CompletedUtc: DateTimeOffset.UtcNow,
                VolumeIdentityHash: volumeIdentityHash,
                TargetDisplayName: targetDisplayName,
                Config: config,
                Succeeded: integrityPassed && (writeMetrics is not null || readMetrics is not null),
                Summary: string.Join(" · ", summaryParts),
                Write: writeMetrics,
                Read: readMetrics,
                Integrity: integrity);
        }
        catch (OperationCanceledException)
        {
            return FailedRecord(volumeIdentityHash, targetDisplayName, config, "Benchmark cancelled by user.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FailedRecord(volumeIdentityHash, targetDisplayName, config, $"Storage I/O error: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath) && !UsbTargetSafety.IsLinkOrReparsePoint(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public static BenchmarkComparisonResult Compare(BenchmarkRunRecord baseline, BenchmarkRunRecord current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);

        if (baseline.Config.Workload != current.Config.Workload ||
            baseline.Config.BlockSizeKiB != current.Config.BlockSizeKiB)
        {
            return new BenchmarkComparisonResult(
                Comparable: false,
                Note: $"Not directly comparable: baseline used {baseline.Config.Workload} @ {baseline.Config.BlockSizeKiB} KiB vs {current.Config.Workload} @ {current.Config.BlockSizeKiB} KiB.",
                null, null, null, null, null, null);
        }

        if ((baseline.Read?.BypassedCache ?? true) != (current.Read?.BypassedCache ?? true))
        {
            return new BenchmarkComparisonResult(
                Comparable: false,
                Note: "Not directly comparable: read cache-bypass mode differed between runs.",
                null, null, null, null, null, null);
        }

        static double? Pct(double? before, double? after) =>
            before is > 0 && after is not null ? Math.Round(((after.Value - before.Value) / before.Value) * 100.0, 1) : null;

        static double? Diff(double? before, double? after) =>
            before is not null && after is not null ? Math.Round(after.Value - before.Value, 3) : null;

        return new BenchmarkComparisonResult(
            Comparable: true,
            Note: $"Comparable profile ({current.Config.Workload}, {current.Config.BlockSizeKiB} KiB blocks).",
            WriteThroughputDeltaPercent: Pct(baseline.Write?.ThroughputMBps, current.Write?.ThroughputMBps),
            ReadThroughputDeltaPercent: Pct(baseline.Read?.ThroughputMBps, current.Read?.ThroughputMBps),
            WriteIopsDeltaPercent: Pct(baseline.Write?.Iops, current.Write?.Iops),
            ReadIopsDeltaPercent: Pct(baseline.Read?.Iops, current.Read?.Iops),
            WriteP95LatencyDeltaMs: Diff(baseline.Write?.Latency.P95Ms, current.Write?.Latency.P95Ms),
            ReadP95LatencyDeltaMs: Diff(baseline.Read?.Latency.P95Ms, current.Read?.Latency.P95Ms));
    }

    private static long[] BuildOffsets(int blockCount, int blockBytes, bool randomOrder, out bool allUnique)
    {
        var offsets = new long[blockCount];
        for (var i = 0; i < blockCount; i++) offsets[i] = (long)i * blockBytes;
        if (randomOrder)
        {
            Shuffle(offsets, Random.Shared);
        }

        allUnique = offsets.Distinct().Count() == offsets.Length;
        return offsets;
    }

    private static void Shuffle(long[] items, Random rng)
    {
        for (var i = items.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private static void FillDeterministicPattern(byte[] buffer, ulong seedBase, int blockIndex)
    {
        var state = seedBase ^ ((ulong)(uint)blockIndex * 0xBF58476D1CE4E5B9UL);
        // Fast SplitMix64 fill — guarantees high entropy & non-zero header/mid/tail bytes.
        var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan());
        for (var i = 0; i < span.Length; i++)
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            span[i] = z ^ (z >> 31);
        }
    }

    private static bool VerifyDeterministicSample(byte[] buffer, ulong seedBase, int blockIndex)
    {
        var state = seedBase ^ ((ulong)(uint)blockIndex * 0xBF58476D1CE4E5B9UL);
        var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan());
        if (span.Length == 0) return false;

        static ulong MixWord(ulong s)
        {
            var z = s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        // Verify first, middle, and last 64-bit words against exact SplitMix64 sequence.
        var mid = span.Length / 2;
        var last = span.Length - 1;
        var expectedFirst = MixWord(state + 0x9E3779B97F4A7C15UL);
        var expectedMid = MixWord(state + ((ulong)(mid + 1) * 0x9E3779B97F4A7C15UL));
        var expectedLast = MixWord(state + ((ulong)(last + 1) * 0x9E3779B97F4A7C15UL));
        return span[0] == expectedFirst && span[mid] == expectedMid && span[last] == expectedLast;
    }

    private static BenchmarkRunRecord FailedRecord(UsbTargetInfo target, BenchmarkRunConfig config, string reason) =>
        FailedRecord(
            StorageTelemetrySnapshot.ComputeIdentityHash(target.VolumeSerialNumber, target.DeviceSerialNumber, target.DeviceModel),
            target.DisplayName,
            config,
            reason);

    private static BenchmarkRunRecord FailedRecord(string idHash, string name, BenchmarkRunConfig config, string reason) =>
        new(
            RunId: Guid.NewGuid().ToString("N")[..12],
            CompletedUtc: DateTimeOffset.UtcNow,
            VolumeIdentityHash: idHash,
            TargetDisplayName: name,
            Config: config,
            Succeeded: false,
            Summary: reason,
            Write: null,
            Read: null,
            Integrity: new BenchmarkIntegrityCheck(false, false, false, false, false, [reason]));
}

/// <summary>Atomic history store and JSON/CSV exporter for Benchmark Center runs.</summary>
public sealed class BenchmarkHistoryStore
{
    private const int MaxEntries = 250;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
    private readonly string _path;

    public BenchmarkHistoryStore(string path) => _path = path ?? throw new ArgumentNullException(nameof(path));

    public IReadOnlyList<BenchmarkRunRecord> LoadAll()
    {
        try
        {
            if (!File.Exists(_path)) return Array.Empty<BenchmarkRunRecord>();
            var full = Path.GetFullPath(_path);
            var dir = Path.GetDirectoryName(full);
            var name = Path.GetFileName(full);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) ||
                !ForgerEMS.Core.Toolkit.ToolkitPaths.TryResolve(dir, name, out var resolved, out _))
            {
                return Array.Empty<BenchmarkRunRecord>();
            }

            return JsonSerializer.Deserialize<List<BenchmarkRunRecord>>(File.ReadAllText(resolved), JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Array.Empty<BenchmarkRunRecord>();
        }
    }

    public IReadOnlyList<BenchmarkRunRecord> Append(BenchmarkRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var list = LoadAll().ToList();
        list.Insert(0, record);
        if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
        StorageTelemetryHistoryStore.SaveAtomic(_path, JsonSerializer.Serialize(list, JsonOptions), overwrite: true);
        return list;
    }

    public static void ExportJson(IReadOnlyList<BenchmarkRunRecord> records, string destinationPath) =>
        StorageTelemetryHistoryStore.SaveAtomic(destinationPath, JsonSerializer.Serialize(records, JsonOptions), overwrite: false);

    public static void ExportCsv(IReadOnlyList<BenchmarkRunRecord> records, string destinationPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("RunId,CompletedUtc,TargetDisplayName,VolumeIdentityHash,Workload,BlockSizeKiB,TestSizeMiB,Succeeded,WriteMBps,WriteIops,WriteAvgMs,WriteP50Ms,WriteP95Ms,WriteP99Ms,ReadMBps,ReadIops,ReadAvgMs,ReadP50Ms,ReadP95Ms,ReadP99Ms,ReadBypassedCache,IntegrityPassed");
        foreach (var r in records)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                Csv(r.RunId),
                Csv(r.CompletedUtc.ToString("O", CultureInfo.InvariantCulture)),
                Csv(r.TargetDisplayName),
                Csv(r.VolumeIdentityHash),
                Csv(r.Config.Workload.ToString()),
                r.Config.BlockSizeKiB.ToString(CultureInfo.InvariantCulture),
                r.Config.TestSizeMiB.ToString(CultureInfo.InvariantCulture),
                r.Succeeded.ToString(),
                Num(r.Write?.ThroughputMBps),
                Num(r.Write?.Iops),
                Num(r.Write?.Latency.AverageMs),
                Num(r.Write?.Latency.P50Ms),
                Num(r.Write?.Latency.P95Ms),
                Num(r.Write?.Latency.P99Ms),
                Num(r.Read?.ThroughputMBps),
                Num(r.Read?.Iops),
                Num(r.Read?.Latency.AverageMs),
                Num(r.Read?.Latency.P50Ms),
                Num(r.Read?.Latency.P95Ms),
                Num(r.Read?.Latency.P99Ms),
                (r.Read?.BypassedCache ?? false).ToString(),
                r.Integrity.Passed.ToString()
            }));
        }

        StorageTelemetryHistoryStore.SaveAtomic(destinationPath, sb.ToString(), overwrite: false);
    }

    private static string Num(double? value) =>
        value is double v ? v.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    private static string Csv(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@') text = "'" + text;
        return $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}

/// <summary>
/// Parses optional user-installed fio (`--output-format=json`) and Microsoft DiskSpd (`-L -Rxml`)
/// outputs into BenchmarkRunRecord summaries without bundling external binaries.
/// </summary>
public static class ExternalBenchmarkParser
{
    public static BenchmarkRunRecord ParseFioJson(string json, string targetDisplayName, string volumeIdentityHash)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("fio JSON input is empty.");

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("jobs", out var jobs) ||
            jobs.ValueKind != JsonValueKind.Array ||
            jobs.GetArrayLength() == 0)
        {
            throw new InvalidDataException("fio JSON report does not contain a non-empty 'jobs' array.");
        }

        var job = jobs[0];
        var read = job.TryGetProperty("read", out var rEl) && rEl.ValueKind == JsonValueKind.Object ? rEl : default;
        var write = job.TryGetProperty("write", out var wEl) && wEl.ValueKind == JsonValueKind.Object ? wEl : default;

        static BenchmarkPhaseMetrics? ParseFioPhase(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            var ioBytes = el.TryGetProperty("io_bytes", out var b) && b.TryGetInt64(out var bv) ? bv : 0L;
            if (ioBytes <= 0) return null;
            var bwBytes = el.TryGetProperty("bw_bytes", out var bw) && bw.TryGetDouble(out var bwv) ? bwv : 0;
            var iops = el.TryGetProperty("iops", out var io) && io.TryGetDouble(out var iov) ? iov : 0;
            var runtimeMs = el.TryGetProperty("runtime", out var rt) && rt.TryGetInt64(out var rtv) ? rtv : 0;
            double avgMs = 0, p50 = 0, p95 = 0, p99 = 0, minMs = 0, maxMs = 0;
            if (el.TryGetProperty("clat_ns", out var clat) && clat.ValueKind == JsonValueKind.Object)
            {
                avgMs = (clat.TryGetProperty("mean", out var m) && m.TryGetDouble(out var mv) ? mv : 0) / 1_000_000.0;
                minMs = (clat.TryGetProperty("min", out var mn) && mn.TryGetDouble(out var mnv) ? mnv : 0) / 1_000_000.0;
                maxMs = (clat.TryGetProperty("max", out var mx) && mx.TryGetDouble(out var mxv) ? mxv : 0) / 1_000_000.0;
                if (clat.TryGetProperty("percentile", out var pct) && pct.ValueKind == JsonValueKind.Object)
                {
                    p50 = ReadPct(pct, "50.000000");
                    p95 = ReadPct(pct, "95.000000");
                    p99 = ReadPct(pct, "99.000000");
                }
            }

            return new BenchmarkPhaseMetrics(
                Math.Round(bwBytes / (1024.0 * 1024.0), 2),
                Math.Round(iops, 1),
                ioBytes,
                runtimeMs,
                new LatencyStats(Math.Round(avgMs, 3), Math.Round(minMs, 3), p50, p95, p99, Math.Round(maxMs, 3), 1),
                BypassedCache: true,
                CacheSuspected: false,
                UniqueBlocksTouched: 0);
        }

        static double ReadPct(JsonElement pct, string key) =>
            pct.TryGetProperty(key, out var val) && val.TryGetDouble(out var v) ? Math.Round(v / 1_000_000.0, 3) : 0;

        var w = ParseFioPhase(write);
        var r = ParseFioPhase(read);
        if (w is null && r is null)
            throw new InvalidDataException("fio JSON report contained neither read nor write I/O metrics.");

        var name = job.TryGetProperty("jobname", out var jn) ? jn.GetString() ?? "fio" : "fio";
        var blockKiB = TryParseFioBlockSizeKiB(job, doc.RootElement) ?? 1024;
        var workload = InferFioWorkload(job, doc.RootElement, w is not null, r is not null);
        return new BenchmarkRunRecord(
            RunId: "fio-" + Guid.NewGuid().ToString("N")[..8],
            CompletedUtc: DateTimeOffset.UtcNow,
            VolumeIdentityHash: volumeIdentityHash,
            TargetDisplayName: targetDisplayName,
            Config: new BenchmarkRunConfig(workload, blockKiB, 64, 30),
            Succeeded: true,
            Summary: $"Imported fio ({name}): Write {w?.ThroughputMBps ?? 0:0.0} MB/s · Read {r?.ThroughputMBps ?? 0:0.0} MB/s",
            Write: w,
            Read: r,
            Integrity: new BenchmarkIntegrityCheck(true, false, false, false, false, ["Imported from external fio JSON report."]));
    }

    /// <summary>
    /// Parses official Microsoft DiskSpd XML output (`diskspd -L -Rxml ...`) securely with DTD processing disabled.
    /// </summary>
    public static BenchmarkRunRecord ParseDiskSpdXml(string xml, string targetDisplayName, string volumeIdentityHash)
    {
        if (string.IsNullOrWhiteSpace(xml))
            throw new InvalidDataException("DiskSpd XML input is empty.");

        var settings = new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null
        };
        System.Xml.Linq.XDocument doc;
        try
        {
            using var sr = new StringReader(xml);
            using var reader = System.Xml.XmlReader.Create(sr, settings);
            doc = System.Xml.Linq.XDocument.Load(reader);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new InvalidDataException($"Invalid DiskSpd XML: {ex.Message}", ex);
        }

        var root = doc.Root ?? throw new InvalidDataException("DiskSpd XML root is missing.");
        var timespan = root.Elements("TimeSpan").FirstOrDefault(ts => ts.Element("TestTimeSeconds") is not null)
            ?? root.Descendants("TimeSpan").FirstOrDefault(ts => ts.Element("TestTimeSeconds") is not null)
            ?? throw new InvalidDataException("DiskSpd XML does not contain a results <TimeSpan> element.");

        var elapsedSec = ParseXmlDouble(timespan.Element("TestTimeSeconds")?.Value) ?? 1.0;
        if (elapsedSec <= 0) elapsedSec = 1.0;

        long readBytes = 0, readIos = 0, writeBytes = 0, writeIos = 0;
        foreach (var target in timespan.Descendants("Target"))
        {
            readBytes += ParseXmlLong(target.Element("ReadBytes")?.Value) ?? 0;
            readIos += ParseXmlLong(target.Element("ReadCount")?.Value) ?? 0;
            writeBytes += ParseXmlLong(target.Element("WriteBytes")?.Value) ?? 0;
            writeIos += ParseXmlLong(target.Element("WriteCount")?.Value) ?? 0;
        }

        var avgReadMs = ParseXmlDouble(timespan.Element("Latency")?.Element("AverageReadMilliseconds")?.Value) ?? 0;
        var avgWriteMs = ParseXmlDouble(timespan.Element("Latency")?.Element("AverageWriteMilliseconds")?.Value) ?? 0;
        var p50Read = ReadDiskSpdPercentile(timespan, 50, isWrite: false);
        var p95Read = ReadDiskSpdPercentile(timespan, 95, isWrite: false);
        var p99Read = ReadDiskSpdPercentile(timespan, 99, isWrite: false);
        var p50Write = ReadDiskSpdPercentile(timespan, 50, isWrite: true);
        var p95Write = ReadDiskSpdPercentile(timespan, 95, isWrite: true);
        var p99Write = ReadDiskSpdPercentile(timespan, 99, isWrite: true);

        BenchmarkPhaseMetrics? readPhase = readBytes > 0
            ? new BenchmarkPhaseMetrics(
                ThroughputMBps: Math.Round((readBytes / (1024.0 * 1024.0)) / elapsedSec, 2),
                Iops: Math.Round(readIos / elapsedSec, 1),
                BytesTransferred: readBytes,
                ElapsedMs: (long)Math.Round(elapsedSec * 1000.0),
                Latency: new LatencyStats(Math.Round(avgReadMs, 3), 0, p50Read, p95Read, p99Read, p99Read, (int)Math.Min(readIos, int.MaxValue)),
                BypassedCache: true,
                CacheSuspected: false,
                UniqueBlocksTouched: 0)
            : null;

        BenchmarkPhaseMetrics? writePhase = writeBytes > 0
            ? new BenchmarkPhaseMetrics(
                ThroughputMBps: Math.Round((writeBytes / (1024.0 * 1024.0)) / elapsedSec, 2),
                Iops: Math.Round(writeIos / elapsedSec, 1),
                BytesTransferred: writeBytes,
                ElapsedMs: (long)Math.Round(elapsedSec * 1000.0),
                Latency: new LatencyStats(Math.Round(avgWriteMs, 3), 0, p50Write, p95Write, p99Write, p99Write, (int)Math.Min(writeIos, int.MaxValue)),
                BypassedCache: true,
                CacheSuspected: false,
                UniqueBlocksTouched: 0)
            : null;

        if (readPhase is null && writePhase is null)
            throw new InvalidDataException("DiskSpd XML contained no read or write byte counters.");

        var blockBytes = ParseXmlLong(root.Descendants("BlockSize").FirstOrDefault()?.Value);
        var blockKiB = blockBytes is > 0 && BenchmarkRunConfig.SupportedBlockSizesKiB.Contains((int)(blockBytes.Value / 1024))
            ? (int)(blockBytes.Value / 1024)
            : 1024;
        var isRandom = root.Descendants("Random").Any();
        var workload = (isRandom, writePhase is not null, readPhase is not null) switch
        {
            (true, true, true) => BenchmarkWorkload.RandomReadWrite,
            (true, true, false) => BenchmarkWorkload.RandomWrite,
            (true, false, true) => BenchmarkWorkload.RandomRead,
            (false, true, false) => BenchmarkWorkload.SequentialWrite,
            (false, false, true) => BenchmarkWorkload.SequentialRead,
            _ => BenchmarkWorkload.SequentialReadWrite
        };

        return new BenchmarkRunRecord(
            RunId: "dspd-" + Guid.NewGuid().ToString("N")[..8],
            CompletedUtc: DateTimeOffset.UtcNow,
            VolumeIdentityHash: volumeIdentityHash,
            TargetDisplayName: targetDisplayName,
            Config: new BenchmarkRunConfig(workload, blockKiB, 64, (int)Math.Clamp(Math.Round(elapsedSec), 1, 300)),
            Succeeded: true,
            Summary: $"Imported DiskSpd: Write {writePhase?.ThroughputMBps ?? 0:0.0} MB/s · Read {readPhase?.ThroughputMBps ?? 0:0.0} MB/s",
            Write: writePhase,
            Read: readPhase,
            Integrity: new BenchmarkIntegrityCheck(true, false, false, false, false, ["Imported from external Microsoft DiskSpd XML report."]));
    }

    private static int? TryParseFioBlockSizeKiB(JsonElement job, JsonElement root)
    {
        static string? Lookup(JsonElement parent, string optName)
        {
            if (parent.TryGetProperty("job options", out var jo) && jo.ValueKind == JsonValueKind.Object &&
                jo.TryGetProperty(optName, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString();
            if (parent.TryGetProperty("global options", out var go) && go.ValueKind == JsonValueKind.Object &&
                go.TryGetProperty(optName, out var gv) && gv.ValueKind == JsonValueKind.String)
                return gv.GetString();
            return null;
        }

        var raw = Lookup(job, "bs") ?? Lookup(root, "bs");
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim().ToLowerInvariant();
        int? kib = null;
        if (trimmed.EndsWith('m') && int.TryParse(trimmed[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m))
            kib = m * 1024;
        else if (trimmed.EndsWith('k') && int.TryParse(trimmed[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var k))
            kib = k;
        else if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) && b >= 4096)
            kib = b / 1024;

        return kib is int val && BenchmarkRunConfig.SupportedBlockSizesKiB.Contains(val) ? val : null;
    }

    private static BenchmarkWorkload InferFioWorkload(JsonElement job, JsonElement root, bool hasWrite, bool hasRead)
    {
        string? rw = null;
        if (job.TryGetProperty("job options", out var jo) && jo.ValueKind == JsonValueKind.Object &&
            jo.TryGetProperty("rw", out var v) && v.ValueKind == JsonValueKind.String)
            rw = v.GetString();
        else if (root.TryGetProperty("global options", out var go) && go.ValueKind == JsonValueKind.Object &&
                 go.TryGetProperty("rw", out var gv) && gv.ValueKind == JsonValueKind.String)
            rw = gv.GetString();

        var isRand = rw is not null && rw.Contains("rand", StringComparison.OrdinalIgnoreCase);
        return (isRand, hasWrite, hasRead) switch
        {
            (true, true, true) => BenchmarkWorkload.RandomReadWrite,
            (true, true, false) => BenchmarkWorkload.RandomWrite,
            (true, false, true) => BenchmarkWorkload.RandomRead,
            (false, true, false) => BenchmarkWorkload.SequentialWrite,
            (false, false, true) => BenchmarkWorkload.SequentialRead,
            _ => BenchmarkWorkload.SequentialReadWrite
        };
    }

    private static double ReadDiskSpdPercentile(System.Xml.Linq.XElement timespan, int percentile, bool isWrite)
    {
        var bucket = timespan.Descendants("Bucket")
            .FirstOrDefault(b => ParseXmlDouble(b.Element("Percentile")?.Value) is double p && Math.Abs(p - percentile) < 0.01);
        if (bucket is null) return 0;
        var elName = isWrite ? "WriteMilliseconds" : "ReadMilliseconds";
        var val = ParseXmlDouble(bucket.Element(elName)?.Value) ?? ParseXmlDouble(bucket.Element("TotalMilliseconds")?.Value) ?? 0;
        return Math.Round(val, 3);
    }

    private static double? ParseXmlDouble(string? raw) =>
        double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static long? ParseXmlLong(string? raw) =>
        long.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}
