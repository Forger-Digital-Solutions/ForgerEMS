using System;
using System.IO;

namespace ForgerEMS.Linux.Platform;

/// <summary>XDG Base Directory locations. Honour the environment so users can relocate them.</summary>
public sealed class LinuxPaths
{
    private const string AppFolder = "forgerems";

    public LinuxPaths(Func<string, string?>? environment = null, string? home = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        ConfigDirectory = Resolve(environment("XDG_CONFIG_HOME"), home, ".config");
        DataDirectory = Resolve(environment("XDG_DATA_HOME"), home, ".local/share");
        StateDirectory = Resolve(environment("XDG_STATE_HOME"), home, ".local/state");
        CacheDirectory = Resolve(environment("XDG_CACHE_HOME"), home, ".cache");
    }

    public string ConfigDirectory { get; }
    public string DataDirectory { get; }
    public string StateDirectory { get; }
    public string CacheDirectory { get; }

    public string PreferencesFile => Path.Combine(ConfigDirectory, "preferences.json");
    public string VerificationFile => Path.Combine(DataDirectory, "verification.json");
    public string TelemetryHistoryFile => Path.Combine(DataDirectory, "storage-telemetry-history.json");
    public string BenchmarkHistoryFile => Path.Combine(DataDirectory, "benchmark-history.json");
    public string BackupsDirectory => Path.Combine(DataDirectory, "backups");
    public string LogFile => Path.Combine(StateDirectory, "forgerems.log");
    public string MetadataCacheDirectory => Path.Combine(CacheDirectory, "resources");
    public string DownloadCacheDirectory => Path.Combine(CacheDirectory, "downloads");

    /// <summary>The XDG specification says relative values must be ignored.</summary>
    private static string Resolve(string? configured, string home, string fallback) =>
        Path.Combine(
            !string.IsNullOrWhiteSpace(configured) && Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(home, fallback),
            AppFolder);
}
