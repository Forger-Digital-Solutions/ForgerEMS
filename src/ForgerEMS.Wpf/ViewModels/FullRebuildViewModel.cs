using System.Collections.ObjectModel;
using System.IO;
using ForgerEMS.Core.Rebuild;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace VentoyToolkitSetup.Wpf.ViewModels;

public sealed record EraseOutcome(bool Ok, string DriveLetter, string Message);

/// <summary>Everything the Full Rebuild window needs from the rest of the app.</summary>
public interface IFullRebuildOperations
{
    bool IsElevated { get; }
    string? SystemDrive { get; }
    string ApplicationPath { get; }

    /// <summary>Room the selected toolkit needs at least, or 0 when unknown.</summary>
    long RequiredToolkitBytes { get; }

    Task<IReadOnlyList<UsbDisk>> ListDisksAsync();
    Task<EraseOutcome> EraseAsync(UsbDisk disk, string confirmation);

    /// <summary>Opens the official Ventoy installer. The user chooses the disk in its window.</summary>
    Task<EraseOutcome> LaunchVentoyAsync();

    Task<RebuildPlan> PlanRebuildAsync(string root, bool includeDownloads);
    Task<RebuildResult> ApplyRebuildAsync(string root, RebuildPlan plan);

    /// <summary>True when the drive holds nothing but what a fresh format or Ventoy leaves.</summary>
    bool LooksFreshlyFormatted(string root);

    Task SetupToolkitAsync(string root, UsbDisk? confirmedDisk = null);
    bool Confirm(string title, string message);

    /// <summary>Verifies that the Mode C1 target volume has not been swapped since it was selected.</summary>
    bool VerifyTargetUnchanged(string root);

    /// <summary>Starts ForgerEMS again as administrator and closes this one.</summary>
    void RestartAsAdministrator();
}

/// <summary>
/// "Full Rebuild USB": rebuild only ForgerEMS's own files, or erase the whole drive. No drive is
/// ever chosen for the user, and nothing destructive starts without its own confirmation.
/// </summary>
public sealed class FullRebuildViewModel : ObservableObject
{
    private readonly IFullRebuildOperations _operations;
    private bool _isToolkitMode;
    private bool _isEraseMode;
    private bool _includeDownloads;
    private bool _installVentoy = true;
    private bool _busy;
    private bool _waitingForVentoy;
    private string _confirmation = string.Empty;
    private string _status = "Choose what to rebuild.";
    private UsbDisk? _selectedDisk;
    private IReadOnlyList<UsbDisk> _allDisks = [];
    private RebuildPlan? _plan;

    public FullRebuildViewModel(IFullRebuildOperations operations, string? targetRoot, string targetName)
    {
        _operations = operations;
        TargetRoot = targetRoot;
        TargetName = targetRoot is null
            ? "No USB drive is selected in USB Builder."
            : $"{targetRoot} ({targetName})";

        PreviewCommand = new AsyncRelayCommand(PreviewAsync, () => !IsBusy && IsToolkitMode && TargetRoot is not null);
        RebuildCommand = new AsyncRelayCommand(RebuildAsync, () => !IsBusy && IsToolkitMode && _plan is not null);
        RefreshDisksCommand = new AsyncRelayCommand(RefreshDisksAsync, () => !IsBusy && IsEraseMode && _operations.IsElevated);
        EraseCommand = new AsyncRelayCommand(EraseAsync, CanErase);
        ContinueAfterVentoyCommand = new AsyncRelayCommand(ContinueAfterVentoyAsync, () => !IsBusy && WaitingForVentoy);
        RestartCommand = new AsyncRelayCommand(RestartAsync, () => !IsBusy && NeedsAdministrator);
    }

    public bool NeedsAdministrator => IsEraseMode && !_operations.IsElevated;

    public string? TargetRoot { get; }
    public string TargetName { get; }
    public ObservableCollection<string> PlannedFiles { get; } = [];
    public ObservableCollection<UsbDiskRow> Disks { get; } = [];

    public AsyncRelayCommand PreviewCommand { get; }
    public AsyncRelayCommand RebuildCommand { get; }
    public AsyncRelayCommand RefreshDisksCommand { get; }
    public AsyncRelayCommand EraseCommand { get; }
    public AsyncRelayCommand ContinueAfterVentoyCommand { get; }
    public AsyncRelayCommand RestartCommand { get; }

    public bool IsToolkitMode
    {
        get => _isToolkitMode;
        set
        {
            if (SetProperty(ref _isToolkitMode, value) && value)
            {
                IsEraseMode = false;
                Status = "Show what will be removed first. Nothing is changed by looking.";
            }

            Refresh();
        }
    }

