using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ForgerEMS.Core.Backup;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

public sealed record BackupRow(
    string BackupId,
    string CreatedText,
    string ProfileId,
    string SummaryText,
    string Compression,
    BackupHistoryEntry Entry);

public sealed class BackupRecoveryPage : PageViewModel
{
    private BackupRow? _selectedBackup;
    private bool _includeOwnedFiles = true;
    private bool _useZstdCompression = true;
    private bool _isBusy;
    private string _statusMessage = "Create verified toolkit configuration & owned-file backups, verify integrity, restore, or migrate to another USB folder.";
    private string _zstdAvailabilityText = "Checking zstd availability…";

    public BackupRecoveryPage(AppContextViewModel app)
        : base(app, "Backup & Recovery", "Verified toolkit configuration backups, integrity checks, restoration, and USB migration.", "IconBackup")
    {
        CreateBackupCommand = new AsyncCommand(CreateBackupAsync, app.Report, () => !IsBusy && HasSourceFolder);
        VerifyBackupCommand = new AsyncCommand(VerifySelectedAsync, app.Report, () => !IsBusy && SelectedBackup is not null);
        RestoreBackupCommand = new AsyncCommand(RestoreSelectedAsync, app.Report, () => !IsBusy && SelectedBackup is not null);
        MigrateCommand = new AsyncCommand(MigrateAsync, app.Report, () => !IsBusy && HasSourceFolder);

        app.ToolkitFolderChanged += (_, _) => OnSourceChanged();
        LoadHistory();
        _ = CheckZstdAsync();
    }

    public ObservableCollection<BackupRow> Backups { get; } = new();

    public AsyncCommand CreateBackupCommand { get; }
    public AsyncCommand VerifyBackupCommand { get; }
    public AsyncCommand RestoreBackupCommand { get; }
    public AsyncCommand MigrateCommand { get; }

    public bool HasSourceFolder => !string.IsNullOrWhiteSpace(App.ToolkitFolder) && Directory.Exists(App.ToolkitFolder) && App.Services.Manifest is not null;
    public string SourceFolderText => string.IsNullOrWhiteSpace(App.ToolkitFolder) ? "No toolkit folder selected (choose one on Toolkit)." : App.ToolkitFolder;
    public string ZstdAvailabilityText { get => _zstdAvailabilityText; private set => SetProperty(ref _zstdAvailabilityText, value); }

    public bool IncludeOwnedFiles { get => _includeOwnedFiles; set => SetProperty(ref _includeOwnedFiles, value); }
    public bool UseZstdCompression { get => _useZstdCompression; set => SetProperty(ref _useZstdCompression, value); }

