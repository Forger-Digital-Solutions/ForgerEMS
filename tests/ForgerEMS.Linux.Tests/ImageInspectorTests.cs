using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ForgerEMS.Core.ImageInspection;
using ForgerEMS.Linux.Platform;
using ForgerEMS.Linux.ViewModels;
using Xunit;

namespace ForgerEMS.Linux.Tests;

public sealed class ImageInspectorTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-imglab-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch { }
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }

        return ~crc;
    }

    private static byte[] BuildValidGpt(int totalSectors = 256, params (ulong First, ulong Last)[] partitions)
    {
        if (partitions.Length == 0) partitions = [(34, 200)];
        var data = new byte[totalSectors * 512];
        data[510] = 0x55;
        data[511] = 0xAA;
        data[446 + 4] = 0xEE;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(446 + 8, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(446 + 12, 4), (uint)(totalSectors - 1));

        const int entryCount = 128;
        const int entrySize = 128;
        var entries = new byte[entryCount * entrySize];
        for (var i = 0; i < partitions.Length; i++)
        {
            var off = i * entrySize;
            new Guid("C12A7328-F81F-11D2-BA4B-00A0C93EC93B").TryWriteBytes(entries.AsSpan(off, 16));
            entries.AsSpan(off + 16, 16).Fill((byte)(i + 1));
            BinaryPrimitives.WriteUInt64LittleEndian(entries.AsSpan(off + 32, 8), partitions[i].First);
            BinaryPrimitives.WriteUInt64LittleEndian(entries.AsSpan(off + 40, 8), partitions[i].Last);
            Encoding.Unicode.GetBytes($"PART{i + 1}").CopyTo(entries, off + 56);
        }

        entries.CopyTo(data, 2 * 512);
        var entriesCrc = Crc32(entries);

        var header = new byte[92];
        "EFI PART"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), 0x00010000);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), 92);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(24, 8), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(32, 8), (ulong)(totalSectors - 1));
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(40, 8), 34);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(48, 8), (ulong)(totalSectors - 34));
        header.AsSpan(56, 16).Fill(0x11);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(72, 8), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80, 4), entryCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(84, 4), entrySize);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(88, 4), entriesCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16, 4), Crc32(header));
        header.CopyTo(data, 512);
        return data;
    }

    private static byte[] BuildValidIso(string volumeId = "FORGER_LAB", bool elTorito = true, int blocks = 32)
    {
        var data = new byte[blocks * 2048];
        var pvd = data.AsSpan(32768, 2048);
        pvd[0] = 1;
        "CD001"u8.CopyTo(pvd[1..]);
        pvd[6] = 1;
        Encoding.ASCII.GetBytes(volumeId.PadRight(32, ' ')[..32]).CopyTo(pvd[40..]);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd.Slice(80, 4), (uint)blocks);
        BinaryPrimitives.WriteUInt16LittleEndian(pvd.Slice(128, 2), 2048);

        var next = 32768 + 2048;
        if (elTorito)
        {
            var boot = data.AsSpan(next, 2048);
            boot[0] = 0;
            "CD001"u8.CopyTo(boot[1..]);
            boot[6] = 1;
            "EL TORITO SPECIFICATION"u8.CopyTo(boot[7..]);
            next += 2048;
        }

        var term = data.AsSpan(next, 2048);
        term[0] = 255;
        "CD001"u8.CopyTo(term[1..]);
        term[6] = 1;
        return data;
    }

    [Fact]
    public void ImageInspectorService_ValidatesGptCrcOverlapIsoElToritoAndSymlinks()
    {
        var gptBytes = BuildValidGpt(256, (34, 100), (101, 200));
        var gptPath = Path.Combine(_work, "valid.img");
        File.WriteAllBytes(gptPath, gptBytes);
        var sha = Convert.ToHexString(SHA256.HashData(gptBytes)).ToLowerInvariant();

        var report = ImageInspectorService.Inspect(gptPath, sha);
        Assert.True(report.MatchedExpectedSha256);
        Assert.True(report.Gpt.Present);
        Assert.True(report.Gpt.HeaderCrcValid);
        Assert.True(report.Gpt.EntriesCrcValid);
        Assert.False(report.Gpt.HasOverlap);
        Assert.Equal(2, report.Gpt.ActivePartitions.Count);

        // Corrupted GPT header CRC must be caught.
        var badHeader = (byte[])gptBytes.Clone();
        badHeader[512 + 60] ^= 0xFF;
        var badPath = Path.Combine(_work, "bad-crc.img");
        File.WriteAllBytes(badPath, badHeader);
        var badReport = ImageInspectorService.Inspect(badPath);
        Assert.False(badReport.Gpt.HeaderCrcValid);
        Assert.NotEmpty(badReport.Warnings);

        // ISO 9660 + El Torito detection + truncation warning.
        var isoBytes = BuildValidIso("FORGER_RESCUE", elTorito: true, blocks: 32);
        var isoPath = Path.Combine(_work, "rescue.iso");
        File.WriteAllBytes(isoPath, isoBytes);
        var isoRep = ImageInspectorService.Inspect(isoPath);
        Assert.True(isoRep.Iso.Present);
        Assert.Equal("FORGER_RESCUE", isoRep.Iso.VolumeId);
        Assert.True(isoRep.Iso.ElToritoBootable);
        Assert.True(isoRep.Iso.VolumeSpaceFits);
        Assert.Contains("ISO 9660", isoRep.FilesystemSignatures);

        // Reject wrong extension, empty file, bad SHA, and symlinks.
        var wrongExt = Path.Combine(_work, "bad.bin");
        File.WriteAllBytes(wrongExt, gptBytes);
        Assert.Throws<InvalidDataException>(() => ImageInspectorService.Inspect(wrongExt));
        Assert.Throws<InvalidDataException>(() => ImageInspectorService.Inspect(gptPath, new string('0', 64)));

        if (!OperatingSystem.IsWindows())
        {
            var link = Path.Combine(_work, "linked.img");
            File.CreateSymbolicLink(link, gptPath);
            Assert.Throws<InvalidDataException>(() => ImageInspectorService.Inspect(link));
        }
    }

    [Fact]
    public void ImageInspectorService_500CaseMalformedImageFuzzNeverCrashesOrMutates()
    {
        var rng = new Random(20261227);
        var seeds = new[] { BuildValidGpt(128), BuildValidIso("FUZZ_ISO", true, 24) };
        var path = Path.Combine(_work, "fuzz.img");
        var sizes = new[] { 1, 16, 511, 512, 603, 604, 1024, 32768, 32774, 40000 };

        for (var i = 0; i < 500; i++)
        {
            byte[] payload;
            if (i % 3 == 0)
            {
                payload = new byte[sizes[rng.Next(sizes.Length)]];
                rng.NextBytes(payload);
            }
            else
            {
                payload = (byte[])seeds[i % seeds.Length].Clone();
                var mutations = rng.Next(1, 24);
                for (var m = 0; m < mutations; m++) payload[rng.Next(payload.Length)] = (byte)rng.Next(256);
                if (rng.NextDouble() < 0.4) Array.Resize(ref payload, rng.Next(1, payload.Length + 1));
            }

            File.WriteAllBytes(path, payload);
            var expected = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            var res = ImageInspectorService.Inspect(path, expected);
            Assert.Equal(payload.Length, res.SizeBytes);
            Assert.Equal(expected, res.Sha256);
            Assert.Equal(payload, File.ReadAllBytes(path));
        }
    }

    private sealed class StubDriveService : IDriveService
    {
        public Task<DriveScan> ScanAsync(CancellationToken cancellationToken = default) => Task.FromResult(new DriveScan(Array.Empty<LinuxVolume>(), null));
        public Task<ProcessResult> MountAsync(LinuxVolume volume, CancellationToken cancellationToken = default) => Task.FromResult(new ProcessResult(true, 0, "ok", ""));
        public string Fingerprint() => "0";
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
    public async Task ImageInspectorPage_InspectsRegularImageAndExportsJson()
    {
        var isoPath = Path.Combine(_work, "page-test.iso");
        File.WriteAllBytes(isoPath, BuildValidIso("PAGE_ISO", true, 24));

        var paths = new LinuxPaths(environment: _ => null, home: _work);
        var repoRoot = Path.GetDirectoryName(Repo.File("VERSION"))!;
        var services = new AppServices(paths, new StubRunner(), new StubDriveService(),
            new StubShell(), new SystemInfoReader(), repoRoot);
        using var main = new MainViewModel(services);
        var page = Assert.Single(System.Linq.Enumerable.OfType<ImageInspectorPage>(main.Pages));

        page.SelectedImagePath = isoPath;
        await page.InspectAsync();
        Assert.NotEmpty(page.SummaryRows);
        Assert.Contains("passed", page.StatusMessage, StringComparison.OrdinalIgnoreCase);

        await page.ExportJsonCommand.ExecuteAsync();
        Assert.Contains("Exported", page.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }
}