    public bool IsEraseMode
    {
        get => _isEraseMode;
        set
        {
            if (value != _isEraseMode)
            {
                ConfirmationText = string.Empty;
                WaitingForVentoy = false;
            }

            if (SetProperty(ref _isEraseMode, value) && value)
            {
                IsToolkitMode = false;
                Status = _operations.IsElevated
                    ? "Press Find USB drives, then choose the drive to erase."
                    : "Erasing a drive needs administrator rights.";
            }

            Refresh();
        }
    }

    public bool IncludeDownloads
    {
        get => _includeDownloads;
        set
        {
            if (SetProperty(ref _includeDownloads, value))
            {
                ClearPlan();
            }
        }
    }

    public bool InstallVentoy
    {
        get => _installVentoy;
        set
        {
            if (!SetProperty(ref _installVentoy, value))
            {
                return;
            }

            ConfirmationText = string.Empty;
            WaitingForVentoy = false;
            OnPropertyChanged(nameof(BlockReason));
            OnPropertyChanged(nameof(ConfirmationPrompt));
            Refresh();
        }
    }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (SetProperty(ref _busy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }

            Refresh();
        }
    }

    public bool IsNotBusy => !IsBusy;

    public bool WaitingForVentoy
    {
        get => _waitingForVentoy;
        private set
        {
            SetProperty(ref _waitingForVentoy, value);
            Refresh();
        }
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Null until the user picks one; a refresh clears it again.</summary>
    public UsbDiskRow? SelectedDisk
    {
        get => _selectedDisk is null ? null : Disks.FirstOrDefault(row => row.Disk == _selectedDisk);
        set
        {
            // Ventoy was being installed for the earlier choice, not for this one.
            if (_selectedDisk != value?.Disk)
            {
                WaitingForVentoy = false;
            }

            _selectedDisk = value?.Disk;
            ConfirmationText = string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedDetails));
            OnPropertyChanged(nameof(BlockReason));
            OnPropertyChanged(nameof(ConfirmationPrompt));
            Refresh();
        }
    }

    public string SelectedDetails => _selectedDisk is null
        ? (Disks.Count == 0
            ? "No removable USB drives listed. Press Find USB drives with administrator rights."
            : "No drive selected. Pick one drive above to inspect its model, capacity, connection and serial.")
        : UsbDiskRow.Describe(_selectedDisk);

    public string BlockReason => _selectedDisk is null ? string.Empty : Block(_selectedDisk) ?? string.Empty;

    private string? Block(UsbDisk disk) =>
        DiskErase.GetBlockReason(disk, _allDisks, _operations.SystemDrive, _operations.ApplicationPath,
            _operations.RequiredToolkitBytes)
        // The user picks the drive again inside Ventoy's own window, so it must be unmistakable there.
        ?? (InstallVentoy && _allDisks.Any(other => other.Number != disk.Number && IsUsb(other) &&
                other.SizeBytes == disk.SizeBytes && other.Model.Equals(disk.Model, StringComparison.OrdinalIgnoreCase))
            ? "Another USB drive looks the same in Ventoy's list. Unplug it, then find the drives again."
            : null);

    private static bool IsUsb(UsbDisk disk) => disk.BusType.Equals("USB", StringComparison.OrdinalIgnoreCase);

    public bool CanEnterConfirmation => !IsBusy && !WaitingForVentoy && IsEraseMode &&
        _operations.IsElevated && _selectedDisk is not null && BlockReason.Length == 0;

    public string ConfirmationPrompt => WaitingForVentoy ? "Waiting for Ventoy. Verify the drive before continuing."
        : _selectedDisk is null ? "Select an eligible drive to enable confirmation."
        : BlockReason.Length > 0 ? "Erasing this drive is blocked."
        : $"ALL files on this drive will be erased. To confirm, type: {DiskErase.ConfirmationPhrase(_selectedDisk)}";

    public string ConfirmationText
    {
        get => _confirmation;
        set
        {
            SetProperty(ref _confirmation, value ?? string.Empty);
            Refresh();
        }
    }

    private bool CanErase() =>
        CanEnterConfirmation && _selectedDisk is not null && DiskErase.IsConfirmed(_selectedDisk, ConfirmationText);

    private async Task PreviewAsync()
    {
        await RunAsync(async () =>
        {
            Status = "Looking for the files ForgerEMS wrote…";
            var plan = await _operations.PlanRebuildAsync(TargetRoot!, IncludeDownloads);
            ClearPlan();
            _plan = plan;
            foreach (var item in plan.Items)
            {
                PlannedFiles.Add($"{item.RelativePath}  —  {item.Why}");
            }

            Status = $"{plan.Items.Count} ForgerEMS file(s) will be removed and written again. " +
                     "Everything else on the drive stays." +
                     (plan.Problems.Count > 0 ? $" {plan.Problems.Count} item(s) could not be checked and will be left." : string.Empty);
        });
    }

    private async Task RebuildAsync()
    {
        var plan = _plan!;
        if (!_operations.Confirm("Rebuild toolkit",
                $"Remove {plan.Items.Count} file(s) that ForgerEMS wrote on {TargetName}, then set the toolkit up again? " +
                "Your own files are not touched."))
        {
            return;
        }

        await RunAsync(async () =>
        {
            if (!_operations.VerifyTargetUnchanged(TargetRoot!))
            {
                Status = "The drive has changed or been removed. Nothing was changed. Refresh USB targets and try again.";
                return;
            }

            Status = "Removing ForgerEMS files…";
            var result = await _operations.ApplyRebuildAsync(TargetRoot!, plan);
            ClearPlan();
            if (result.Failed.Count != 0)
            {
                Status = $"Stopped before setup. Preview again. {result.Failed[0]}";
                return;
            }

            if (result.DriveLost || !_operations.VerifyTargetUnchanged(TargetRoot!))
            {
                Status = "The drive was disconnected. Plug it in and run the rebuild again.";
                return;
            }

            Status = "Setting the toolkit up again…";
            await _operations.SetupToolkitAsync(TargetRoot!);
            Status = "The toolkit has been rebuilt.";
        });
    }

    private async Task RefreshDisksAsync()
    {
        await RunAsync(async () =>
        {
            SelectedDisk = null;
            WaitingForVentoy = false;
            _allDisks = await _operations.ListDisksAsync();
            Disks.Clear();
            foreach (var disk in _allDisks.Where(IsUsb))
            {
                Disks.Add(new UsbDiskRow(disk));
            }

            Status = Disks.Count == 0 ? "No USB drive was found." : "Choose the drive to erase. None is selected for you.";
            OnPropertyChanged(nameof(SelectedDetails));
        });
    }

    private async Task EraseAsync()
    {
        var confirmed = _selectedDisk!;
        var typed = ConfirmationText;
        var installVentoy = InstallVentoy;
        await RunAsync(async () =>
        {
            // The list may be minutes old: look again before anything destructive.
            _allDisks = await _operations.ListDisksAsync();
            var now = _allDisks.FirstOrDefault(d => d.Number == confirmed.Number);
            if (now is null || !DiskErase.IsSameDisk(confirmed, now))
            {
                Status = "That drive has changed or been removed. Nothing was erased. Find the drives again.";
                return;
            }

            if (!IsEraseMode || _selectedDisk != confirmed || InstallVentoy != installVentoy || ConfirmationText != typed)
            {
                Status = "The selection changed. Check the drive and confirm again.";
                return;
            }

            var reason = Block(now);
            if (reason is not null)
            {
                Status = $"{reason} Nothing was erased.";
                return;
            }

            ConfirmationText = string.Empty;
            var newline = Environment.NewLine;
            if (!_operations.Confirm("Erase the whole drive",
                    $"ALL files on this drive will be erased:{newline}{newline}{UsbDiskRow.Describe(now)}{newline}{newline}" +
                    "This cannot be undone. Erase it?"))
            {
                Status = "Nothing was erased.";
                return;
            }

            // Recheck both paths after the final dialog, which can stay open indefinitely.
            _allDisks = await _operations.ListDisksAsync();
            var current = _allDisks.FirstOrDefault(d => d.Number == confirmed.Number);
            if (current is null || !DiskErase.IsSameDisk(confirmed, current) || Block(current) is not null ||
                _selectedDisk != confirmed || !IsEraseMode || InstallVentoy != installVentoy)
            {
                Status = "The drive or its safety status changed. Find the drives again.";
                return;
            }

            if (installVentoy)
            {
                var launch = await _operations.LaunchVentoyAsync();
                Status = launch.Ok
                    ? $"In Ventoy's window choose the drive that is {UsbDiskRow.Summary(now)}, install, close it, then press Continue."
                    : $"{launch.Message} Nothing was erased.";
                WaitingForVentoy = launch.Ok;
                return;
            }

            Status = "Erasing and formatting…";
            var erased = await _operations.EraseAsync(now, typed);
            if (!erased.Ok)
            {
                Status = erased.Message;
                return;
            }

            await BuildOnAsync(erased.DriveLetter, confirmed);
        });
    }

    private async Task ContinueAfterVentoyAsync()
    {
        var confirmed = _selectedDisk!;
        await RunAsync(async () =>
        {
            var allDisks = await _operations.ListDisksAsync();
            var matches = allDisks.Where(d => IsUsb(d) && d.SizeBytes == confirmed.SizeBytes &&
                d.Model.Equals(confirmed.Model, StringComparison.OrdinalIgnoreCase) &&
                d.UniqueId.Equals(confirmed.UniqueId, StringComparison.OrdinalIgnoreCase) &&
                d.SerialNumber.Equals(confirmed.SerialNumber, StringComparison.OrdinalIgnoreCase)).ToList();
            var matched = matches.Count == 1 ? matches[0] : null;
            if (matched is not null &&
                DiskErase.GetDataBlockReason(matched, allDisks, matched.VentoyDataLetter, _operations.SystemDrive, _operations.ApplicationPath, _operations.RequiredToolkitBytes) is { } blockReason)
            {
                Status = $"{blockReason} Nothing else was done.";
                return;
            }

            var data = matched?.Volumes.FirstOrDefault(v =>
                v.Label.Equals("Ventoy", StringComparison.OrdinalIgnoreCase) && v.Letter.Length == 1);
            if (data is null)
            {
                Status = "Ventoy has not been installed on the drive you confirmed, so nothing else was done. " +
                         "Finish the installation in Ventoy and press Continue, or find the drives again.";
                return;
            }

            if (!_operations.LooksFreshlyFormatted($"{data.Letter}:\\"))
            {
                Status = $"{data.Letter}: still holds files, so nothing else was done. " +
                         "In Ventoy choose Install (not Update), which erases the drive, then press Continue.";
                return;
            }

            WaitingForVentoy = false;
            await BuildOnAsync(data.Letter, matched!);
        });
    }

    private async Task BuildOnAsync(string letter, UsbDisk confirmed)
    {
        Status = "Building the toolkit on the new drive…";
        SelectedDisk = null;
        Disks.Clear();
        var disks = await _operations.ListDisksAsync();
        if (!DiskErase.IsConfirmedVolume(confirmed, disks, letter, _operations.SystemDrive, _operations.ApplicationPath))
        {
            Status = "The drive was erased, but its new volume could not be verified. Toolkit setup stopped.";
            return;
        }

        await _operations.SetupToolkitAsync($"{letter}:\\", confirmed);
        Status = $"The drive was erased and the toolkit is on {letter}:.";
    }

    private Task RestartAsync()
    {
        try
        {
            _operations.RestartAsAdministrator();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Status = "Administrator rights were not given. Nothing was changed.";
        }

        return Task.CompletedTask;
    }

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
                                              or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            Status = $"The operation stopped: {exception.Message} You can run it again.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearPlan()
    {
        _plan = null;
        PlannedFiles.Clear();
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanEnterConfirmation));
        OnPropertyChanged(nameof(ConfirmationPrompt));
        OnPropertyChanged(nameof(NeedsAdministrator));
        RestartCommand?.RaiseCanExecuteChanged();
        PreviewCommand?.RaiseCanExecuteChanged();
        RebuildCommand?.RaiseCanExecuteChanged();
        RefreshDisksCommand?.RaiseCanExecuteChanged();
        EraseCommand?.RaiseCanExecuteChanged();
        ContinueAfterVentoyCommand?.RaiseCanExecuteChanged();
    }
}

