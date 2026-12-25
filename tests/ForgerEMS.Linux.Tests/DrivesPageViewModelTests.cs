using ForgerEMS.Linux.Platform;
using ForgerEMS.Linux.ViewModels;

namespace ForgerEMS.Linux.Tests;

/// <summary>Unit tests for the Linux DrivesPage view model, including live drive swap protection.</summary>
public sealed class DrivesPageViewModelTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("forgerems-vm-").FullName;

    public void Dispose() => Directory.Delete(_work, recursive: true);

    private sealed class StubDriveService : IDriveService
    {
        public LinuxVolume[] Volumes { get; set; } = Array.Empty<LinuxVolume>();
        public string? Error { get; set; }

        public Task<DriveScan> ScanAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DriveScan(Volumes, Error));

        public Task<ProcessResult> MountAsync(LinuxVolume volume, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessResult(Started: true, ExitCode: 0, Output: "Mounted", Error: string.Empty));

        public string Fingerprint() => Volumes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class StubRunner : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessResult(Started: true, ExitCode: 0, Output: string.Empty, Error: string.Empty));
    }

    private sealed class StubShell : IDesktopShell
    {
        public Task<bool> OpenAsync(string target) => Task.FromResult(true);
    }

    private (AppContextViewModel Context, DrivesPage Page, StubDriveService Drives) CreatePage()
    {
        var paths = new LinuxPaths(environment: _ => null, home: _work);
        var drives = new StubDriveService();
        var repoRoot = Path.GetDirectoryName(Repo.File("VERSION"))!;
        var services = new AppServices(paths, new StubRunner(), drives, new StubShell(), new SystemInfoReader(), repoRoot);
        var context = new AppContextViewModel(services, new ActivityLog(paths.LogFile));
        return (context, new DrivesPage(context), drives);
    }

    [Fact]
    public async Task SelectingMountedVolume_ExposesSerialAndVolumeUuidInDetails()
    {
        var mount = Directory.CreateDirectory(Path.Combine(_work, "usb")).FullName;
        var (context, page, drives) = CreatePage();
        drives.Volumes = new[]
        {
            new LinuxVolume("/dev/sdb1", "sdb", "sdb1", "TECHBENCH", "exfat", "ABCD-1234",
                32_000_000_000, 16_000_000_000, mount, "usb", "SanDisk", "Extreme", true, false, false, false, "SN-9988")
        };

        await context.RefreshDrivesAsync();

        Assert.Contains(page.Details, r => r.Label == "Serial" && r.Value == "SN-9988");
        Assert.Contains(page.Details, r => r.Label == "Volume UUID" && r.Value == "ABCD-1234");
        Assert.True(page.ValidateCommand.CanExecute(null));
    }

    [Fact]
    public async Task SwappingToIdenticalLookingDriveDuringConfirmation_BlocksValidation()
    {
        var mount = Directory.CreateDirectory(Path.Combine(_work, "usb")).FullName;
        var (context, page, drives) = CreatePage();
        var original = new LinuxVolume("/dev/sdb1", "sdb", "sdb1", "TECHBENCH", "exfat", "1111-AAAA",
            32_000_000_000, 16_000_000_000, mount, "usb", "SanDisk", "Extreme", true, false, false, false, "SN-0001");
        drives.Volumes = new[] { original };
        await context.RefreshDrivesAsync();

        var validateTask = page.ValidateCommand.ExecuteAsync();
        Assert.True(context.IsConfirmOpen);
        Assert.Contains("1111-AAAA", context.ConfirmBody, StringComparison.Ordinal);

        // Swap to a different physical stick with identical label and capacity before clicking Confirm.
        drives.Volumes = new[]
        {
            original with { Uuid = "2222-BBBB", Serial = "SN-0002" }
        };
        context.ConfirmCommand.Execute(null);
        await validateTask;

        Assert.Equal("Drive changed", page.ResultTitle);
        Assert.Equal(StatusKind.Problem, page.ResultKind);
        Assert.Empty(Directory.GetFileSystemEntries(mount));
    }

    [Fact]
    public async Task UnmountedVolume_CannotValidateOrBenchmark()
    {
        var (context, page, drives) = CreatePage();
        drives.Volumes = new[]
        {
            new LinuxVolume("/dev/sdc1", "sdc", "sdc1", "USB", "exfat", "1234-5678",
                16_000_000_000, 0, null, "usb", "Generic", "Flash", true, false, false, false, "SN-1")
        };

        await context.RefreshDrivesAsync();

        Assert.True(page.NeedsMount);
        Assert.False(page.ValidateCommand.CanExecute(null));
        Assert.False(page.BenchmarkCommand.CanExecute(null));
        Assert.True(page.MountCommand.CanExecute(null));
    }

    [Fact]
    public async Task ToolkitPage_BlocksBuildAndRebuildWhenSelectedUsbDriveIsSwapped()
    {
        var mount = Directory.CreateDirectory(Path.Combine(_work, "usb-toolkit")).FullName;
        var (context, drivesPage, drives) = CreatePage();
        var original = new LinuxVolume("/dev/sdb1", "sdb", "sdb1", "TECHBENCH", "exfat", "AAAA-1111",
            32_000_000_000, 16_000_000_000, mount, "usb", "SanDisk", "Extreme", true, false, false, false, "SN-ORIG");
        drives.Volumes = new[] { original };
        await context.RefreshDrivesAsync();
        drivesPage.UseForToolkitCommand.Execute(null);

        var toolkitPage = new ToolkitPage(context);
        var buildTask = toolkitPage.BuildCommand.ExecuteAsync();
        Assert.True(context.IsConfirmOpen);

        // Swap to an identical-looking drive with different UUID/serial before confirming.
        drives.Volumes = new[] { original with { Uuid = "BBBB-2222", Serial = "SN-OTHER" } };
        context.ConfirmCommand.Execute(null);
        await buildTask;

        Assert.Empty(Directory.GetFileSystemEntries(mount));
        Assert.Contains(context.Log.Entries, e => e.DisplayText.Contains("not the one that was selected", StringComparison.OrdinalIgnoreCase));

        // Rebuild also refuses the swapped drive.
        var rebuildTask = toolkitPage.RebuildCommand.ExecuteAsync();
        for (var i = 0; i < 100 && !context.IsConfirmOpen; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(context.IsConfirmOpen);
        context.ConfirmCommand.Execute(null);
        await rebuildTask;

        Assert.Empty(Directory.GetFileSystemEntries(mount));
    }
}
