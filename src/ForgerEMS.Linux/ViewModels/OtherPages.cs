using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ForgerEMS.Linux.Documents;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.ViewModels;

public sealed record AttentionItem(string Text, string Action, string Page);

public sealed class OverviewPage : PageViewModel
{
    public OverviewPage(AppContextViewModel app)
        : base(app, "Overview", "What is connected and what needs attention.", "IconHome")
    {
        GoCommand = new Command((object? page) => app.Navigate?.Invoke((string)page!));
        SelectDriveCommand = new Command((object? volume) =>
        {
            app.SelectedVolume = volume as LinuxVolume;
            app.Navigate?.Invoke("USB drives");
        });
        app.VolumesChanged += (_, _) => Refresh();
        app.ToolkitFolderChanged += (_, _) => Refresh();
        Refresh();
    }

    public Command GoCommand { get; }
    public Command SelectDriveCommand { get; }

    public ObservableCollection<AttentionItem> Attention { get; } = new();
    public ObservableCollection<InfoRow> Computer { get; } = new();

    public bool HasAttention => Attention.Count > 0;
    public bool HasNoAttention => Attention.Count == 0;
    public bool HasNoDrives => App.Volumes.Count == 0;

    public string ToolkitFolderText =>
        App.ToolkitFolder.Length == 0 ? "No toolkit folder chosen yet." : App.ToolkitFolder;

    public override void Activate() => Refresh();

    private void Refresh()
    {
        Attention.Clear();
        if (App.Services.CatalogError is { } catalogError)
        {
            Attention.Add(new AttentionItem(catalogError, "Open settings", "Settings"));
        }

        if (App.DriveError.Length > 0)
        {
            Attention.Add(new AttentionItem(App.DriveError, "View drives", "USB drives"));
        }

        foreach (var volume in App.Volumes.Where(v => !v.IsMounted && !v.ToTarget().IsUndersizedPartition))
        {
            Attention.Add(new AttentionItem($"{volume.DisplayName} is connected but not mounted.", "View drive", "USB drives"));
        }

        if (App.ToolkitFolder.Length > 0 && !Directory.Exists(App.ToolkitFolder))
        {
            Attention.Add(new AttentionItem("The last toolkit folder is not available.", "Choose folder", "Toolkit"));
        }

        if (Computer.Count == 0)
        {
            var info = App.Services.SystemInfo;
            foreach (var row in info.Computer().Rows.Concat(info.Processor().Rows)
                         .Where(r => r.Label is "Maker" or "Model" or "Processor" or "Memory" or "System" or "Boot mode"))
            {
                Computer.Add(row);
            }
        }

        OnPropertyChanged(nameof(HasAttention));
        OnPropertyChanged(nameof(HasNoAttention));
        OnPropertyChanged(nameof(HasNoDrives));
        OnPropertyChanged(nameof(ToolkitFolderText));
    }
}

public sealed class SystemPage : PageViewModel
{
    public SystemPage(AppContextViewModel app)
        : base(app, "System", "Hardware facts read from this computer. Unavailable values are left out.", "IconMonitor")
    {
        RefreshCommand = new AsyncCommand(LoadAsync, app.Report);
        CopyCommand = new AsyncCommand(CopyAsync, app.Report);
    }

    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand CopyCommand { get; }
    public ObservableCollection<InfoSection> Sections { get; } = new();

    public override void Activate() => _ = RefreshCommand.ExecuteAsync();

    private async Task LoadAsync()
    {
        var sections = await Task.Run(() => App.Services.SystemInfo.Read());
        Sections.Clear();
        foreach (var section in sections)
        {
            Sections.Add(section);
        }
    }

    private async Task CopyAsync()
    {
        if (App.Dialogs is null)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var section in Sections)
        {
            text.AppendLine(section.Title);
            if (section.Rows.Count == 0)
            {
                text.Append("  ").AppendLine(section.EmptyText);
            }

            foreach (var row in section.Rows)
            {
                text.Append("  ").Append(row.Label).Append(": ").AppendLine(row.Value);
            }
        }

        await App.Dialogs.CopyTextAsync(text.ToString());
        App.Log.Success("System summary copied. Serial numbers are not included.");
    }
}

public sealed class SettingsPage : PageViewModel
{
    private const string ReleasesUrl = "https://github.com/Forger-Digital-Solutions/ForgerEMS/releases";

    private string _updateText = "Not checked yet.";
    private bool _updateAvailable;
    private string _releaseUrl = ReleasesUrl;
    private string _supportBundleText = string.Empty;

