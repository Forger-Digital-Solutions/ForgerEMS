using ForgerEMS.Linux.Platform;

namespace ForgerEMS.Linux.Tests;

public sealed class PlatformTests
{
    [Fact]
    public void Paths_FollowXdg_AndIgnoreRelativeOverrides()
    {
        var paths = new LinuxPaths(name => name == "XDG_CONFIG_HOME" ? "/custom/config" : name == "XDG_STATE_HOME" ? "relative" : null, "/home/u");

        Assert.Equal("/custom/config/forgerems", paths.ConfigDirectory);
        Assert.Equal("/home/u/.local/state/forgerems", paths.StateDirectory);
        Assert.Equal("/home/u/.local/share/forgerems", paths.DataDirectory);
    }

    [Fact]
    public void Preferences_RoundTrip_AndSurviveACorruptFile()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "preferences.json");

        Assert.Null(new PreferencesStore(path).Save(new Preferences { ToolkitFolder = "/media/u/stick", Categories = new[] { "core" } }));
        Assert.Equal("/media/u/stick", new PreferencesStore(path).Current.ToolkitFolder);

        File.WriteAllText(path, "{ not json");
        Assert.Equal(string.Empty, new PreferencesStore(path).Current.ToolkitFolder);
    }

    [Fact]
    public void SystemInfo_ReportsOnlyWhatExists()
    {
        using var root = new TempFolder();
        root.Write("sys/class/dmi/id/sys_vendor", "Acme\n");
        root.Write("sys/class/power_supply/BAT0/type", "Battery\n");
        root.Write("sys/class/power_supply/BAT0/capacity", "81\n");
        root.Write("sys/class/power_supply/BAT0/energy_full", "40000\n");
        root.Write("sys/class/power_supply/BAT0/energy_full_design", "50000\n");
        root.Write("sys/bus/usb/devices/1-2/product", "Flash Drive\n");
        root.Write("sys/bus/usb/devices/1-2/speed", "480\n");
        var reader = new SystemInfoReader(root.Path);

        var computer = reader.Computer().Rows;
        var battery = reader.Battery().Rows;

        Assert.Contains(computer, r => r.Label == "Maker" && r.Value == "Acme");
        Assert.DoesNotContain(computer, r => r.Label is "Model" or "Secure Boot");
        Assert.Contains(battery, r => r.Label == "BAT0 health" && r.Value.StartsWith("80%"));
        Assert.Contains(reader.UsbDevices().Rows, r => r.Value.Contains("480 Mb/s (USB 2.0)"));
        Assert.Empty(reader.Temperatures().Rows);
    }

    [Fact]
    public async Task Shell_OnlyOpensHttpsLinksAndFolders()
    {
        var runner = new RecordingRunner();
        var shell = new DesktopShell(runner);

        Assert.False(await shell.OpenAsync("file:///etc/passwd"));
        Assert.False(await shell.OpenAsync("http://insecure.example"));
        Assert.False(await shell.OpenAsync("/definitely/not/here"));
        using var folder = new TempFolder();
        Assert.False(await shell.OpenAsync(folder.Write("autorun.desktop", "[Desktop Entry]")));
        Assert.True(await shell.OpenAsync("https://example.com/a?b=c&d=e"));
        Assert.Equal(new[] { "https://example.com/a?b=c&d=e" }, Assert.Single(runner.Calls).Arguments);
    }

    private sealed class RecordingRunner : IProcessRunner
    {
        public List<(string File, IReadOnlyList<string> Arguments)> Calls { get; } = new();

        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        {
            Calls.Add((fileName, arguments));
            return Task.FromResult(new ProcessResult(true, 0, string.Empty, string.Empty));
        }
    }
}
