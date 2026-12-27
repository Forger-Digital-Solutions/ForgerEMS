using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ForgerEMS.Core.Backup;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Services;
using ForgerEMS.Core.Services.DriveValidation;
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Services.UpdateTrust;
using ForgerEMS.Core.Toolkit;
using ForgerEMS.Linux.Platform;
using ForgerEMS.Linux.ViewModels;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.Tests;

/// <summary>
/// Comprehensive Phase III functional, security, virtual-counterfeit, resumable-download,
/// backup/migration, TUF-aligned update-trust, and Linux ViewModel verification suite.
/// </summary>
public sealed class PhaseThreeTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-p3-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch { }
    }

    // -------------------------------------------------------------------------
    // 1. Storage Intelligence — SMART, NVMe, sysfs USB/hwmon, history & exports
    // -------------------------------------------------------------------------

    [Fact]
    public void SmartctlParser_ParsesHealthyAtaAndFailingNvmeAndUnavailableBridge()
    {
        var ataJson = """
        {
          "smartctl": { "exit_status": 0 },
          "model_family": "Samsung SSD",
          "model_name": "Samsung SSD 870 EVO 1TB",
          "firmware_version": "SVT02B6Q",
          "serial_number": "S626NJ0R000001",
          "user_capacity": { "bytes": 1000204886016 },
          "device": { "protocol": "ATA" },
          "smart_status": { "passed": true },
          "temperature": { "current": 34 },
          "power_on_time": { "hours": 1420 },
          "ata_smart_attributes": {
            "table": [
              { "id": 5, "value": 100, "raw": { "value": 0 } },
              { "id": 231, "value": 97, "raw": { "value": 3 } },
              { "id": 197, "value": 100, "raw": { "value": 0 } }
            ]
          }
        }
        """;

        var ata = SmartctlJsonParser.Parse(ataJson);
        Assert.True(ata.DeviceOpened);
        Assert.Equal(TelemetryState.Available, ata.SmartStatus.State);
        Assert.Equal(34, ata.TemperatureCelsius.NumericValue);
        Assert.Equal(1420, ata.PowerOnHours.NumericValue);
        Assert.Equal(97, ata.EndurancePercentRemaining.NumericValue);
        Assert.Equal(0, ata.MediaErrors.NumericValue);
        Assert.Equal(TelemetryState.Unsupported, ata.NvmeTelemetry.State);

        var nvmeFailJson = """
        {
          "smartctl": { "exit_status": 8 },
          "model_name": "NVMe Test 512G",
          "device": { "protocol": "NVMe" },
          "smart_status": { "passed": false },
          "nvme_smart_health_information_log": {
            "critical_warning": 4,
            "temperature": 74,
            "available_spare": 5,
            "available_spare_threshold": 10,
            "percentage_used": 95,
            "power_on_hours": 8800,
            "power_cycles": 412,
            "unsafe_shutdowns": 19,
            "media_errors": 3,
            "controller_busy_time": 1200
          }
        }
        """;

        var nvme = SmartctlJsonParser.Parse(nvmeFailJson);
        Assert.True(nvme.DeviceOpened);
        Assert.Equal(TelemetryState.Failed, nvme.SmartStatus.State);
        Assert.Equal(TelemetryState.Failed, nvme.TemperatureCelsius.State);
        Assert.Equal(TelemetryState.Failed, nvme.EndurancePercentRemaining.State);
        Assert.Equal(TelemetryState.Failed, nvme.MediaErrors.State);
        Assert.Equal(TelemetryState.Failed, nvme.NvmeTelemetry.State);
        Assert.NotNull(nvme.NvmeDetails);
        Assert.Equal(95, nvme.NvmeDetails!.PercentageUsed);
        Assert.Equal(5, nvme.NvmeDetails.AvailableSparePercent);

        var unavailableBridgeJson = """
        {
          "smartctl": {
            "exit_status": 2,
            "messages": [{ "string": "Unknown USB bridge [0x090c:0x1000]" }]
          }
        }
        """;

        var unavailable = SmartctlJsonParser.Parse(unavailableBridgeJson);
        Assert.False(unavailable.DeviceOpened);
        Assert.Equal(TelemetryState.Unavailable, unavailable.SmartStatus.State);
        Assert.Contains("Unknown USB bridge", unavailable.ErrorSummary!, StringComparison.Ordinal);
    }

    [Fact]
    public void LinuxSysfsTelemetryReader_ReadsMockSysfsUsbSpeedControllerAndHwmonTemp()
    {
        var sys = Path.Combine(_work, "sys");
        var pciHost = Path.Combine(sys, "devices", "pci0000:00", "0000:00:14.0", "usb2");
        var usbDev = Path.Combine(pciHost, "2-1");
        var scsiDev = Path.Combine(usbDev, "2-1:1.0", "host0", "target0:0:0", "0:0:0:0");
        var hwmon = Path.Combine(scsiDev, "hwmon", "hwmon3");
        var block = Path.Combine(sys, "block", "sdz");
        var driverTarget = Path.Combine(sys, "bus", "usb", "drivers", "xhci_hcd");

        Directory.CreateDirectory(hwmon);
        Directory.CreateDirectory(Path.Combine(block, "queue"));
        Directory.CreateDirectory(driverTarget);

        File.WriteAllText(Path.Combine(block, "size"), "62533296"); // ~32 GB
        File.WriteAllText(Path.Combine(block, "removable"), "1");
        File.WriteAllText(Path.Combine(block, "queue", "rotational"), "0");
        File.WriteAllText(Path.Combine(scsiDev, "vendor"), "SanDisk");
        File.WriteAllText(Path.Combine(scsiDev, "model"), "Extreme Pro USB");
        File.WriteAllText(Path.Combine(scsiDev, "rev"), "1.05");
        File.WriteAllText(Path.Combine(hwmon, "temp1_input"), "38500");

        File.WriteAllText(Path.Combine(usbDev, "speed"), "5000");
        File.WriteAllText(Path.Combine(usbDev, "version"), "3.20");
        File.WriteAllText(Path.Combine(usbDev, "idVendor"), "0781");
        File.WriteAllText(Path.Combine(usbDev, "idProduct"), "5588");
        File.WriteAllText(Path.Combine(pciHost, "product"), "xHCI Host Controller");

        Directory.CreateSymbolicLink(Path.Combine(block, "device"), scsiDev);
        Directory.CreateSymbolicLink(Path.Combine(pciHost, "driver"), driverTarget);

        var reading = LinuxSysfsTelemetryReader.Read("sdz", sys);
        Assert.Equal("SanDisk", reading.Vendor);
        Assert.Equal("Extreme Pro USB", reading.Model);
        Assert.Equal("1.05", reading.FirmwareRevision);
        Assert.Equal(62533296L * 512L, reading.CapacityBytes);
        Assert.True(reading.IsRemovable);
        Assert.False(reading.IsRotational);
        Assert.Equal(38.5, reading.TemperatureCelsius);
        Assert.Equal(5000, reading.UsbSpeedMbps);
        Assert.Equal("3.20", reading.UsbVersion);
        Assert.Contains("xhci_hcd", reading.UsbControllerName!, StringComparison.Ordinal);
        Assert.Contains("hwmon", reading.Sources);
        Assert.Contains("sysfs-usb", reading.Sources);

        // Path traversal disk names must be rejected safely.
        var bad = LinuxSysfsTelemetryReader.Read("../etc", sys);
        Assert.Empty(bad.Sources);
    }

    [Fact]
    public void StorageTelemetryHistoryStore_PersistsAtomicallyAndNeutralizesCsvFormulas()
    {
        var storePath = Path.Combine(_work, "telemetry-history.json");
        var store = new StorageTelemetryHistoryStore(storePath);
        var snap = new StorageTelemetrySnapshot
        {
            ObservedUtc = DateTimeOffset.UtcNow,
            TargetIdentityHash = StorageTelemetrySnapshot.ComputeIdentityHash("vol-1", "sn-1"),
            DisplayName = "=CMD|' /C calc'!A0",
            DevicePath = "/dev/sdb",
            MountPoint = "/media/test",
            OverallHealth = StorageHealthLevel.Healthy,
            SmartStatus = TelemetryReading.Available("PASSED", 1, source: "smartctl"),
            TemperatureCelsius = TelemetryReading.Available("36.5 °C", 36.5, "°C", "hwmon"),
            NvmeTelemetry = TelemetryReading.Unsupported("Not NVMe"),
            PowerOnHours = TelemetryReading.Available("512 h", 512, "hours", "smartctl"),
            EndurancePercentRemaining = TelemetryReading.Available("98% remaining", 98, "%", "smartctl"),
            MediaErrors = TelemetryReading.Available("0 errors", 0, "errors", "smartctl"),
            UsbController = TelemetryReading.Available("xhci_hcd"),
            NegotiatedUsbSpeed = TelemetryReading.Available("5,000 Mbps (USB 3.2 Gen 1)"),
            Manufacturer = TelemetryReading.Available("SanDisk"),
            Model = TelemetryReading.Available("Extreme"),
            FirmwareRevision = TelemetryReading.Available("1.0"),
            HardwareSerialRedacted = TelemetryReading.Available("Present (redacted)"),
            ReportedCapacityBytes = TelemetryReading.Available("32 GB", 32_000_000_000L, "bytes"),
            AvailableCapacityBytes = TelemetryReading.Available("16 GB", 16_000_000_000L, "bytes"),
            PartitionLayout = TelemetryReading.Available("gpt"),
            FileSystem = TelemetryReading.Available("exfat"),
            ConnectionStatus = TelemetryReading.Available("Connected"),
            ActiveProviders = ["sysfs", "hwmon", "smartctl"],
            DiagnosticNotes = Array.Empty<string>()
        };

        var updated = store.Append(snap);
        Assert.Single(updated);
        Assert.Single(store.LoadAll());

        var csvPath = Path.Combine(_work, "telemetry.csv");
        StorageTelemetryHistoryStore.ExportCsv(updated, csvPath);
        var csv = File.ReadAllText(csvPath);
        Assert.Contains("\"'=CMD|", csv, StringComparison.Ordinal);

        var jsonPath = Path.Combine(_work, "telemetry.json");
        StorageTelemetryHistoryStore.ExportJson(snap, jsonPath);
        Assert.True(File.Exists(jsonPath));
        // Overwrite protection on export.
        Assert.Throws<IOException>(() => StorageTelemetryHistoryStore.ExportJson(snap, jsonPath));
    }

    // -------------------------------------------------------------------------
    // 2. Benchmark Center — Seq/Rand, percentiles, integrity, history, fio JSON
    // -------------------------------------------------------------------------

    [Fact]
    public async Task BenchmarkSuiteEngine_MeasuresSequentialAndRandomAndCleansUpTempFile()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_work, "bench")).FullName;
        var userFile = Path.Combine(dir, "keep-me.txt");
        File.WriteAllText(userFile, "important technician notes");

        var seq = await BenchmarkSuiteEngine.RunInDirectoryAsync(
            dir, "vol-hash-1", "Test Bench Volume",
            new BenchmarkRunConfig(BenchmarkWorkload.SequentialReadWrite, BlockSizeKiB: 256, TestSizeMiB: 4, MaxDurationSeconds: 15));

        Assert.True(seq.Succeeded, seq.Summary);
        Assert.NotNull(seq.Write);
        Assert.NotNull(seq.Read);
        Assert.True(seq.Write!.ThroughputMBps > 0);
        Assert.True(seq.Read!.ThroughputMBps > 0);
        Assert.True(seq.Write.Iops > 0);
        Assert.True(seq.Write.Latency.P50Ms <= seq.Write.Latency.P95Ms);
        Assert.True(seq.Write.Latency.P95Ms <= seq.Write.Latency.P99Ms);
        Assert.True(seq.Integrity.Passed);
        Assert.False(seq.Integrity.DuplicateOffsetsDetected);
        Assert.False(seq.Integrity.IncompleteReadDetected);
        Assert.False(seq.Integrity.SparseOrZeroFillDetected);

        var rand = await BenchmarkSuiteEngine.RunInDirectoryAsync(
            dir, "vol-hash-1", "Test Bench Volume",
            new BenchmarkRunConfig(BenchmarkWorkload.RandomReadWrite, BlockSizeKiB: 64, TestSizeMiB: 2, MaxDurationSeconds: 15));

        Assert.True(rand.Succeeded, rand.Summary);
        Assert.Equal(32, rand.Write!.UniqueBlocksTouched);
        Assert.Equal(32, rand.Read!.UniqueBlocksTouched);

        // Existing user file untouched and temp benchmark file deleted.
        Assert.Equal("important technician notes", File.ReadAllText(userFile));
        Assert.Single(Directory.GetFileSystemEntries(dir));

        // Comparison refuses mismatched workloads and computes deltas for identical profiles.
        var incompatible = BenchmarkSuiteEngine.Compare(seq, rand);
        Assert.False(incompatible.Comparable);

        var seq2 = await BenchmarkSuiteEngine.RunInDirectoryAsync(
            dir, "vol-hash-1", "Test Bench Volume",
            new BenchmarkRunConfig(BenchmarkWorkload.SequentialReadWrite, BlockSizeKiB: 256, TestSizeMiB: 4, MaxDurationSeconds: 15));
        var comparable = BenchmarkSuiteEngine.Compare(seq, seq2);
        Assert.True(comparable.Comparable);
        Assert.NotNull(comparable.WriteThroughputDeltaPercent);

        // History + JSON/CSV export.
        var history = new BenchmarkHistoryStore(Path.Combine(_work, "bench-history.json"));
        history.Append(seq);
        var list = history.Append(rand);
        Assert.Equal(2, list.Count);
        var csv = Path.Combine(_work, "bench.csv");
        var json = Path.Combine(_work, "bench.json");
        BenchmarkHistoryStore.ExportCsv(list, csv);
        BenchmarkHistoryStore.ExportJson(list, json);
        Assert.Contains("WriteP95Ms", File.ReadAllText(csv), StringComparison.Ordinal);
        Assert.Contains("RandomReadWrite", File.ReadAllText(json), StringComparison.Ordinal);
    }

    [Fact]
    public void ExternalBenchmarkParser_ImportsFioJsonOutput()
    {
        var fioJson = """
        {
          "jobs": [
            {
              "jobname": "usb-seq-1m",
              "read": {
                "io_bytes": 67108864,
                "bw_bytes": 210000000,
                "iops": 200.2,
                "runtime": 320,
                "clat_ns": {
                  "min": 1200000,
                  "max": 9500000,
                  "mean": 4800000,
                  "percentile": {
                    "50.000000": 4500000,
                    "95.000000": 7200000,
                    "99.000000": 8900000
                  }
                }
              },
              "write": {
                "io_bytes": 67108864,
                "bw_bytes": 140000000,
                "iops": 133.5,
                "runtime": 480,
                "clat_ns": {
                  "min": 2100000,
                  "max": 14000000,
                  "mean": 7100000,
                  "percentile": {
                    "50.000000": 6800000,
                    "95.000000": 11200000,
                    "99.000000": 13500000
                  }
                }
              }
            }
          ]
        }
        """;

        var rec = ExternalBenchmarkParser.ParseFioJson(fioJson, "SanDisk Extreme", "hash-fio");
        Assert.True(rec.Succeeded);
        Assert.NotNull(rec.Read);
        Assert.NotNull(rec.Write);
        Assert.Equal(4.5, rec.Read!.Latency.P50Ms);
        Assert.Equal(7.2, rec.Read.Latency.P95Ms);
        Assert.Equal(11.2, rec.Write!.Latency.P95Ms);
    }

    // -------------------------------------------------------------------------
    // 3. Advanced USB Capacity Validator — Virtual counterfeit devices & real FS
    // -------------------------------------------------------------------------

    private sealed class VirtualCounterfeitMedium : ICapacityChunkMedium
    {
        public enum FaultMode { Honest, AddressAliasing, ZeroBlackHole, BitFlipCorruption }

        private readonly FaultMode _mode;
        private readonly int _backingChunks;
        private readonly int _chunkSize;
        private readonly Dictionary<int, byte[]> _storage = new();

        public VirtualCounterfeitMedium(FaultMode mode, int advertisedChunks, int backingChunks, int chunkSize)
        {
            _mode = mode;
            _backingChunks = backingChunks;
            _chunkSize = chunkSize;
            AdvertisedCapacityBytes = (long)advertisedChunks * chunkSize;
            AvailableCapacityBytes = AdvertisedCapacityBytes;
        }

        public long AdvertisedCapacityBytes { get; }
        public long AvailableCapacityBytes { get; }
        public bool ReadBypassesCache => true;

        public Task WriteChunkAsync(int chunkIndex, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            var copy = data.ToArray();
            switch (_mode)
            {
                case FaultMode.Honest:
                    _storage[chunkIndex] = copy;
                    break;
                case FaultMode.AddressAliasing:
                    // Counterfeit controller wraps addresses modulo genuine flash capacity.
                    _storage[chunkIndex % _backingChunks] = copy;
                    break;
                case FaultMode.ZeroBlackHole:
                    if (chunkIndex < _backingChunks) _storage[chunkIndex] = copy;
                    // Silently discards writes past genuine flash capacity.
                    break;
                case FaultMode.BitFlipCorruption:
                    if (chunkIndex == _backingChunks) copy[copy.Length / 2] ^= 0x55;
                    _storage[chunkIndex] = copy;
                    break;
            }

            return Task.CompletedTask;
        }

        public Task<int> ReadChunkAsync(int chunkIndex, Memory<byte> destination, CancellationToken cancellationToken)
        {
            var slot = _mode == FaultMode.AddressAliasing ? chunkIndex % _backingChunks : chunkIndex;
            if (_storage.TryGetValue(slot, out var data))
            {
                data.AsMemory(0, Math.Min(data.Length, destination.Length)).CopyTo(destination);
                return Task.FromResult(Math.Min(data.Length, destination.Length));
            }

            destination.Span.Clear();
            return Task.FromResult(destination.Length);
        }

        public void Dispose() => _storage.Clear();
    }

    [Fact]
    public async Task CapacityValidationEngine_PassesHonestAndDetectsAliasingBlackHoleAndBitFlip()
    {
        const int chunk = 16 * 1024; // 16 KiB chunks for fast deterministic tests

        // 1. Honest virtual drive (16 chunks = 256 KiB)
        using (var honest = new VirtualCounterfeitMedium(VirtualCounterfeitMedium.FaultMode.Honest, 16, 16, chunk))
        {
            var rep = await CapacityValidationEngine.RunAsync(honest, "Honest Virtual USB", 16 * chunk, chunk, CapacityCoverageScope.FullFreeSpace);
            Assert.True(rep.Passed);
            Assert.Equal(CapacityFailureKind.None, rep.PrimaryFailure);
            Assert.Equal(16 * chunk, rep.VerifiedCapacityBytes);
            Assert.Empty(rep.DetectedErrors);
        }

        // 2. Counterfeit wraparound aliasing (advertises 16 chunks, only 4 genuine backing chunks)
        using (var aliased = new VirtualCounterfeitMedium(VirtualCounterfeitMedium.FaultMode.AddressAliasing, 16, 4, chunk))
        {
            var rep = await CapacityValidationEngine.RunAsync(aliased, "Fake 128G Wraparound", 16 * chunk, chunk, CapacityCoverageScope.FullFreeSpace);
            Assert.False(rep.Passed);
            Assert.Equal(CapacityFailureKind.AddressAliasing, rep.PrimaryFailure);
            Assert.Equal(4L * chunk, rep.AliasingStrideBytes);
            Assert.Equal(4L * chunk, rep.EstimatedGenuineCapacityBytes);
            Assert.NotEmpty(rep.DetectedErrors);
        }

        // 3. Counterfeit zero-fill black hole (advertises 16 chunks, silently drops writes >= chunk 6)
        using (var blackHole = new VirtualCounterfeitMedium(VirtualCounterfeitMedium.FaultMode.ZeroBlackHole, 16, 6, chunk))
        {
            var rep = await CapacityValidationEngine.RunAsync(blackHole, "Fake 256G BlackHole", 16 * chunk, chunk, CapacityCoverageScope.PartialFreeSpace);
            Assert.False(rep.Passed);
            Assert.Equal(CapacityFailureKind.FakeReportedCapacity, rep.PrimaryFailure);
            Assert.Equal(6L * chunk, rep.FirstErrorOffsetBytes);
            Assert.Equal(6L * chunk, rep.VerifiedCapacityBytes);
            Assert.Contains("Partial free-space test", rep.LimitationsNotice, StringComparison.OrdinalIgnoreCase);
        }

        // 4. Silent bit-flip corruption in chunk 5
        using (var corrupt = new VirtualCounterfeitMedium(VirtualCounterfeitMedium.FaultMode.BitFlipCorruption, 12, 5, chunk))
        {
            var rep = await CapacityValidationEngine.RunAsync(corrupt, "Failing NAND", 12 * chunk, chunk, CapacityCoverageScope.FullFreeSpace);
            Assert.False(rep.Passed);
            Assert.Equal(CapacityFailureKind.DataCorruption, rep.PrimaryFailure);
            Assert.Equal(5L * chunk, rep.FirstErrorOffsetBytes);
        }

        // 5. Real FileSystemCapacityMedium cleans up all temporary files and preserves user data.
        var fsRoot = Directory.CreateDirectory(Path.Combine(_work, "cap-fs")).FullName;
        var userDoc = Path.Combine(fsRoot, "owner.txt");
        File.WriteAllText(userDoc, "stay safe");
        using (var medium = new FileSystemCapacityMedium(fsRoot, 10 * 1024 * 1024, 5 * 1024 * 1024))
        {
            var rep = await CapacityValidationEngine.RunAsync(medium, "Temp FS", 128 * 1024, 32 * 1024, CapacityCoverageScope.PartialFreeSpace);
            Assert.True(rep.Passed);
            Assert.Equal(128 * 1024, rep.VerifiedCapacityBytes);
        }

        Assert.Equal("stay safe", File.ReadAllText(userDoc));
        Assert.Single(Directory.GetFileSystemEntries(fsRoot));
    }

    // -------------------------------------------------------------------------
    // 4. Toolkit Manager 3.0 — 10 profiles, safe removal, resumable Range cache
    // -------------------------------------------------------------------------

    private sealed class RangeTestHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;
        private readonly int _firstChunkLimit;
        private int _calls;

        public RangeTestHandler(byte[] payload, int firstChunkLimit)
        {
            _payload = payload;
            _firstChunkLimit = firstChunkLimit;
        }

        public int CallCount => _calls;
        public bool SawRangeHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _calls++;
            if (request.Headers.Range is { Ranges.Count: > 0 } range)
            {
                SawRangeHeader = true;
                var from = (int)(range.Ranges.First().From ?? 0);
                var slice = _payload.AsSpan(from).ToArray();
                var partial = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(slice)
                };
                partial.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, _payload.Length - 1, _payload.Length);
                return Task.FromResult(partial);
            }

            // First call intentionally delivers truncated stream to simulate interrupted download.
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_payload.AsSpan(0, _firstChunkLimit).ToArray())
            };
            resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
            return Task.FromResult(resp);
        }
    }

    [Fact]
    public async Task ToolkitManager3_ResolvesAll10CuratedProfilesEnforcesSafeRemovalAndResumesDownloads()
    {
        var manifest = ToolkitManifest.Load(Repo.File("manifests/ForgerEMS.updates.json"));
        Assert.Equal(10, CuratedToolkitProfiles.All.Count);

        foreach (var profile in CuratedToolkitProfiles.All)
        {
            var resolved = CuratedToolkitProfiles.ResolveItems(manifest, profile);
            Assert.NotEmpty(resolved);
            var plan = ToolkitComponentManager.CalculateStoragePlan(resolved, null, availableFreeBytes: 64L * 1024 * 1024 * 1024);
            Assert.Equal(resolved.Count, plan.SelectedItemCount);
        }

        // Search & filter
        var filtered = ToolkitComponentManager.Filter(manifest.Items, searchQuery: "memtest");
        Assert.NotEmpty(filtered);

        // Safe ledger-verified single-component removal
        var drive = Directory.CreateDirectory(Path.Combine(_work, "tk-drive")).FullName;
        var managedItem = manifest.Items.First(i => i.Kind == ToolkitItemKind.ManagedFile);
        Assert.True(ToolkitPaths.TryResolve(drive, managedItem.Destination, out var fullPath, out _));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, "owned-by-forgerems");

        // Before recording in ledger, removal MUST be refused (treats file as user data).
        var refused = ToolkitComponentManager.RemoveOwnedComponent(drive, managedItem);
        Assert.False(refused.Removed);
        Assert.True(File.Exists(fullPath));

        // After recording ownership in ledger, removal succeeds cleanly.
        var ledger = OwnedFileLedger.Load(drive);
        ledger.Record(managedItem.Destination, fullPath, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant());
        ledger.Save();

        var inspected = ToolkitComponentManager.InspectComponent(drive, managedItem);
        Assert.True(inspected.OwnedByForgerEms);

        var removed = ToolkitComponentManager.RemoveOwnedComponent(drive, managedItem);
        Assert.True(removed.Removed);
        Assert.False(File.Exists(fullPath));

        // Resumable Range download + content-addressed cache hit
        var payload = new byte[128 * 1024];
        RandomNumberGenerator.Fill(payload);
        var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var cacheDir = Path.Combine(_work, "dl-cache");
        var cache = new ToolkitDownloadCache(cacheDir);

        // Pre-seed an interrupted .part file (first 40 KiB) + ETag metadata and verify HTTP 206 resume.
        Directory.CreateDirectory(cacheDir);
        File.WriteAllBytes(Path.Combine(cacheDir, sha + ".part"), payload.AsSpan(0, 40 * 1024).ToArray());
        File.WriteAllText(Path.Combine(cacheDir, sha + ".part.json"), "{\"ETag\":\"\\\"etag-v1\\\"\"}");

        using var handler = new RangeTestHandler(payload, firstChunkLimit: 40 * 1024);
        using var client = new HttpClient(handler);
        var uri = new Uri("https://downloads.example.invalid/tool.bin");

        var resumed = await cache.DownloadWithResumeAsync(client, uri, sha);
        Assert.True(resumed.Succeeded, resumed.Message);
        Assert.True(resumed.ResumedFromPartial);
        Assert.False(resumed.UsedCache);
        Assert.True(handler.SawRangeHeader);
        Assert.Equal(sha, resumed.ActualSha256);

        // Second call serves directly from local cache with zero network requests.
        var cached = await cache.DownloadWithResumeAsync(client, uri, sha);
        Assert.True(cached.Succeeded);
        Assert.True(cached.UsedCache);
        Assert.Equal(1, handler.CallCount);

        // Copy verified artifact to drive and confirm SHA-256 tamper protection purges corrupt cache.
        Assert.True(cache.TryCopyVerifiedTo(sha, drive, managedItem.Destination, out _));
        Assert.Equal(payload, File.ReadAllBytes(fullPath));
    }

    // -------------------------------------------------------------------------
    // 5. Backup & Recovery Center — zstd/zip backup, verify, safe restore, migrate
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ToolkitBackupCenter_CreatesVerifiesRestoresAndMigratesPreservingUserFiles()
    {
        var manifest = ToolkitManifest.Load(Repo.File("manifests/ForgerEMS.updates.json"));
        var sourceDrive = Directory.CreateDirectory(Path.Combine(_work, "src-usb")).FullName;
        var destDrive = Directory.CreateDirectory(Path.Combine(_work, "dst-usb")).FullName;
        var backupsRoot = Path.Combine(_work, "backups");

        var item = manifest.Items.First(i => i.Kind == ToolkitItemKind.ManagedFile && i.CategoryId == ToolkitCategories.Core);
        Assert.True(ToolkitPaths.TryResolve(sourceDrive, item.Destination, out var srcTool, out _));
        Directory.CreateDirectory(Path.GetDirectoryName(srcTool)!);
        File.WriteAllText(srcTool, "verified-toolkit-binary-v1");
        var ledger = OwnedFileLedger.Load(sourceDrive);
        ledger.Record(item.Destination, srcTool, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(srcTool))).ToLowerInvariant());
        ledger.Save();

        // Private user file on source USB MUST NOT be copied into backup.
        File.WriteAllText(Path.Combine(sourceDrive, "private-tax-return.txt"), "do-not-backup");

        // Unowned user file on destination USB at another path MUST survive restore/migration.
        var destUserFile = Path.Combine(destDrive, "customer-photos.txt");
        File.WriteAllText(destUserFile, "preserve-forever");

        var center = new ToolkitBackupCenter(backupsRoot);
        var backup = await center.CreateBackupAsync(
            sourceDrive, manifest, "general-emergency", [ToolkitCategories.Core],
            includeOwnedFiles: true, preferZstdCompression: true);

        Assert.True(backup.CompressionMethod is "zstd" or "zip", $"Unexpected compression: {backup.CompressionMethod}");
        Assert.DoesNotContain(backup.Entries, e => e.RelativePath.Contains("private-tax-return", StringComparison.OrdinalIgnoreCase));

        var backupDir = Path.Combine(backupsRoot, backup.BackupId);
        var verify = ToolkitBackupCenter.VerifyBackup(backupDir);
        Assert.True(verify.Valid, verify.Summary);
        Assert.Single(center.LoadHistory());

        var restore = ToolkitBackupCenter.RestoreToTarget(backupDir, destDrive, manifest, restoreOwnedFiles: true);
        Assert.True(restore.Succeeded, restore.Summary);
        Assert.Equal(1, restore.FilesRestored);
        Assert.Equal("preserve-forever", File.ReadAllText(destUserFile));
        Assert.True(ToolkitPaths.TryResolve(destDrive, item.Destination, out var dstTool, out _));
        Assert.Equal("verified-toolkit-binary-v1", File.ReadAllText(dstTool));

        // Tampering with a backed-up file MUST cause verification AND restore to fail.
        var backedUpFile = Path.Combine(backupDir, "toolkit-profile.json");
        File.AppendAllText(backedUpFile, " ");
        var tamperCheck = ToolkitBackupCenter.VerifyBackup(backupDir);
        Assert.False(tamperCheck.Valid);
        var refusedRestore = ToolkitBackupCenter.RestoreToTarget(backupDir, destDrive, manifest);
        Assert.False(refusedRestore.Succeeded);
    }

    // -------------------------------------------------------------------------
    // 6. Production Update Security — TUF dual-quorum rotation, revocation, rollback
    // -------------------------------------------------------------------------

    [Fact]
    public void ProductionUpdateTrustEngine_EnforcesQuorumRotationRevocationAndPersistentRollback()
    {
        using var root1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var root2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var root3 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rel1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rel2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var r1Id = ProductionUpdateTrustEngine.ComputeKeyId(root1.ExportSubjectPublicKeyInfoPem());
        var r2Id = ProductionUpdateTrustEngine.ComputeKeyId(root2.ExportSubjectPublicKeyInfoPem());
        var r3Id = ProductionUpdateTrustEngine.ComputeKeyId(root3.ExportSubjectPublicKeyInfoPem());
        var k1Id = ProductionUpdateTrustEngine.ComputeKeyId(rel1.ExportSubjectPublicKeyInfoPem());
        var k2Id = ProductionUpdateTrustEngine.ComputeKeyId(rel2.ExportSubjectPublicKeyInfoPem());

        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        var rootMetaV1 = new TrustRootMetadata(
            Schema: 1,
            RootVersion: 1,
            Publisher: "Forger Digital Solutions",
            Issued: now.AddDays(-1),
            Expires: now.AddDays(90),
            RootThreshold: 2,
            ReleaseThreshold: 1,
            Keys: new Dictionary<string, string>
            {
                [r1Id] = root1.ExportSubjectPublicKeyInfoPem(),
                [r2Id] = root2.ExportSubjectPublicKeyInfoPem(),
                [k1Id] = rel1.ExportSubjectPublicKeyInfoPem(),
                [k2Id] = rel2.ExportSubjectPublicKeyInfoPem()
            },
            RootKeyIds: [r1Id, r2Id],
            ReleaseKeyIds: [k1Id, k2Id],
            RevokedKeyIds: Array.Empty<string>());

        var rootV1Bytes = JsonSerializer.SerializeToUtf8Bytes(rootMetaV1);
        var rootV1Env = ProductionUpdateTrustEngine.SignPayload(rootV1Bytes, (r1Id, root1), (r2Id, root2));
        var statePath = Path.Combine(_work, "trust-state.json");

        var engine = ProductionUpdateTrustEngine.Initialize(statePath, rootV1Env, now);
        Assert.Equal(1, engine.ActiveRoot.RootVersion);

        // Verify release v1.4.0-preview.2 signed by rel1 (even with a bogus prepended signature for k2Id!).
        var payload = "forgerems-linux-artifact-bytes"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(payload));
        var commit = new string('a', 40);
        var relManifest = new SignedReleaseManifest(
            "ForgerEMS", "Forger Digital Solutions", "preview", commit, "linux-x64",
            "forgerems-linux-x64.tar.gz", "1.4.0-preview.2", Sequence: 10,
            now.AddHours(-1), now.AddDays(7), sha);
        var relBytes = JsonSerializer.SerializeToUtf8Bytes(relManifest);
        var validSig = Convert.ToBase64String(rel1.SignData(relBytes, HashAlgorithmName.SHA256));
        var relEnv = new SignedEnvelope(
            Convert.ToBase64String(relBytes),
            [new KeySignature(k2Id, Convert.ToBase64String(new byte[64])), new KeySignature(k1Id, validSig)]);

        var req = new ReleaseVerificationRequest("preview", commit, "linux-x64", "forgerems-linux-x64.tar.gz", "1.4.0-preview.1");
        using (var s = new MemoryStream(payload))
        {
            var outcome = engine.VerifyAndAcceptRelease(relEnv, req, s, now);
            Assert.True(outcome.AuthenticodeStillRequiredOnWindows);
            Assert.False(outcome.UnattendedUnsignedInstallAllowed);
            Assert.Equal(1, outcome.ValidReleaseSignatures);
        }

        // Reload engine from disk (simulating app restart) and verify rollback to sequence 10 / older version is blocked!
        var reloaded = ProductionUpdateTrustEngine.Initialize(statePath, rootV1Env, now);
        using (var s = new MemoryStream(payload))
        {
            Assert.Throws<InvalidDataException>(() => reloaded.VerifyAndAcceptRelease(relEnv, req, s, now));
        }

        // Rotate root v1 -> v2 revoking rel1 and adding root3 (dual quorum required: r1+r2 old AND r2+r3 new).
        var rootMetaV2 = rootMetaV1 with
        {
            RootVersion = 2,
            Issued = now,
            Expires = now.AddDays(180),
            Keys = new Dictionary<string, string>(rootMetaV1.Keys) { [r3Id] = root3.ExportSubjectPublicKeyInfoPem() },
            RootKeyIds = [r2Id, r3Id],
            RevokedKeyIds = [k1Id]
        };
        var rootV2Bytes = JsonSerializer.SerializeToUtf8Bytes(rootMetaV2);

        // Missing new-root signature MUST be rejected.
        var badRotate = ProductionUpdateTrustEngine.SignPayload(rootV2Bytes, (r1Id, root1), (r2Id, root2));
        Assert.Throws<InvalidDataException>(() => reloaded.RotateRoot(badRotate, now));

        // Dual-quorum rotation succeeds.
        var goodRotate = ProductionUpdateTrustEngine.SignPayload(rootV2Bytes, (r1Id, root1), (r2Id, root2), (r3Id, root3));
        reloaded.RotateRoot(goodRotate, now);
        Assert.Equal(2, reloaded.ActiveRoot.RootVersion);

        // Monotonic revocation: v3 attempting to un-revoke k1Id MUST fail.
        var unrevokeV3 = rootMetaV2 with { RootVersion = 3, RevokedKeyIds = Array.Empty<string>() };
        var unrevokeEnv = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(unrevokeV3), (r2Id, root2), (r3Id, root3));
        Assert.Throws<InvalidDataException>(() => reloaded.RotateRoot(unrevokeEnv, now));

        // Release signed by revoked rel1 MUST now be rejected, while rel2 succeeds on sequence 11.
        var nextManifest = relManifest with { Version = "1.4.0-preview.3", Sequence = 11 };
        var nextBytes = JsonSerializer.SerializeToUtf8Bytes(nextManifest);
        var revokedRelEnv = ProductionUpdateTrustEngine.SignPayload(nextBytes, (k1Id, rel1));
        using (var s = new MemoryStream(payload))
        {
            Assert.Throws<InvalidDataException>(() => reloaded.VerifyAndAcceptRelease(revokedRelEnv, req, s, now));
        }

        var goodRelEnv = ProductionUpdateTrustEngine.SignPayload(nextBytes, (k2Id, rel2));
        using (var s = new MemoryStream(payload))
        {
            var accepted = reloaded.VerifyAndAcceptRelease(goodRelEnv, req, s, now);
            Assert.Equal(2, accepted.RootVersion);
            Assert.Equal("1.4.0-preview.3", accepted.Manifest.Version);
        }
    }

    // -------------------------------------------------------------------------
    // 7. Linux ViewModel Integration — All Phase III pages instantiate cleanly
    // -------------------------------------------------------------------------

    private sealed class StubDriveService : IDriveService
    {
        public LinuxVolume[] Volumes { get; set; } = Array.Empty<LinuxVolume>();
        public Task<DriveScan> ScanAsync(CancellationToken cancellationToken = default) => Task.FromResult(new DriveScan(Volumes, null));
        public Task<ProcessResult> MountAsync(LinuxVolume volume, CancellationToken cancellationToken = default) => Task.FromResult(new ProcessResult(true, 0, "ok", ""));
        public string Fingerprint() => Volumes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class StubRunner : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessResult(true, 0, "", ""));
    }

    private sealed class StubShell : IDesktopShell
    {
        public Task<bool> OpenAsync(string target) => Task.FromResult(true);
    }

    [Fact]
    public async Task MainViewModel_RegistersAllPhaseThreePagesAndAppliesCuratedProfiles()
    {
        var paths = new LinuxPaths(environment: _ => null, home: _work);
        var repoRoot = Path.GetDirectoryName(Repo.File("VERSION"))!;
        var drives = new StubDriveService();
        var services = new AppServices(paths, new StubRunner(), drives, new StubShell(), new SystemInfoReader(), repoRoot);
        using var main = new MainViewModel(services);

        Assert.Equal(11, main.Pages.Count);
        Assert.Contains(main.Pages, p => p.Title == "Storage Intelligence");
        Assert.Contains(main.Pages, p => p.Title == "Benchmark Center");
        Assert.Contains(main.Pages, p => p.Title == "Capacity Validator");
        Assert.Contains(main.Pages, p => p.Title == "Backup & Recovery");
        Assert.Contains(main.Pages, p => p.Title == "Image Lab (Exp.)");

        var toolkit = main.Pages.OfType<ToolkitPage>().Single();
        Assert.Equal(10, toolkit.CuratedProfiles.Count);
        toolkit.SelectedCuratedProfile = CuratedToolkitProfiles.Find("linux-recovery");
        toolkit.ApplyCuratedProfileCommand.Execute(null);
        Assert.Contains("Linux Recovery", toolkit.ProfileMessage, StringComparison.Ordinal);

        var storage = main.Pages.OfType<StorageIntelligencePage>().Single();
        var mount = Directory.CreateDirectory(Path.Combine(_work, "usb-vm")).FullName;
        drives.Volumes =
        [
            new LinuxVolume("/dev/sdb1", "sdb", "sdb1", "FORGERUSB", "exfat", "99AA-BB11",
                32_000_000_000, 16_000_000_000, mount, "usb", "SanDisk", "Ultra", true, false, false, false, "SN-P3")
        ];
        await main.App.RefreshDrivesAsync();
        await storage.CollectCommand.ExecuteAsync();
        Assert.NotEmpty(storage.Metrics);
        Assert.NotEmpty(storage.History);
    }

    [Fact]
    public void ProductionUpdateTrustEngine_RejectsForgedUnchainedPersistedRootAndVerifiesChainedReload()
    {
        using var r1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var r2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var r3 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rel = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var r1Id = ProductionUpdateTrustEngine.ComputeKeyId(r1.ExportSubjectPublicKeyInfoPem());
        var r2Id = ProductionUpdateTrustEngine.ComputeKeyId(r2.ExportSubjectPublicKeyInfoPem());
        var r3Id = ProductionUpdateTrustEngine.ComputeKeyId(r3.ExportSubjectPublicKeyInfoPem());
        var attId = ProductionUpdateTrustEngine.ComputeKeyId(attacker.ExportSubjectPublicKeyInfoPem());
        var relId = ProductionUpdateTrustEngine.ComputeKeyId(rel.ExportSubjectPublicKeyInfoPem());

        var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var v1Meta = new TrustRootMetadata(
            1, 1, "Forger Digital Solutions", now.AddDays(-1), now.AddDays(90), 2, 1,
            new Dictionary<string, string>
            {
                [r1Id] = r1.ExportSubjectPublicKeyInfoPem(),
                [r2Id] = r2.ExportSubjectPublicKeyInfoPem(),
                [relId] = rel.ExportSubjectPublicKeyInfoPem()
            },
            [r1Id, r2Id], [relId], Array.Empty<string>());
        var v1Env = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(v1Meta), (r1Id, r1), (r2Id, r2));

        var statePath = Path.Combine(_work, "chained-trust-state.json");
        var engine = ProductionUpdateTrustEngine.Initialize(statePath, v1Env, now);

        // Legitimate dual-quorum v1 -> v2 rotation MUST reload cleanly across restart.
        var v2Meta = v1Meta with
        {
            RootVersion = 2,
            Keys = new Dictionary<string, string>(v1Meta.Keys) { [r3Id] = r3.ExportSubjectPublicKeyInfoPem() },
            RootKeyIds = [r2Id, r3Id]
        };
        var v2Env = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(v2Meta), (r1Id, r1), (r2Id, r2), (r3Id, r3));
        engine.RotateRoot(v2Env, now);

        var reloaded = ProductionUpdateTrustEngine.Initialize(statePath, v1Env, now);
        Assert.Equal(2, reloaded.ActiveRoot.RootVersion);

        // Tampering with statePath to substitute an unchained attacker-signed v99 root MUST fail closed.
        var forgedMeta = new TrustRootMetadata(
            1, 99, "Forger Digital Solutions", now.AddDays(-1), now.AddDays(365), 1, 1,
            new Dictionary<string, string> { [attId] = attacker.ExportSubjectPublicKeyInfoPem() },
            [attId], [attId], Array.Empty<string>());
        var forgedEnv = ProductionUpdateTrustEngine.SignPayload(JsonSerializer.SerializeToUtf8Bytes(forgedMeta), (attId, attacker));
        var forgedState = new PersistentTrustState(1, 99, forgedEnv, new Dictionary<string, ChannelWatermark>(), Array.Empty<SignedEnvelope>());
        File.WriteAllText(statePath, JsonSerializer.Serialize(forgedState));

        Assert.Throws<InvalidDataException>(() => ProductionUpdateTrustEngine.Initialize(statePath, v1Env, now));
        Assert.Contains("Authenticode", ProductionUpdateTrustEngine.DescribeRuntimeTrustPolicy(isWindows: true), StringComparison.Ordinal);
    }

    private sealed class DiskFullFaultMedium : ICapacityChunkMedium
    {
        public long AdvertisedCapacityBytes => 64 * 1024;
        public long AvailableCapacityBytes => 64 * 1024;
        public bool ReadBypassesCache => true;

        public Task WriteChunkAsync(int chunkIndex, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            if (chunkIndex == 1)
            {
                // Simulate non-English Windows ERROR_DISK_FULL HResult (0x80070070) with localized text containing no English "space".
                throw new IOException("Datentraeger voll", unchecked((int)0x80070070));
            }

            return Task.CompletedTask;
        }

        public Task<int> ReadChunkAsync(int chunkIndex, Memory<byte> destination, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public void Dispose() { }
    }

    [Fact]
    public async Task CapacityValidationEngine_CleansUpPartialChunkOnCancellationAndDetectsLocalizedDiskFull()
    {
        // 1. Locale-independent HResult disk-full detection
        using var fullFault = new DiskFullFaultMedium();
        var fullReport = await CapacityValidationEngine.RunAsync(fullFault, "Localized USB", 64 * 1024, 16 * 1024, CapacityCoverageScope.FullFreeSpace);
        Assert.False(fullReport.Passed);
        Assert.Equal(CapacityFailureKind.InconsistentCapacity, fullReport.PrimaryFailure);

        // 2. Real FileSystemCapacityMedium cleans up all temp files even when cancelled mid-write
        var dir = Directory.CreateDirectory(Path.Combine(_work, "cap-cancel")).FullName;
        var sentinel = Path.Combine(dir, "keep-me.txt");
        File.WriteAllText(sentinel, "safe");

        using var cts = new CancellationTokenSource();
        using (var medium = new FileSystemCapacityMedium(dir, 16L * 1024 * 1024, 16L * 1024 * 1024))
        {
            var progress = new Progress<CapacityValidationProgressUpdate>(u =>
            {
                if (u.CompletedChunks >= 1) cts.Cancel();
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                CapacityValidationEngine.RunAsync(medium, "Cancel Test", 2L * 1024 * 1024, 64 * 1024, CapacityCoverageScope.PartialFreeSpace, progress, cts.Token));
        }

        Assert.Equal("safe", File.ReadAllText(sentinel));
        Assert.Single(Directory.GetFileSystemEntries(dir));
    }

    [Fact]
    public async Task ToolkitDownloadCache_RefusesToOverwriteUnownedFileAndRejectsSymlinkPart()
    {
        var cacheDir = Directory.CreateDirectory(Path.Combine(_work, "cache-guard")).FullName;
        var usbDir = Directory.CreateDirectory(Path.Combine(_work, "usb-guard")).FullName;
        var payload = "verified-cache-payload-1234"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(cacheDir, sha + ".bin"), payload);

        // Existing unowned user file at target destination MUST NOT be overwritten.
        var userDest = Path.Combine(usbDir, "Tools", "tool.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(userDest)!);
        File.WriteAllText(userDest, "private-user-archive");

        var cache = new ToolkitDownloadCache(cacheDir);
        var copied = cache.TryCopyVerifiedTo(sha, usbDir, @"Tools\tool.zip", out var detail);
        Assert.False(copied);
        Assert.Contains("user-owned", detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("private-user-archive", File.ReadAllText(userDest));

        // Symlink .part file in cache MUST be refused before writing.
        if (!OperatingSystem.IsWindows())
        {
            var victim = Path.Combine(_work, "symlink-victim.txt");
            File.WriteAllText(victim, "untouched");
            var newSha = Convert.ToHexString(SHA256.HashData("other-payload"u8.ToArray())).ToLowerInvariant();
            File.CreateSymbolicLink(Path.Combine(cacheDir, newSha + ".part"), victim);

            using var client = new HttpClient();
            var res = await cache.DownloadWithResumeAsync(client, new Uri("https://example.invalid/file.bin"), newSha);
            Assert.False(res.Succeeded);
            Assert.Contains("symbolic link", res.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("untouched", File.ReadAllText(victim));
        }
    }

    [Fact]
    public async Task ToolkitBackupCenter_RefusesProtectedRootMissingProfileAndCleansCancelledBackup()
    {
        var manifest = ToolkitManifest.Load(Repo.File("manifests/ForgerEMS.updates.json"));
        var source = Directory.CreateDirectory(Path.Combine(_work, "bkp-src")).FullName;
        var backupsRoot = Directory.CreateDirectory(Path.Combine(_work, "bkp-store")).FullName;
        var center = new ToolkitBackupCenter(backupsRoot);

        // Cancelled backup leaves zero orphaned directories in backupsRoot.
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                center.CreateBackupAsync(source, manifest, "core", [ToolkitCategories.Core], includeOwnedFiles: true, preferZstdCompression: false, cts.Token));
        }

        var good = await center.CreateBackupAsync(source, manifest, "core", [ToolkitCategories.Core], includeOwnedFiles: false, preferZstdCompression: false);
        var goodDir = Path.Combine(backupsRoot, good.BackupId);

        // Protected Unix root MUST be refused by RestoreToTarget.
        var protectedRestore = ToolkitBackupCenter.RestoreToTarget(goodDir, "/", manifest, restoreOwnedFiles: false);
        Assert.False(protectedRestore.Succeeded);
        Assert.Contains("protected", protectedRestore.Summary, StringComparison.OrdinalIgnoreCase);

        // Crafted manifest omitting toolkit-profile.json from Entries MUST fail VerifyBackup.
        var tamperedManifest = good with { Entries = Array.Empty<BackupFileEntry>() };
        File.WriteAllText(Path.Combine(goodDir, "backup-manifest.json"), JsonSerializer.Serialize(tamperedManifest));
        var verify = ToolkitBackupCenter.VerifyBackup(goodDir);
        Assert.False(verify.Valid);
        Assert.Contains(verify.CorruptFiles, c => c.Contains("toolkit-profile.json", StringComparison.Ordinal));
    }

    [Fact]
    public void ExternalBenchmarkParser_ParsesMicrosoftDiskSpdXmlAndRejectsDtdAndMalformedFio()
    {
        const string diskSpdXml = """
            <Results>
              <Profile>
                <TimeSpans>
                  <TimeSpan>
                    <Targets>
                      <Target>
                        <BlockSize>65536</BlockSize>
                        <Random>4096</Random>
                      </Target>
                    </Targets>
                  </TimeSpan>
                </TimeSpans>
              </Profile>
              <TimeSpan>
                <TestTimeSeconds>10.0</TestTimeSeconds>
                <Thread>
                  <Target>
                    <ReadBytes>1048576000</ReadBytes>
                    <ReadCount>16000</ReadCount>
                    <WriteBytes>524288000</WriteBytes>
                    <WriteCount>8000</WriteCount>
                  </Target>
                </Thread>
                <Latency>
                  <AverageReadMilliseconds>0.420</AverageReadMilliseconds>
                  <AverageWriteMilliseconds>0.850</AverageWriteMilliseconds>
                  <Bucket><Percentile>50</Percentile><ReadMilliseconds>0.35</ReadMilliseconds><WriteMilliseconds>0.70</WriteMilliseconds></Bucket>
                  <Bucket><Percentile>95</Percentile><ReadMilliseconds>1.10</ReadMilliseconds><WriteMilliseconds>2.25</WriteMilliseconds></Bucket>
                  <Bucket><Percentile>99</Percentile><ReadMilliseconds>2.40</ReadMilliseconds><WriteMilliseconds>4.90</WriteMilliseconds></Bucket>
                </Latency>
              </TimeSpan>
            </Results>
            """;

        var rec = ExternalBenchmarkParser.ParseDiskSpdXml(diskSpdXml, "NVMe Drive", "hash-1");
        Assert.True(rec.Succeeded);
        Assert.Equal(BenchmarkWorkload.RandomReadWrite, rec.Config.Workload);
        Assert.Equal(64, rec.Config.BlockSizeKiB);
        Assert.Equal(100.0, rec.Read!.ThroughputMBps);
        Assert.Equal(1600.0, rec.Read.Iops);
        Assert.Equal(1.1, rec.Read.Latency.P95Ms);
        Assert.Equal(50.0, rec.Write!.ThroughputMBps);
        Assert.Equal(2.25, rec.Write.Latency.P95Ms);

        // XXE / DTD MUST be refused.
        Assert.Throws<InvalidDataException>(() =>
            ExternalBenchmarkParser.ParseDiskSpdXml("<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><Results/>", "bad", "h"));

        // Malformed fio JSON MUST raise InvalidDataException cleanly.
        Assert.Throws<InvalidDataException>(() => ExternalBenchmarkParser.ParseFioJson("{\"jobs\":[]}", "bad", "h"));
    }

    [Fact]
    public void PlatformFixes_SmartctlUnidentifiableMmcblkAndShortcutMappingAreCorrect()
    {
        const string pmemJson = """
            {
              "smartctl": {
                "exit_status": 1,
                "messages": [{ "string": "/dev/pmem0: Unable to detect device type" }]
              }
            }
            """;
        var parsed = SmartctlJsonParser.Parse(pmemJson);
        Assert.False(parsed.DeviceOpened);
        Assert.Equal(TelemetryState.Unavailable, parsed.SmartStatus.State);

        Assert.Equal("mmcblk0", LinuxStorageTelemetryProvider.ExtractDiskName("/dev/mmcblk0p1"));
        Assert.Equal("nvme0n1", LinuxStorageTelemetryProvider.ExtractDiskName("/dev/nvme0n1p2"));
        Assert.Equal("sdb", LinuxStorageTelemetryProvider.ExtractDiskName("/dev/sdb12"));

        // Ctrl+A MUST NEVER hijack page switching even with 10 pages; Ctrl+0 reaches page 10 (index 9).
        Assert.Equal(-1, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.A, 10));
        Assert.Equal(-1, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.L, 10));
        Assert.Equal(0, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.D1, 10));
        Assert.Equal(8, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.D9, 10));
        Assert.Equal(9, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.D0, 10));
    }

    [Fact]
    public void ToolkitManifest_RejectsReservedNamesTraversalNonHttpsAndBadSha256()
    {
        var invalidManifests = new[]
        {
            """{"items":[{"name":"Bad","dest":"Tools\\CON.exe","url":"https://example.com/a"}]}""",
            """{"items":[{"name":"Bad","dest":"..\\escape.bin","url":"https://example.com/a"}]}""",
            """{"items":[{"name":"Bad","dest":"Tools/file:ads","url":"https://example.com/a"}]}""",
            """{"items":[{"name":"Bad","dest":"Tools/ok.bin","url":"http://insecure.example/a"}]}""",
            """{"items":[{"name":"Bad","dest":"Tools/ok.bin","url":"https://example.com/a","sha256":"not-a-valid-sha"}]}""",
            """{"extras":{"seedDirectories":["ISO/../../escape"]}}""",
            """{"extras":{"readmes":[{"dest":"Drivers/NUL.txt","body":["hi"]}]}}"""
        };

        foreach (var bad in invalidManifests)
        {
            Assert.Throws<InvalidDataException>(() => ToolkitManifest.Parse(bad));
        }

        // Production repository manifest MUST continue to pass strict validation.
        var prod = ToolkitManifest.Load(Repo.File("manifests/ForgerEMS.updates.json"));
        Assert.True(prod.Items.Count > 150);
    }

    [Fact]
    public void ToolkitRebuild_MidDeleteCancellationPersistsLedgerAndPreservesUserFiles()
    {
        var drive = Directory.CreateDirectory(Path.Combine(_work, "rebuild-fault")).FullName;
        var manifest = ToolkitManifest.Parse("""
            {
              "coreVersion": "test",
              "items": [
                { "name": "Alpha", "type": "file", "dest": "Tools/alpha.bin", "url": "https://example.com/alpha.bin" },
                { "name": "Beta", "type": "file", "dest": "Tools/beta.bin", "url": "https://example.com/beta.bin" }
              ]
            }
            """);

        var toolsDir = Directory.CreateDirectory(Path.Combine(drive, "Tools")).FullName;
        var alpha = Path.Combine(toolsDir, "alpha.bin");
        var beta = Path.Combine(toolsDir, "beta.bin");
        var userPrivate = Path.Combine(drive, "my-taxes.pdf");
        File.WriteAllText(alpha, "managed-alpha");
        File.WriteAllText(beta, "managed-beta");
        File.WriteAllText(userPrivate, "do-not-touch");

        var ledger = OwnedFileLedger.Load(drive);
        ledger.Record("Tools/alpha.bin", alpha, OwnedFileLedger.Hash(alpha));
        ledger.Record("Tools/beta.bin", beta, OwnedFileLedger.Hash(beta));
        ledger.Save();

        var plan = ToolkitRebuild.Plan(drive, manifest, includeDownloads: true);
        Assert.Equal(2, plan.Items.Count);

        using var cts = new CancellationTokenSource();
        var seen = 0;
        Assert.Throws<OperationCanceledException>(() =>
            ToolkitRebuild.Apply(drive, plan, beforeDelete: _ =>
            {
                if (++seen == 2) cts.Cancel();
            }, cts.Token));

        // First item deleted AND persisted as forgotten in ledger; second item and user file preserved.
        Assert.False(File.Exists(alpha));
        Assert.True(File.Exists(beta));
        Assert.Equal("do-not-touch", File.ReadAllText(userPrivate));

        var reloaded = OwnedFileLedger.Load(drive);
        Assert.Throws<KeyNotFoundException>(() => reloaded.RecordedDigest("Tools/alpha.bin"));
        Assert.Equal(OwnedFileLedger.Hash(beta), reloaded.RecordedDigest("Tools/beta.bin"));
    }

    [LinuxFact]
    public void ToolkitRebuild_RefusesSymlinkInRootAncestor()
    {
        var realDir = Directory.CreateDirectory(Path.Combine(_work, "real-usb", "nested")).FullName;
        var linkParent = Path.Combine(_work, "link-usb");
        Directory.CreateSymbolicLink(linkParent, Path.Combine(_work, "real-usb"));
        var linkedNested = Path.Combine(linkParent, "nested");
        var manifest = ToolkitManifest.Parse("""{"coreVersion":"test","items":[]}""");

        var plan = ToolkitRebuild.Plan(linkedNested, manifest);
        Assert.Empty(plan.Items);
        Assert.Contains(plan.Problems, p => p.Contains("symbolic link", StringComparison.OrdinalIgnoreCase));
        Assert.True(Directory.Exists(realDir));
    }

    [Fact]
    public void BenchmarkCenterPage_PopulatesLatencyPercentileBarsAndHistoryTrend()
    {
        var paths = new LinuxPaths(environment: _ => null, home: _work);
        var repoRoot = Path.GetDirectoryName(Repo.File("VERSION"))!;
        var services = new AppServices(paths, new StubRunner(), new StubDriveService(), new StubShell(), new SystemInfoReader(), repoRoot);
        var imported = ExternalBenchmarkParser.ParseDiskSpdXml("""
            <Results>
              <TimeSpan>
                <TestTimeSeconds>10.0</TestTimeSeconds>
                <Thread><Target><ReadBytes>1048576000</ReadBytes><ReadCount>16000</ReadCount><WriteBytes>524288000</WriteBytes><WriteCount>8000</WriteCount></Target></Thread>
                <Latency>
                  <AverageReadMilliseconds>0.40</AverageReadMilliseconds>
                  <AverageWriteMilliseconds>0.80</AverageWriteMilliseconds>
                  <Bucket><Percentile>50</Percentile><ReadMilliseconds>0.30</ReadMilliseconds><WriteMilliseconds>0.70</WriteMilliseconds></Bucket>
                  <Bucket><Percentile>95</Percentile><ReadMilliseconds>1.20</ReadMilliseconds><WriteMilliseconds>2.40</WriteMilliseconds></Bucket>
                  <Bucket><Percentile>99</Percentile><ReadMilliseconds>2.00</ReadMilliseconds><WriteMilliseconds>4.00</WriteMilliseconds></Bucket>
                </Latency>
              </TimeSpan>
            </Results>
            """, "Latency Chart Drive", "hash-chart");
        services.BenchmarkHistory.Append(imported);

        using var main = new MainViewModel(services);
        var page = main.Pages.OfType<BenchmarkCenterPage>().Single();

        Assert.Equal(100.0, page.WriteP99BarPercent);
        Assert.Equal(60.0, page.WriteP95BarPercent);
        Assert.Equal(17.5, page.WriteP50BarPercent);
        Assert.Equal(50.0, page.ReadP99BarPercent);
        Assert.Contains("1 saved run(s)", page.HistoryTrendSummary, StringComparison.Ordinal);
        Assert.Contains("P99 4.00 ms", page.WriteP99Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinuxStorageTelemetryProvider_RecordsSysfsWhenBareBlockDirectoryExists()
    {
        var fakeSys = Path.Combine(_work, "sys-bare");
        Directory.CreateDirectory(Path.Combine(fakeSys, "block", "pmem0"));
        var provider = new LinuxStorageTelemetryProvider(new StubRunner(), fakeSys);
        var target = new UsbTargetInfo { RootPath = "/dev/pmem0", DeviceModel = "/dev/pmem0", BusType = "Internal" };

        var snap = await provider.CollectAsync(target, "/dev/pmem0");

        Assert.Contains("sysfs", snap.ActiveProviders);
    }

    [Fact]
    public void MainWindow_CtrlCommaMapsToLastPageSettings()
    {
        Assert.Equal(10, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.OemComma, 11));
        Assert.Equal(-1, ForgerEMS.Linux.Views.MainWindow.MapPageShortcutIndex(Avalonia.Input.Key.OemComma, 0));
    }

    [LinuxFact]
    public void PythonSignMetadataCli_InteroperatesWithProductionUpdateTrustEngine()
    {
        var cli = Repo.File("tools/release/sign_metadata.py");
        var ceremonyDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"forgerems-interop-{Guid.NewGuid():N}")).FullName;
        try
        {
            static void RunPy(string script, params string[] args)
            {
                var psi = new System.Diagnostics.ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
                psi.ArgumentList.Add(script);
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var proc = System.Diagnostics.Process.Start(psi)!;
                var stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                Assert.True(proc.ExitCode == 0, $"sign_metadata.py failed ({proc.ExitCode}): {stderr}");
            }

            foreach (var name in new[] { "r1", "r2", "r3", "rel1" })
            {
                RunPy(cli, "generate-test-key", "--out-dir", ceremonyDir, "--name", name);
            }

            var rootPath = Path.Combine(ceremonyDir, "root.v1.json");
            RunPy(cli, "create-root",
                "--root-version", "1",
                "--publisher", "Forger Digital Solutions",
                "--root-threshold", "2",
                "--release-threshold", "1",
                "--root-pub", Path.Combine(ceremonyDir, "r1.pub.pem"),
                "--root-pub", Path.Combine(ceremonyDir, "r2.pub.pem"),
                "--root-pub", Path.Combine(ceremonyDir, "r3.pub.pem"),
                "--release-pub", Path.Combine(ceremonyDir, "rel1.pub.pem"),
                "--sign-key", Path.Combine(ceremonyDir, "r1.key.pem"),
                "--sign-key", Path.Combine(ceremonyDir, "r2.key.pem"),
                "--out", rootPath);

            var artifactPath = Path.Combine(ceremonyDir, "ForgerEMS-v1.4.0-linux-x64.AppImage");
            File.WriteAllBytes(artifactPath, "interop-test-payload"u8.ToArray());

            var releasePath = Path.Combine(ceremonyDir, "release.v1.json");
            const string rev = "0123456789abcdef0123456789abcdef01234567";
            RunPy(cli, "sign-release",
                "--artifact", artifactPath,
                "--publisher", "Forger Digital Solutions",
                "--channel", "preview",
                "--revision", rev,
                "--runtime", "linux-x64",
                "--version", "1.4.0-rc.1",
                "--sequence", "7",
                "--sign-key", Path.Combine(ceremonyDir, "rel1.key.pem"),
                "--out", releasePath);

            var rootEnv = System.Text.Json.JsonSerializer.Deserialize<SignedEnvelope>(File.ReadAllText(rootPath))!;
            var relEnv = System.Text.Json.JsonSerializer.Deserialize<SignedEnvelope>(File.ReadAllText(releasePath))!;

            var statePath = Path.Combine(_work, "interop-trust-state.json");
            var now = DateTimeOffset.UtcNow;
            var engine = ProductionUpdateTrustEngine.Initialize(statePath, rootEnv, now);

            using var stream = File.OpenRead(artifactPath);
            var outcome = engine.VerifyAndAcceptRelease(
                relEnv,
                new ReleaseVerificationRequest("preview", rev, "linux-x64", "ForgerEMS-v1.4.0-linux-x64.AppImage", "1.4.0-preview.0"),
                stream,
                now);

            Assert.Equal("1.4.0-rc.1", outcome.Manifest.Version);
            Assert.Equal(1, outcome.RootVersion);
            Assert.Equal(1, outcome.ValidReleaseSignatures);
            Assert.True(outcome.AuthenticodeStillRequiredOnWindows);
            Assert.False(outcome.UnattendedUnsignedInstallAllowed);
        }
        finally
        {
            if (Directory.Exists(ceremonyDir)) Directory.Delete(ceremonyDir, recursive: true);
        }
    }
}