    public BackupRow? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetProperty(ref _selectedBackup, value))
            {
                VerifyBackupCommand.Refresh();
                RestoreBackupCommand.Refresh();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CreateBackupCommand.Refresh();
                VerifyBackupCommand.Refresh();
                RestoreBackupCommand.Refresh();
                MigrateCommand.Refresh();
            }
        }
    }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    private async Task CheckZstdAsync()
    {
        var available = await ToolkitBackupCenter.IsZstdAvailableAsync();
        ZstdAvailabilityText = available
            ? "zstd compression engine detected (external CLI; verified SHA-256 archive)."
            : "zstd CLI not installed; compressed backups will use standard ZIP fallback.";
    }

    private void OnSourceChanged()
    {
        OnPropertyChanged(nameof(HasSourceFolder));
        OnPropertyChanged(nameof(SourceFolderText));
        CreateBackupCommand.Refresh();
        MigrateCommand.Refresh();
    }

    private void LoadHistory()
    {
        Backups.Clear();
        foreach (var entry in App.Services.BackupCenter.LoadHistory())
        {
            Backups.Add(new BackupRow(
                entry.BackupId,
                entry.CreatedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                entry.CuratedProfileId,
                $"{entry.FileCount} file(s) · {UsbTargetInfo.FormatBytes(entry.TotalBytes)}",
                entry.CompressionMethod,
                entry));
        }

        SelectedBackup = Backups.FirstOrDefault();
    }

    private string[] ResolveActiveCategories()
    {
        var saved = App.Services.Preferences.Current.Categories;
        if (saved.Length > 0) return saved;
        return App.Services.Manifest?.Categories.Where(c => c.DefaultIncluded || c.Required).Select(c => c.Id).ToArray()
               ?? [ToolkitCategories.Core];
    }

    private async Task CreateBackupAsync()
    {
        if (!HasSourceFolder || App.Services.Manifest is not { } catalog) return;
        IsBusy = true;
        StatusMessage = "Creating verified toolkit backup…";
        try
        {
            var cats = ResolveActiveCategories();
            var manifest = await App.Services.BackupCenter.CreateBackupAsync(
                App.ToolkitFolder, catalog, "active-selection", cats, IncludeOwnedFiles, UseZstdCompression);
            LoadHistory();
            StatusMessage = $"Created backup {manifest.BackupId} ({manifest.Entries.Length} entries, compression: {manifest.CompressionMethod}).";
            App.Log.Success(StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task VerifySelectedAsync()
    {
        if (SelectedBackup is null) return;
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => ToolkitBackupCenter.VerifyBackup(SelectedBackup.Entry.BackupDirectory));
            StatusMessage = result.Summary;
            if (result.Valid) App.Log.Success($"Backup {SelectedBackup.BackupId}: {result.Summary}");
            else App.Log.Error($"Backup {SelectedBackup.BackupId}: {result.Summary}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreSelectedAsync()
    {
        if (SelectedBackup is null || App.Dialogs is null || App.Services.Manifest is not { } catalog) return;
        var destination = await App.Dialogs.PickFolderAsync("Choose destination folder for toolkit restoration", App.ToolkitFolder);
        if (string.IsNullOrWhiteSpace(destination)) return;

        if (UsbTargetSafety.IsProtectedUnixMountPoint(destination) || UsbTargetSafety.IsLinkOrReparsePoint(destination))
        {
            StatusMessage = $"Refused to restore into protected system or symbolic-link folder '{destination}'.";
            App.Log.Error(StatusMessage);
            return;
        }

        if (!await App.ConfirmAsync(
            "Restore verified backup?",
            $"Restore toolkit configuration and verified ForgerEMS-owned files from {SelectedBackup.BackupId} into:\n{destination}\n\nUnowned user files at the destination are never overwritten.",
            "Restore backup"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await Task.Run(() =>
                ToolkitBackupCenter.RestoreToTarget(SelectedBackup.Entry.BackupDirectory, destination, catalog, IncludeOwnedFiles));
            StatusMessage = result.Summary;
            if (result.Succeeded)
            {
                if (result.RestoredCategories.Length > 0)
                {
                    App.SavePreferences(App.Services.Preferences.Current with { Categories = result.RestoredCategories });
                }

                App.Log.Success(result.Summary);
            }
            else
            {
                App.Log.Error(result.Summary);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task MigrateAsync()
    {
        if (!HasSourceFolder || App.Dialogs is null || App.Services.Manifest is not { } catalog) return;
        var destination = await App.Dialogs.PickFolderAsync("Choose destination USB/folder for toolkit migration", App.Services.Paths.DataDirectory);
        if (string.IsNullOrWhiteSpace(destination)) return;

        if (UsbTargetSafety.IsProtectedUnixMountPoint(destination) || UsbTargetSafety.IsLinkOrReparsePoint(destination))
        {
            StatusMessage = $"Refused to migrate into protected system or symbolic-link folder '{destination}'.";
            App.Log.Error(StatusMessage);
            return;
        }

        if (!await App.ConfirmAsync(
            "Migrate toolkit to destination?",
            $"Back up and migrate ForgerEMS configuration and verified owned files from:\n{App.ToolkitFolder}\nto:\n{destination}\n\nExisting user files on the destination are preserved.",
            "Migrate toolkit"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await App.Services.BackupCenter.MigrateToolkitAsync(
                App.ToolkitFolder, destination, catalog, "migrated", ResolveActiveCategories(), UseZstdCompression);
            LoadHistory();
            StatusMessage = result.Summary;
            if (result.Succeeded) App.Log.Success(result.Summary);
            else App.Log.Error(result.Summary);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