public sealed class UsbDiskRow(UsbDisk disk)
{
    public UsbDisk Disk { get; } = disk;
    public string Title => Summary(Disk);

    public static string Summary(UsbDisk disk)
    {
        var letters = string.Join(", ", disk.Volumes.Where(v => v.Letter.Length > 0)
            .Select(v => v.Label.Length > 0 ? $"{v.Letter}: {v.Label}" : $"{v.Letter}:"));
        return $"Disk {disk.Number} — {disk.Model}, {Size(disk.SizeBytes)}" + (letters.Length > 0 ? $" ({letters})" : " (no volume)");
    }

    public static string Describe(UsbDisk disk) =>
        $"{Summary(disk)}{Environment.NewLine}Connection: {(disk.BusType.Length > 0 ? disk.BusType : "not reported")} · Serial number: {(disk.SerialNumber.Length > 0 ? disk.SerialNumber : "not reported")}" +
        string.Concat(disk.Volumes.Select(v =>
            $"{Environment.NewLine}  {(v.Letter.Length > 0 ? v.Letter + ":" : "—")}  {(v.Label.Length > 0 ? v.Label : "no name")}, " +
            $"{(v.FileSystem.Length > 0 ? v.FileSystem : "not formatted")}, {Size(v.SizeBytes)}"));

    private static string Size(long bytes) => bytes >= 1_000_000_000
        ? $"{bytes / 1_000_000_000d:0.#} GB"
        : $"{bytes / 1_000_000d:0} MB";
}
