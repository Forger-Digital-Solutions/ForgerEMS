using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ForgerEMS.Core.ImageInspection;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

public sealed class ImageInspectorCoreTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-wpf-imglab-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch { }
    }

    [Fact]
    public void ImageInspectorService_VerifiesIsoElToritoAndFuzzCorpusOnWindows()
    {
        var iso = new byte[24 * 2048];
        var pvd = iso.AsSpan(32768, 2048);
        pvd[0] = 1;
        "CD001"u8.CopyTo(pvd[1..]);
        pvd[6] = 1;
        Encoding.ASCII.GetBytes("WIN_LAB_ISO".PadRight(32, ' ')).CopyTo(pvd[40..]);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd.Slice(80, 4), 24);
        BinaryPrimitives.WriteUInt16LittleEndian(pvd.Slice(128, 2), 2048);

        var boot = iso.AsSpan(32768 + 2048, 2048);
        boot[0] = 0;
        "CD001"u8.CopyTo(boot[1..]);
        boot[6] = 1;
        "EL TORITO SPECIFICATION"u8.CopyTo(boot[7..]);

        var path = Path.Combine(_work, "win-lab.iso");
        File.WriteAllBytes(path, iso);
        var sha = Convert.ToHexString(SHA256.HashData(iso)).ToLowerInvariant();

        var report = ImageInspectorService.Inspect(path, sha);
        Assert.True(report.Iso.Present);
        Assert.True(report.Iso.ElToritoBootable);
        Assert.True(report.Iso.VolumeSpaceFits);
        Assert.True(report.MatchedExpectedSha256);

        var rng = new Random(20261227);
        var fuzzPath = Path.Combine(_work, "fuzz.img");
        for (var i = 0; i < 100; i++)
        {
            var data = new byte[rng.Next(64, 4096)];
            rng.NextBytes(data);
            File.WriteAllBytes(fuzzPath, data);
            var res = ImageInspectorService.Inspect(fuzzPath);
            Assert.Equal(data.Length, res.SizeBytes);
        }
    }
}
