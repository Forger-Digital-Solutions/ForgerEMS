using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace ForgerEMS.Linux.ViewModels;

/// <summary>State shared by every page: services, detected drives, the toolkit folder and dialogs.</summary>
public sealed class AppContextViewModel : ObservableObject
{
    private LinuxVolume? _selectedVolume;
    private string _driveError = string.Empty;
    private string _fingerprint = string.Empty;
    private bool _scanning;
    private bool _isConfirmOpen;
    private string _confirmTitle = string.Empty;
    private string _confirmBody = string.Empty;
    private string _confirmAction = string.Empty;
    private TaskCompletionSource<bool>? _confirmation;
    private bool _isDocumentOpen;
    private string _documentTitle = string.Empty;
    private string _documentBody = string.Empty;

    public AppContextViewModel(AppServices services, ActivityLog log)
    {
        Services = services;
        Log = log;
        ConfirmCommand = new Command(() => CloseConfirmation(true));
        CancelConfirmCommand = new Command(() => CloseConfirmation(false));
        CloseDocumentCommand = new Command(() => IsDocumentOpen = false);
    }

    public AppServices Services { get; }
    public ActivityLog Log { get; }
    public IDialogs? Dialogs { get; set; }
    public Action<string>? Navigate { get; set; }

    public ObservableCollection<LinuxVolume> Volumes { get; } = new();

    public LinuxVolume? SelectedVolume
    {
        get => _selectedVolume;
        set
        {
            if (SetProperty(ref _selectedVolume, value))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? SelectionChanged;
    public event EventHandler? VolumesChanged;
    public event EventHandler? ToolkitFolderChanged;

    public string DriveError
    {
        get => _driveError;
        private set => SetProperty(ref _driveError, value);
    }

    private LinuxVolume? _toolkitVolume;

    public LinuxVolume? ToolkitVolume => _toolkitVolume;

    public string ToolkitFolder
    {
        get => Services.Preferences.Current.ToolkitFolder;
        set
        {
            var matched = Volumes.FirstOrDefault(v =>
                !string.IsNullOrEmpty(v.MountPoint) &&
                string.Equals(v.MountPoint, value, StringComparison.Ordinal));
            if (value == ToolkitFolder)
            {
                if (_toolkitVolume is null && matched is not null)
                {
                    _toolkitVolume = matched;
                }

                return;
            }

            _toolkitVolume = matched;
            SavePreferences(Services.Preferences.Current with { ToolkitFolder = value });
            OnPropertyChanged();
            ToolkitFolderChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetToolkitVolume(LinuxVolume volume)
    {
        var mountPoint = volume.MountPoint ?? string.Empty;
        _toolkitVolume = volume;
        if (mountPoint == ToolkitFolder)
        {
            ToolkitFolderChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        SavePreferences(Services.Preferences.Current with { ToolkitFolder = mountPoint });
        OnPropertyChanged(nameof(ToolkitFolder));
        ToolkitFolderChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SavePreferences(Preferences preferences)
    {
        var error = Services.Preferences.Save(preferences);
        if (error is not null)
        {
            Log.Error(error);
        }
    }

    /// <summary>Rescans only when block devices or mounts have changed.</summary>
    public Task RefreshIfChangedAsync() =>
        Services.Drives.Fingerprint() == _fingerprint ? Task.CompletedTask : RefreshDrivesAsync();

    public async Task RefreshDrivesAsync()
    {
        if (_scanning)
        {
            return;
        }

        _scanning = true;
        try
        {
            var fingerprint = Services.Drives.Fingerprint();
            var scan = await Services.Drives.ScanAsync();
            _fingerprint = fingerprint;

            var previous = SelectedVolume?.DevicePath;
            var before = Volumes.Select(v => v.DevicePath).ToHashSet();
            Volumes.Clear();
            foreach (var volume in scan.Volumes)
            {
                Volumes.Add(volume);
                if (!before.Contains(volume.DevicePath))
                {
                    Log.Info($"Drive detected: {volume.DisplayName} ({volume.DevicePath})");
                }
            }

            foreach (var gone in before.Where(path => scan.Volumes.All(v => v.DevicePath != path)))
            {
                Log.Info($"Drive removed: {gone}");
            }

            if (scan.Error is not null && scan.Error != DriveError)
            {
                Log.Error(scan.Error);
            }

            DriveError = scan.Error ?? string.Empty;
            SelectedVolume = Volumes.FirstOrDefault(v => v.DevicePath == previous)
                             ?? Volumes.FirstOrDefault(v => v.ToTarget().IsPreferredUsbTarget)
                             ?? Volumes.FirstOrDefault(v => v.ToTarget().IsSelectable)
                             ?? Volumes.FirstOrDefault();
            VolumesChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _scanning = false;
        }
    }

    public bool IsConfirmOpen
    {
        get => _isConfirmOpen;
        private set => SetProperty(ref _isConfirmOpen, value);
    }

    public string ConfirmTitle
    {
        get => _confirmTitle;
        private set => SetProperty(ref _confirmTitle, value);
    }

    public string ConfirmBody
    {
        get => _confirmBody;
        private set => SetProperty(ref _confirmBody, value);
    }

    public string ConfirmActionText
    {
        get => _confirmAction;
        private set => SetProperty(ref _confirmAction, value);
    }

    public Command ConfirmCommand { get; }
    public Command CancelConfirmCommand { get; }

    /// <summary>Asks before an action that writes to a drive.</summary>
    public Task<bool> ConfirmAsync(string title, string body, string action)
    {
        _confirmation?.TrySetResult(false);
        _confirmation = new TaskCompletionSource<bool>();
        ConfirmTitle = title;
        ConfirmBody = body;
        ConfirmActionText = action;
        IsConfirmOpen = true;
        return _confirmation.Task;
    }

    private void CloseConfirmation(bool accepted)
    {
        IsConfirmOpen = false;
        _confirmation?.TrySetResult(accepted);
        _confirmation = null;
    }

    public bool IsDocumentOpen
    {
        get => _isDocumentOpen;
        set => SetProperty(ref _isDocumentOpen, value);
    }

    public string DocumentTitle
    {
        get => _documentTitle;
        private set => SetProperty(ref _documentTitle, value);
    }

    public string DocumentBody
    {
        get => _documentBody;
        private set => SetProperty(ref _documentBody, value);
    }

    public Command CloseDocumentCommand { get; }

    public void ShowDocument(string title, string body)
    {
        DocumentTitle = title;
        DocumentBody = body;
        IsDocumentOpen = true;
    }

    public async Task OpenAsync(string target)
    {
        if (!await Services.Shell.OpenAsync(target))
        {
            Log.Warning($"Could not open {target}. Copy the address and open it manually.");
        }
    }

    public void Report(Exception exception) => Log.Error("Something went wrong: " + exception.Message);
}
