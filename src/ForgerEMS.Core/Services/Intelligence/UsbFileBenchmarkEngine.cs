using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.Storage;

namespace VentoyToolkitSetup.Wpf.Services.Intelligence;

public enum FileBenchmarkProfile { Standard, Sequential, Random }

/// <summary>One outstanding file operation at a time, including final write flush.</summary>
public static class UsbFileBenchmarkEngine
{
    public static async Task<UsbIntelligenceBenchmarkResult> RunAsync(
        UsbTargetInfo target,
        UsbSpeedClassification? wmiHeuristic,
        CancellationToken cancellationToken = default,
        FileBenchmarkProfile profile = FileBenchmarkProfile.Standard, int blockKiB = 4096)
    {
        if (!UsbTargetSafety.IsSafeForBenchmark(target, out var blockReason))
        {
            return UsbIntelligenceBenchmarkResult.Failed(blockReason, UsbNativeBenchmarkEndKind.ValidationBlocked);
        }

        if (!Enum.IsDefined(profile) || blockKiB is not (64 or 1024 or 4096))
            throw new ArgumentOutOfRangeException(nameof(blockKiB));

        var testSizeMb = UsbBenchmarkAccuracy.SelectTestSizeMb(target.FreeBytes);
        var marginMb = 128L;
        if (target.FreeBytes < (testSizeMb + marginMb) * 1024L * 1024)
        {
            return UsbIntelligenceBenchmarkResult.Failed(
                $"Not enough free space for a {testSizeMb} MB test plus safety margin.",
                UsbNativeBenchmarkEndKind.ValidationBlocked);
        }

        var root = Path.TrimEndingDirectorySeparator(target.RootPath);
        if (UsbTargetSafety.IsLinkOrReparsePoint(target.RootPath))
        {
            return UsbIntelligenceBenchmarkResult.Failed(
                $"The target folder {target.RootPath} is a link to another place. Select the actual drive and try again.",
                UsbNativeBenchmarkEndKind.ValidationBlocked);
        }

        var fileName = ".forgerems-benchmark-" + Guid.NewGuid().ToString("N") + ".tmp";
        var path = Path.Combine(root, fileName);
        var targetBytes = (long)testSizeMb * 1024L * 1024L;
        var buffer = new byte[blockKiB * 1024];
        var offsets = BuildRandomReadOffsets(targetBytes, buffer.Length);
        var bypassedCache = false;
        Random.Shared.NextBytes(buffer);

        double writeMbps;
        double readMbps;
        long writeMs;
        long readMs;
        long actualReadBytes;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var writeWatch = Stopwatch.StartNew();
            await using (var stream = new FileStream(
                             path,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             buffer.Length,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var written = 0L;
                while (written < targetBytes)
                {
                    var count = (int)Math.Min(buffer.Length, targetBytes - written);
                    if (profile == FileBenchmarkProfile.Random)
                        stream.Position = offsets[(int)(written / buffer.Length)];
                    await stream.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    written += count;
                }

                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            writeWatch.Stop();
            writeMs = writeWatch.ElapsedMilliseconds;
            var writeSec = Math.Max(writeWatch.Elapsed.TotalSeconds, 0.001);
            writeMbps = Math.Round((targetBytes / (1024.0 * 1024.0)) / writeSec, 1);

            cancellationToken.ThrowIfCancellationRequested();

            if (profile == FileBenchmarkProfile.Sequential)
                Array.Sort(offsets);
            var readBytes = 0L;
            var readWatch = Stopwatch.StartNew();
            await using (var reader = MediaReader.Open(path, buffer.Length))
            {
                bypassedCache = reader.BypassesCache;
                foreach (var offset in offsets)
                {
                    reader.Seek(offset);
                    var wanted = (int)Math.Min(buffer.Length, targetBytes - offset);
                    var received = await reader.ReadAsync(buffer, wanted, cancellationToken).ConfigureAwait(false);
                    if (received != wanted) throw new EndOfStreamException("Incomplete benchmark read.");
                    readBytes += received;
                }
            }

            readWatch.Stop();
            readMs = readWatch.ElapsedMilliseconds;
            actualReadBytes = readBytes;
            var readSec = Math.Max(readWatch.Elapsed.TotalSeconds, 0.001);
            readMbps = Math.Round((readBytes / (1024.0 * 1024.0)) / readSec, 1);
        }
        catch (OperationCanceledException)
        {
            TryDelete(path);
            var msg = cancellationToken.IsCancellationRequested
                ? "Benchmark stopped: cancellation was requested."
                : "Benchmark stopped: operation was canceled before completion.";
            return UsbIntelligenceBenchmarkResult.Failed(msg, UsbNativeBenchmarkEndKind.OperationCanceled);
        }
        catch (Exception ex)
        {
            TryDelete(path);
            return UsbIntelligenceBenchmarkResult.Failed(ex.Message, UsbNativeBenchmarkEndKind.IoOrSystemError);
        }

        TryDelete(path);

        var durationMs = (int)Math.Min(int.MaxValue, writeMs + readMs);
        var accuracy = UsbBenchmarkAccuracy.Assess(writeMbps, readMbps, wmiHeuristic, target);
        var (cls, conf, reason) = UsbMeasurementClassifier.Classify(writeMbps, readMbps, wmiHeuristic);
        var benchConf = Math.Clamp(Math.Min(95, conf + 12) - accuracy.ConfidencePenalty, 20, 95);
        var detailReason = string.IsNullOrWhiteSpace(accuracy.Reason)
            ? reason
            : $"{reason} {accuracy.Reason}".Trim();
        var summarySuffix = accuracy.ReadLikelyCached || accuracy.ReadIsEstimate
            ? " Read may be cached; treat read speed as an estimate."
            : string.Empty;

        return new UsbIntelligenceBenchmarkResult
        {
            Succeeded = true,
            ProfileName = profile.ToString(),
            BlockKiB = blockKiB,
            ReadBypassedCache = bypassedCache,
            EndKind = UsbNativeBenchmarkEndKind.Success,
            WriteSpeedMBps = writeMbps,
            ReadSpeedMBps = readMbps,
            VerifiedWriteMbps = writeMbps,
            VerifiedReadMbps = accuracy.ReadLikelyCached || accuracy.ReadIsEstimate ? null : readMbps,
            RawReadMbps = accuracy.ReadLikelyCached || accuracy.ReadIsEstimate ? readMbps : null,
            IsReadCacheSuspected = accuracy.ReadLikelyCached || accuracy.ReadIsEstimate,
            ReadVerificationStatus = accuracy.ReadLikelyCached || accuracy.ReadIsEstimate ? "Unverified / cache suspected" : "Verified",
            DurationMs = durationMs,
            TestSizeMb = testSizeMb,
            Classification = cls,
            ConfidenceScore = benchConf,
            Timestamp = DateTimeOffset.UtcNow,
            SummaryLine =
                $"Measured {writeMbps:0.0} MB/s write, {readMbps:0.0} MB/s read ({testSizeMb} MB sample). {cls}. Confidence: {accuracy.ConfidenceLabel}.{summarySuffix}",
            DetailReason = detailReason,
            ActualBytesWritten = targetBytes,
            ActualBytesRead = actualReadBytes,
            WriteElapsedMs = writeMs,
            ReadElapsedMs = readMs,
            ReadLikelyCached = accuracy.ReadLikelyCached,
            ReadIsEstimate = accuracy.ReadIsEstimate,
            BenchmarkConfidence = accuracy.ConfidenceLabel,
            AccuracyWarning = accuracy.Reason
        };
    }

    private static long[] BuildRandomReadOffsets(long targetBytes, int blockSize)
    {
        var blockCount = Math.Max(1, (int)(targetBytes / blockSize));
        var offsets = new long[blockCount];
        for (var i = 0; i < offsets.Length; i++)
        {
            offsets[i] = (long)i * blockSize;
        }

        var rng = new Random(unchecked((int)targetBytes ^ 0x5f3759df));
        for (var i = offsets.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (offsets[i], offsets[j]) = (offsets[j], offsets[i]);
        }

        return offsets;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort
        }
    }
}
