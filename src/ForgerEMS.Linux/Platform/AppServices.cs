using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ForgerEMS.Core.Backup;
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Toolkit;
using ForgerEMS.Wpf.Services.Resources;

namespace ForgerEMS.Linux.Platform;

/// <summary>Opens links and folders with the desktop's default handler.</summary>
public interface IDesktopShell
{
    Task<bool> OpenAsync(string target);
}

public sealed class DesktopShell : IDesktopShell
{
    private readonly IProcessRunner _runner;

    public DesktopShell(IProcessRunner runner) => _runner = runner;

    public async Task<bool> OpenAsync(string target)
    {
        // Only https links and existing folders. Never another scheme, and never a
        // file: opening one from a removable drive could run it.
        var isWeb = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
        if (!isWeb && !Directory.Exists(target))
        {
            return false;
        }

        var result = await _runner.RunAsync("xdg-open", new[] { target }).ConfigureAwait(false);
        return result.Succeeded;
    }
}

public sealed record Preferences
{
    public string ToolkitFolder { get; init; } = string.Empty;
    public string[] Categories { get; init; } = Array.Empty<string>();
    public bool CheckForUpdatesOnStart { get; init; }
    public bool IncludePrereleases { get; init; }
}

public sealed class PreferencesStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public PreferencesStore(string path)
    {
        _path = path;
        Current = Load();
    }

    public Preferences Current { get; private set; }

    public string? Save(Preferences preferences)
    {
        Current = preferences;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, Options));
            File.Move(temporary, _path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Preferences could not be saved: " + ex.Message;
        }
    }

    private Preferences Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_path)) ?? new Preferences();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fall back to defaults; the file is rewritten on the next save.
        }

        return new Preferences();
    }
}

/// <summary>Everything the view models need, built once at start-up.</summary>
public sealed class AppServices
{
    public AppServices(LinuxPaths paths, IProcessRunner runner, IDriveService drives, IDesktopShell shell,
        SystemInfoReader systemInfo, string applicationDirectory)
    {
        Paths = paths;
        Drives = drives;
        Shell = shell;
        SystemInfo = systemInfo;
        Preferences = new PreferencesStore(paths.PreferencesFile);
        Verification = new VerificationStore(paths.VerificationFile);
        Telemetry = new LinuxStorageTelemetryProvider(runner);
        TelemetryHistory = new StorageTelemetryHistoryStore(paths.TelemetryHistoryFile);
        BenchmarkHistory = new BenchmarkHistoryStore(paths.BenchmarkHistoryFile);
        DownloadCache = new ToolkitDownloadCache(paths.DownloadCacheDirectory);
        BackupCenter = new ToolkitBackupCenter(paths.BackupsDirectory);

        try
        {
            Manifest = ToolkitManifest.Load(Path.Combine(applicationDirectory, "manifests", "ForgerEMS.updates.json"));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            CatalogError = "The toolkit catalog could not be loaded: " + ex.Message;
        }

        try
        {
            var catalog = ResourceCatalog.Load(Path.Combine(applicationDirectory, "manifests", "resource-policy.json"));
            var resources = new ResourceCheckService(catalog,
                cache: new ResourceMetadataCache(paths.MetadataCacheDirectory));
            Downloader = new ManagedToolkitDownloader(resources, new ArtifactDownloadService(), Verification);
        }
        catch (Exception ex) when (ex is IOException or ResourceCatalogException or UnauthorizedAccessException)
        {
            CatalogError = "Downloads are unavailable: " + ex.Message;
        }
    }

    public LinuxPaths Paths { get; }
    public IDriveService Drives { get; }
    public IDesktopShell Shell { get; }
    public SystemInfoReader SystemInfo { get; }
    public PreferencesStore Preferences { get; }
    public VerificationStore Verification { get; }
    public LinuxStorageTelemetryProvider Telemetry { get; }
    public StorageTelemetryHistoryStore TelemetryHistory { get; }
    public BenchmarkHistoryStore BenchmarkHistory { get; }
    public ToolkitDownloadCache DownloadCache { get; }
    public ToolkitBackupCenter BackupCenter { get; }
    public ToolkitManifest? Manifest { get; }
    public ManagedToolkitDownloader? Downloader { get; }
    public string? CatalogError { get; }

    public static AppServices CreateDefault()
    {
        var runner = new ProcessRunner();
        return new AppServices(new LinuxPaths(), runner, new DriveService(runner), new DesktopShell(runner),
            new SystemInfoReader(), AppContext.BaseDirectory);
    }
}