    public SettingsPage(AppContextViewModel app)
        : base(app, "Settings", "Updates, stored data and legal documents.", "IconSliders")
    {
        CheckCommand = new AsyncCommand(CheckForUpdatesAsync, app.Report);
        OpenReleaseCommand = new AsyncCommand(() => app.OpenAsync(_releaseUrl), app.Report);
        OpenDataCommand = new AsyncCommand(() => OpenDirectoryAsync(app.Services.Paths.DataDirectory), app.Report);
        OpenLogsCommand = new AsyncCommand(() => OpenDirectoryAsync(app.Services.Paths.StateDirectory), app.Report);
        ExportSupportBundleCommand = new AsyncCommand(ExportSupportBundleAsync, app.Report);
        DocumentCommand = new Command((object? name) => ShowDocument((string)name!));
    }

    public AsyncCommand CheckCommand { get; }
    public AsyncCommand OpenReleaseCommand { get; }
    public AsyncCommand OpenDataCommand { get; }
    public AsyncCommand OpenLogsCommand { get; }
    public AsyncCommand ExportSupportBundleCommand { get; }
    public Command DocumentCommand { get; }

    public string Version => AppReleaseInfo.DisplayVersion;
    public string UpdateTrustPolicyText =>
        ForgerEMS.Core.Services.UpdateTrust.ProductionUpdateTrustEngine.DescribeRuntimeTrustPolicy(isWindows: false);
    public string ConfigPath => App.Services.Paths.ConfigDirectory;
    public string DataPath => App.Services.Paths.DataDirectory;
    public string LogPath => App.Services.Paths.LogFile;

    public string SupportBundleText
    {
        get => _supportBundleText;
        private set
        {
            if (SetProperty(ref _supportBundleText, value))
            {
                OnPropertyChanged(nameof(HasSupportBundleText));
            }
        }
    }

    public bool HasSupportBundleText => SupportBundleText.Length > 0;

    public bool CheckOnStart
    {
        get => App.Services.Preferences.Current.CheckForUpdatesOnStart;
        set
        {
            App.SavePreferences(App.Services.Preferences.Current with { CheckForUpdatesOnStart = value });
            OnPropertyChanged();
        }
    }

    public bool IncludePrereleases
    {
        get => App.Services.Preferences.Current.IncludePrereleases;
        set
        {
            App.SavePreferences(App.Services.Preferences.Current with { IncludePrereleases = value });
            OnPropertyChanged();
        }
    }

    public string UpdateText
    {
        get => _updateText;
        private set => SetProperty(ref _updateText, value);
    }

    public bool UpdateAvailable
    {
        get => _updateAvailable;
        private set => SetProperty(ref _updateAvailable, value);
    }

    public async Task CheckForUpdatesAsync()
    {
        UpdateText = "Checking GitHub releases…";
        UpdateAvailable = false;
        var service = new GitHubReleaseUpdateCheckService(targetArchitecture: "linux-x64");
        var result = await service.CheckForNewerReleaseAsync(
            AppReleaseInfo.Version,
            null,
            IncludePrereleases ? UpdateReleaseChannel.BetaRcAllowed : UpdateReleaseChannel.StableOnly);

        _releaseUrl = result.ReleaseNotesUrl.StartsWith("https://", StringComparison.Ordinal)
            ? result.ReleaseNotesUrl
            : ReleasesUrl;

        var newer = AppSemanticVersion.TryParse(result.LatestVersionLabel, out var latest) &&
                    AppSemanticVersion.TryParse(AppReleaseInfo.Version, out var current) &&
                    latest.CompareTo(current) > 0;

        UpdateAvailable = newer;
        UpdateText = newer
            ? $"Version {result.LatestVersionLabel} is published. Open the release page to get the Linux download."
            : result.Succeeded
                ? "You are on the latest published version."
                : "Could not check for updates. " + result.ErrorMessage;
        App.Log.Info(UpdateText);
    }

    private async Task ExportSupportBundleAsync()
    {
        var result = await Task.Run(() => SupportBundleExporter.Export(App.Services.Paths, App.Services.SystemInfo));
        SupportBundleText = result.Message;
        if (result.Succeeded)
        {
            App.Log.Success(result.Message);
        }
        else
        {
            App.Log.Error(result.Message);
        }
    }

    private async Task OpenDirectoryAsync(string path)
    {
        Directory.CreateDirectory(path);
        await App.OpenAsync(path);
    }

    private void ShowDocument(string name)
    {
        var body = name switch
        {
            "Terms of Use" => LinuxDocumentTexts.Terms(),
            "Privacy" => LinuxDocumentTexts.Privacy(),
            "Legal notices" => LinuxDocumentTexts.Legal(),
            "Third-party notices" => LinuxDocumentTexts.ThirdPartyNotices(),
            "FAQ" => LinuxDocumentTexts.Faq(),
            _ => LinuxDocumentTexts.About()
        };
        App.ShowDocument(name, body);
    }
}
