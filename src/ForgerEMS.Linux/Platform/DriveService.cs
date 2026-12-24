using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ForgerEMS.Linux.Platform;

public sealed record DriveScan(IReadOnlyList<LinuxVolume> Volumes, string? Error);

public interface IDriveService
{
    Task<DriveScan> ScanAsync(CancellationToken cancellationToken = default);

    /// <summary>Mounts through udisks, which applies the desktop's normal permission rules.</summary>
    Task<ProcessResult> MountAsync(LinuxVolume volume, CancellationToken cancellationToken = default);

    /// <summary>Changes when block devices or mounts change; cheap enough to poll.</summary>
    string Fingerprint();
}

public sealed class DriveService : IDriveService
{
    private readonly IProcessRunner _runner;

    public DriveService(IProcessRunner runner) => _runner = runner;

    public async Task<DriveScan> ScanAsync(CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync("lsblk", new[] { "-J", "-b", "-o", LsblkParser.Columns }, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return new DriveScan(Array.Empty<LinuxVolume>(),
                "Drives could not be listed. ForgerEMS needs lsblk from util-linux 2.37 or newer. " + result.Error.Trim());
        }

        try
        {
            return new DriveScan(LsblkParser.Parse(result.Output), null);
        }
        catch (JsonException ex)
        {
            return new DriveScan(Array.Empty<LinuxVolume>(), "lsblk returned output ForgerEMS could not read: " + ex.Message);
        }
    }

    public Task<ProcessResult> MountAsync(LinuxVolume volume, CancellationToken cancellationToken = default) =>
        _runner.RunAsync("udisksctl", new[] { "mount", "--block-device", volume.DevicePath }, cancellationToken);

    public string Fingerprint() => Read("/proc/partitions") + Read("/proc/self/mounts");

    private static string Read(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
