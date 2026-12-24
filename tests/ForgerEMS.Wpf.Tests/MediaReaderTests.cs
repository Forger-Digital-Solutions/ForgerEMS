using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Services.Storage;

namespace ForgerEMS.Wpf.Tests;

/// <summary>Drive validation must read back from the device, not the Windows file cache.</summary>
public sealed class MediaReaderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(262_144 + 123)]
    public async Task ReadsExactlyTheFileContents_WithoutTheFileCache(int length)
    {
        var path = Path.Combine(Path.GetTempPath(), "forgerems-media-" + Guid.NewGuid().ToString("N"));
        var expected = new byte[length];
        new Random(length).NextBytes(expected);
        await File.WriteAllBytesAsync(path, expected);
        try
        {
            var actual = new MemoryStream();
            var buffer = new byte[65_536];
            await using (var reader = MediaReader.Open(path, buffer.Length))
            {
                Assert.True(reader.BypassesCache);
                int read;
                while ((read = await reader.ReadAsync(buffer, buffer.Length, CancellationToken.None)) > 0)
                {
                    actual.Write(buffer, 0, read);
                    if (read < buffer.Length) break;
                }
            }

            Assert.Equal(expected, actual.ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
