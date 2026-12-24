using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using VentoyToolkitSetup.Wpf.Services.Storage;

namespace ForgerEMS.Linux.Tests;

public sealed class MediaValidationTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(262_144 + 123)]
    public async Task MediaReader_ReturnsExactlyTheFileContents(int length)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "data.bin");
        var expected = new byte[length];
        new Random(length).NextBytes(expected);
        await File.WriteAllBytesAsync(path, expected);

        var actual = new MemoryStream();
        var buffer = new byte[65_536];
        await using (var reader = MediaReader.Open(path, buffer.Length))
        {
            int read;
            while ((read = await reader.ReadAsync(buffer, buffer.Length, CancellationToken.None)) > 0)
            {
                actual.Write(buffer, 0, read);
                if (read < buffer.Length) break;
            }
        }

        Assert.Equal(expected, actual.ToArray());
    }

    [LinuxFact]
    public async Task MediaReader_BypassesThePageCacheOnLinux()
    {
        using var folder = new TempFolder();
        var path = folder.Write("data.bin", "content");

        await using var reader = MediaReader.Open(path, 4096);

        Assert.True(reader.BypassesCache, "posix_fadvise should be available, or Linux validation is only weak evidence.");
    }

    [LinuxFact]
    public async Task Validator_PassesAHealthyVolume_ReadingFromTheDevice_AndCleansUp()
    {
        using var folder = new TempFolder();
        var target = new UsbTargetInfo
        {
            RootPath = folder.Path,
            Label = "TEST",
            FileSystem = "exfat",
            TotalBytes = 32_000_000_000,
            FreeBytes = new DriveInfo(folder.Path).AvailableFreeSpace,
            IsLikelyUsb = true,
            IsRemovableMedia = true
        };

        var result = await new DriveValidationService().RunAsync(
            target, new DriveValidationOptions { Mode = DriveValidationMode.QuickSafeCheck });

        Assert.Contains(result.Status, new[] { DriveValidationStatus.Passed, DriveValidationStatus.PassedWithWarnings });
        Assert.True(result.Evidence.ReadsBypassedCache);
        Assert.Equal(result.Evidence.SamplesPlanned, result.Evidence.SamplesVerified);
        Assert.Empty(Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Validator_RefusesASystemMountPoint()
    {
        var target = new UsbTargetInfo { RootPath = "/", TotalBytes = 32_000_000_000, FreeBytes = 1_000_000_000, IsLikelyUsb = true, IsRemovableMedia = true };

        var result = await new DriveValidationService().RunAsync(target, new DriveValidationOptions());

        Assert.Equal(DriveValidationStatus.UnsafeTargetBlocked, result.Status);
    }
}
