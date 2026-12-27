using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Backup;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Services;
using ForgerEMS.Core.Services.DriveValidation;
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Services.UpdateTrust;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

/// <summary>
/// Windows/Core parity test suite verifying Phase III Storage Intelligence, Benchmark Center,
/// Capacity Validator (virtual counterfeit media), Toolkit Manager 3.0, Backup &amp; Recovery Center,
/// and TUF-aligned Production Update Trust on Windows CI.
/// </summary>
public sealed class PhaseThreeCoreTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-wpf-p3-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch { }
    }

    private static string RepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repo file '{relativePath}'.");
    }

    [Fact]
    public void SmartctlJsonParser_DistinguishesUnavailableUsbBridgeFromSmartFailure()
    {
        var bridgeBlocked = """
        {
          "smartctl": {
            "exit_status": 2,
            "messages": [{ "string": "Read Device Identity failed: scsi error unsupported field in scsi command" }]
          }
        }
        """;
        var unavail = SmartctlJsonParser.Parse(bridgeBlocked);
        Assert.False(unavail.DeviceOpened);
        Assert.Equal(TelemetryState.Unavailable, unavail.SmartStatus.State);

        var failing = """
        {
          "smartctl": { "exit_status": 8 },
          "model_name": "NVMe Failing SSD",
          "device": { "protocol": "NVMe" },
          "smart_status": { "passed": false },
          "nvme_smart_health_information_log": {
            "critical_warning": 1,
            "temperature": 76,
            "available_spare": 4,
            "percentage_used": 98,
            "media_errors": 12
          }
        }
        """;
        var failed = SmartctlJsonParser.Parse(failing);
        Assert.True(failed.DeviceOpened);
        Assert.Equal(TelemetryState.Failed, failed.SmartStatus.State);
        Assert.Equal(TelemetryState.Failed, failed.TemperatureCelsius.State);
        Assert.Equal(TelemetryState.Failed, failed.EndurancePercentRemaining.State);
        Assert.Equal(TelemetryState.Failed, failed.MediaErrors.State);
    }

    [Fact]
    public async Task BenchmarkSuiteEngine_ProducesLatencyPercentilesAndCleansUpTempFile()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_work, "bench")).FullName;
        var existing = Path.Combine(dir, "preserve.txt");
        File.WriteAllText(existing, "untouched");

        var run = await BenchmarkSuiteEngine.RunInDirectoryAsync(
            dir, "win-vol-hash", "Windows Test Volume",
            new BenchmarkRunConfig(BenchmarkWorkload.SequentialReadWrite, BlockSizeKiB: 256, TestSizeMiB: 4, MaxDurationSeconds: 15));

        Assert.True(run.Succeeded, run.Summary);
        Assert.NotNull(run.Write);
        Assert.NotNull(run.Read);
        Assert.True(run.Write!.Latency.P50Ms <= run.Write.Latency.P95Ms);
        Assert.True(run.Write.Latency.P95Ms <= run.Write.Latency.P99Ms);
        Assert.True(run.Integrity.Passed);
        Assert.Equal("untouched", File.ReadAllText(existing));
        Assert.Single(Directory.GetFileSystemEntries(dir));
    }

    private sealed class FakeWraparoundMedium : ICapacityChunkMedium
    {
        private readonly int _backingChunks;
        private readonly Dictionary<int, byte[]> _cells = new();

        public FakeWraparoundMedium(int advertisedChunks, int backingChunks, int chunkBytes)
        {
            _backingChunks = backingChunks;
            AdvertisedCapacityBytes = (long)advertisedChunks * chunkBytes;
            AvailableCapacityBytes = AdvertisedCapacityBytes;
        }

        public long AdvertisedCapacityBytes { get; }
        public long AvailableCapacityBytes { get; }
        public bool ReadBypassesCache => true;

        public Task WriteChunkAsync(int chunkIndex, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            _cells[chunkIndex % _backingChunks] = data.ToArray();
            return Task.CompletedTask;
        }

        public Task<int> ReadChunkAsync(int chunkIndex, Memory<byte> destination, CancellationToken cancellationToken)
        {
            var data = _cells[chunkIndex % _backingChunks];
            data.CopyTo(destination);
            return Task.FromResult(data.Length);
        }

        public void Dispose() => _cells.Clear();
    }

    [Fact]
    public async Task CapacityValidationEngine_DetectsCounterfeitWraparoundAliasing()
    {
        const int chunk = 16 * 1024;
        using var fake = new FakeWraparoundMedium(advertisedChunks: 16, backingChunks: 4, chunkBytes: chunk);
        var report = await CapacityValidationEngine.RunAsync(fake, "Counterfeit USB", 16 * chunk, chunk, CapacityCoverageScope.FullFreeSpace);
        Assert.False(report.Passed);
        Assert.Equal(CapacityFailureKind.AddressAliasing, report.PrimaryFailure);
        Assert.Equal(4L * chunk, report.AliasingStrideBytes);
        Assert.Equal(4L * chunk, report.EstimatedGenuineCapacityBytes);
    }

    [Fact]
    public async Task ToolkitManager3AndBackupCenter_ResolveAll10ProfilesAndPreserveUserData()
    {
        var manifest = ToolkitManifest.Load(RepoFile("manifests/ForgerEMS.updates.json"));
        Assert.Equal(10, CuratedToolkitProfiles.All.Count);
        foreach (var profile in CuratedToolkitProfiles.All)
        {
            Assert.NotEmpty(CuratedToolkitProfiles.ResolveItems(manifest, profile));
        }

        var source = Directory.CreateDirectory(Path.Combine(_work, "src")).FullName;
        var dest = Directory.CreateDirectory(Path.Combine(_work, "dst")).FullName;
        var item = manifest.Items.First(i => i.Kind == ToolkitItemKind.ManagedFile && i.CategoryId == ToolkitCategories.Core);
        Assert.True(ToolkitPaths.TryResolve(source, item.Destination, out var srcPath, out _));
        Directory.CreateDirectory(Path.GetDirectoryName(srcPath)!);
        File.WriteAllText(srcPath, "forgerems-owned-payload");
        var ledger = OwnedFileLedger.Load(source);
        ledger.Record(item.Destination, srcPath, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(srcPath))).ToLowerInvariant());
        ledger.Save();

        File.WriteAllText(Path.Combine(dest, "my-user-file.txt"), "must-survive");

        var center = new ToolkitBackupCenter(Path.Combine(_work, "backups"));
        var backup = await center.CreateBackupAsync(source, manifest, "windows-recovery", [ToolkitCategories.Core], includeOwnedFiles: true, preferZstdCompression: true);
        var backupDir = Path.Combine(center.BackupsRoot, backup.BackupId);
        Assert.True(ToolkitBackupCenter.VerifyBackup(backupDir).Valid);

        var restore = ToolkitBackupCenter.RestoreToTarget(backupDir, dest, manifest, restoreOwnedFiles: true);
        Assert.True(restore.Succeeded, restore.Summary);
        Assert.Equal(1, restore.FilesRestored);
        Assert.Equal("must-survive", File.ReadAllText(Path.Combine(dest, "my-user-file.txt")));
    }

    [Fact]
    public void ProductionUpdateTrustEngine_RequiresQuorumRotationAndBlocksRollbacks()
    {
        using var r1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var r2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rel = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var r1Id = ProductionUpdateTrustEngine.ComputeKeyId(r1.ExportSubjectPublicKeyInfoPem());
        var r2Id = ProductionUpdateTrustEngine.ComputeKeyId(r2.ExportSubjectPublicKeyInfoPem());
        var relId = ProductionUpdateTrustEngine.ComputeKeyId(rel.ExportSubjectPublicKeyInfoPem());

        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        var meta = new TrustRootMetadata(
            1, 1, "Forger Digital Solutions", now.AddDays(-1), now.AddDays(90), 2, 1,
            new Dictionary<string, string>
            {
                [r1Id] = r1.ExportSubjectPublicKeyInfoPem(),
                [r2Id] = r2.ExportSubjectPublicKeyInfoPem(),
                [relId] = rel.ExportSubjectPublicKeyInfoPem()
            },
            [r1Id, r2Id], [relId], Array.Empty<string>());

        var rootEnv = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(meta), (r1Id, r1), (r2Id, r2));
        var statePath = Path.Combine(_work, "trust.json");
        var engine = ProductionUpdateTrustEngine.Initialize(statePath, rootEnv, now);

        var bytes = "win-installer-zip"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        var commit = new string('b', 40);
        var manifest = new SignedReleaseManifest(
            "ForgerEMS", "Forger Digital Solutions", "preview", commit, "win-x64",
            "ForgerEMS.zip", "1.4.0-preview.5", 20, now.AddHours(-1), now.AddDays(5), sha);
        var relEnv = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(manifest), (relId, rel));
        var req = new ReleaseVerificationRequest("preview", commit, "win-x64", "ForgerEMS.zip", "1.4.0-preview.4");

        using (var s = new MemoryStream(bytes))
        {
            var result = engine.VerifyAndAcceptRelease(relEnv, req, s, now);
            Assert.True(result.AuthenticodeStillRequiredOnWindows);
            Assert.False(result.UnattendedUnsignedInstallAllowed);
        }

        // Reinitializing from disk enforces persisted sequence watermark against rollback.
        var restarted = ProductionUpdateTrustEngine.Initialize(statePath, rootEnv, now);
        using (var s = new MemoryStream(bytes))
        {
            Assert.Throws<InvalidDataException>(() => restarted.VerifyAndAcceptRelease(relEnv, req, s, now));
        }

        // Tampering with persisted state to inject an unchained self-signed v99 root MUST be rejected.
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var attId = ProductionUpdateTrustEngine.ComputeKeyId(attacker.ExportSubjectPublicKeyInfoPem());
        var forgedMeta = new TrustRootMetadata(
            1, 99, "Forger Digital Solutions", now.AddDays(-1), now.AddDays(365), 1, 1,
            new Dictionary<string, string> { [attId] = attacker.ExportSubjectPublicKeyInfoPem() },
            [attId], [attId], Array.Empty<string>());
        var forgedEnv = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(forgedMeta), (attId, attacker));
        File.WriteAllText(statePath, JsonSerializer.Serialize(
            new PersistentTrustState(1, 99, forgedEnv, new Dictionary<string, ChannelWatermark>(), Array.Empty<SignedEnvelope>())));
        Assert.Throws<InvalidDataException>(() => ProductionUpdateTrustEngine.Initialize(statePath, rootEnv, now));
    }

    [Fact]
    public void PhaseThreeHardening_ProtectsUserFilesParsesDiskSpdXmlAndBlocksProtectedRoots()
    {
        var cacheDir = Directory.CreateDirectory(Path.Combine(_work, "win-cache")).FullName;
        var usbDir = Directory.CreateDirectory(Path.Combine(_work, "win-usb")).FullName;
        var payload = "verified-win-payload"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(cacheDir, sha + ".bin"), payload);

        var existing = Path.Combine(usbDir, "Tools", "keep.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        File.WriteAllText(existing, "user-private-file");

        var cache = new ToolkitDownloadCache(cacheDir);
        Assert.False(cache.TryCopyVerifiedTo(sha, usbDir, @"Tools\keep.zip", out _));
        Assert.Equal("user-private-file", File.ReadAllText(existing));

        const string diskSpdXml = """
            <Results>
              <TimeSpan>
                <TestTimeSeconds>5.0</TestTimeSeconds>
                <Thread><Target><ReadBytes>524288000</ReadBytes><ReadCount>500</ReadCount><WriteBytes>262144000</WriteBytes><WriteCount>250</WriteCount></Target></Thread>
                <Latency>
                  <AverageReadMilliseconds>1.2</AverageReadMilliseconds>
                  <AverageWriteMilliseconds>2.4</AverageWriteMilliseconds>
                  <Bucket><Percentile>95</Percentile><ReadMilliseconds>2.5</ReadMilliseconds><WriteMilliseconds>4.5</WriteMilliseconds></Bucket>
                </Latency>
              </TimeSpan>
            </Results>
            """;
        var parsed = ExternalBenchmarkParser.ParseDiskSpdXml(diskSpdXml, "USB Test", "hash-win");
        Assert.True(parsed.Succeeded);
        Assert.Equal(100.0, parsed.Read!.ThroughputMBps);
        Assert.Equal(50.0, parsed.Write!.ThroughputMBps);

        var unidentifiable = SmartctlJsonParser.Parse("""{"smartctl":{"exit_status":1,"messages":[{"string":"Unable to detect device type"}]}}""");
        Assert.False(unidentifiable.DeviceOpened);
    }

    [Fact]
    public void ManifestValidationAndRebuildCancellationFaultInjection_WorkOnWindows()
    {
        Assert.Throws<InvalidDataException>(() => ToolkitManifest.Parse(
            """{"items":[{"name":"Bad","dest":"Tools\\CON.exe","url":"https://example.com/a"}]}"""));
        Assert.Throws<InvalidDataException>(() => ToolkitManifest.Parse(
            """{"items":[{"name":"Bad","dest":"Tools/a.bin","url":"http://insecure.example/a"}]}"""));
        Assert.Throws<InvalidDataException>(() => ToolkitManifest.Parse(
            """{"items":[{"name":"Bad","dest":"Tools/a.bin","url":"https://example.com/a","sha256":"bad"}]}"""));

        var drive = Directory.CreateDirectory(Path.Combine(_work, "win-rebuild-fault")).FullName;
        var manifest = ToolkitManifest.Parse("""
            {
              "coreVersion": "test",
              "items": [
                { "name": "Alpha", "type": "file", "dest": "Tools/alpha.bin", "url": "https://example.com/alpha.bin" },
                { "name": "Beta", "type": "file", "dest": "Tools/beta.bin", "url": "https://example.com/beta.bin" }
              ]
            }
            """);
        var tools = Directory.CreateDirectory(Path.Combine(drive, "Tools")).FullName;
        var a = Path.Combine(tools, "alpha.bin");
        var b = Path.Combine(tools, "beta.bin");
        var keep = Path.Combine(drive, "keep.txt");
        File.WriteAllText(a, "alpha");
        File.WriteAllText(b, "beta");
        File.WriteAllText(keep, "private");
        var ledger = OwnedFileLedger.Load(drive);
        ledger.Record("Tools/alpha.bin", a, OwnedFileLedger.Hash(a));
        ledger.Record("Tools/beta.bin", b, OwnedFileLedger.Hash(b));
        ledger.Save();

        var plan = ToolkitRebuild.Plan(drive, manifest, includeDownloads: true);
        using var cts = new CancellationTokenSource();
        var count = 0;
        Assert.Throws<OperationCanceledException>(() =>
            ToolkitRebuild.Apply(drive, plan, beforeDelete: _ => { if (++count == 2) cts.Cancel(); }, cts.Token));

        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.Equal("private", File.ReadAllText(keep));
        var reloaded = OwnedFileLedger.Load(drive);
        Assert.Throws<KeyNotFoundException>(() => reloaded.RecordedDigest("Tools/alpha.bin"));
        Assert.Equal(OwnedFileLedger.Hash(b), reloaded.RecordedDigest("Tools/beta.bin"));
    }
}
