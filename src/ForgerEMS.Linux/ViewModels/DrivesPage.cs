using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services.DriveValidation;
using VentoyToolkitSetup.Wpf.Services.Intelligence;

namespace ForgerEMS.Linux.ViewModels;

public sealed record ValidationChoice(DriveValidationMode Mode, string Name, string Detail);

public sealed class DrivesPage : PageViewModel, IDisposable
{
    private readonly DriveValidationService _validation = new();
    private CancellationTokenSource? _operation;
    private bool _isBusy;
    private double _progress;
    private bool _isProgressUnknown;
    private string _operationText = string.Empty;
    private string _resultTitle = string.Empty;
    private string _resultDetail = string.Empty;
    private StatusKind _resultKind = StatusKind.Neutral;
    private ValidationChoice _validationChoice;

    public DrivesPage(AppContextViewModel app)
        : base(app, "USB drives", "Detected removable media, speed checks and capacity validation.", "IconDrive")
    {
        ValidationChoices = new[]
        {
            new ValidationChoice(DriveValidationMode.QuickSafeCheck, "Quick check", "A few MB. Finds errors, not fake capacity."),
            new ValidationChoice(DriveValidationMode.SampledCapacityCheck, "Sampled check", "Tens of MB. Finds errors, not fake capacity."),
            new ValidationChoice(DriveValidationMode.FullFreeSpaceValidation, "Full capacity test", "Fills all free space. Reveals fake capacity. Can take hours.")
        };
        _validationChoice = ValidationChoices[0];

        RefreshCommand = new AsyncCommand(app.RefreshDrivesAsync, app.Report);
        MountCommand = new AsyncCommand(MountAsync, app.Report, () => Volume is { IsMounted: false } && !IsBusy);
        OpenCommand = new AsyncCommand(() => app.OpenAsync(Volume!.MountPoint!), app.Report, () => Volume?.IsMounted == true);
        UseForToolkitCommand = new Command(UseForToolkit, () => Volume is not null && Volume.ToTarget().IsSelectable);
        BenchmarkCommand = new AsyncCommand(BenchmarkAsync, app.Report, () => CanBenchmark);
        ValidateCommand = new AsyncCommand(ValidateAsync, app.Report, () => CanValidate);
        CancelCommand = new Command(() => _operation?.Cancel(), () => IsBusy);

        app.SelectionChanged += (_, _) => OnSelectionChanged();
        app.VolumesChanged += (_, _) => OnSelectionChanged();
    }

    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand MountCommand { get; }
    public AsyncCommand OpenCommand { get; }
    public Command UseForToolkitCommand { get; }
    public AsyncCommand BenchmarkCommand { get; }
    public AsyncCommand ValidateCommand { get; }
    public Command CancelCommand { get; }

    public IReadOnlyList<ValidationChoice> ValidationChoices { get; }

    public ValidationChoice ValidationChoice
    {
        get => _validationChoice;
        set => SetProperty(ref _validationChoice, value);
    }

    public LinuxVolume? Volume => App.SelectedVolume;
    public bool HasVolume => Volume is not null;
    public bool HasNoVolumes => App.Volumes.Count == 0;
    public bool NeedsMount => Volume is { IsMounted: false };

    public ObservableCollection<InfoRow> Details { get; } = new();

    public string SafetyText
    {
        get
        {
            if (Volume is null)
            {
                return string.Empty;
            }

            var target = Volume.ToTarget();
            if (!Volume.IsMounted)
            {
                return "Not mounted. Mount the volume to check, validate or build on it.";
            }

            return UsbTargetSafety.GetExecutionBlockReason(target) ?? "Safe to use. ForgerEMS never formats or erases drives.";
        }
    }

    public StatusKind SafetyKind =>
        Volume is null ? StatusKind.Neutral
        : !Volume.IsMounted ? StatusKind.Attention
        : UsbTargetSafety.GetExecutionBlockReason(Volume.ToTarget()) is null ? StatusKind.Good : StatusKind.Problem;

    private bool CanBenchmark =>
        !IsBusy && Volume is { IsMounted: true } && UsbTargetSafety.IsSafeForBenchmark(Volume.ToTarget(), out _);

    private bool CanValidate =>
        !IsBusy && Volume is { IsMounted: true } &&
        DriveValidationTargetSafety.IsSafeToStart(Volume.ToTarget(), new DriveValidationOptions(), out _);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public bool IsProgressUnknown
    {
        get => _isProgressUnknown;
        private set => SetProperty(ref _isProgressUnknown, value);
    }

    public string OperationText
    {
        get => _operationText;
        private set => SetProperty(ref _operationText, value);
    }

    public string ResultTitle
    {
        get => _resultTitle;
        private set
        {
            if (SetProperty(ref _resultTitle, value))
            {
                OnPropertyChanged(nameof(HasResult));
            }
        }
    }

    public bool HasResult => ResultTitle.Length > 0;

    public string ResultDetail
    {
        get => _resultDetail;
        private set => SetProperty(ref _resultDetail, value);
    }

    public StatusKind ResultKind
    {
        get => _resultKind;
        private set => SetProperty(ref _resultKind, value);
    }

    public override void Activate() => OnSelectionChanged();

    private void OnSelectionChanged()
    {
        Details.Clear();
        if (Volume is { } volume)
        {
            var target = volume.ToTarget();
            void Row(string label, string value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    Details.Add(new InfoRow(label, value));
                }
            }

            Row("Device", volume.DevicePath);
            Row("Mounted at", volume.MountPoint ?? "Not mounted");
            Row("Model", string.Join(" ", new[] { volume.Vendor, volume.Model }.Where(v => v.Length > 0)));
            Row("Serial", volume.Serial);
            Row("Volume UUID", volume.Uuid);
            Row("Connection", volume.Transport.ToUpperInvariant());
            Row("File system", volume.FileSystem);
            Row("Size", target.DisplayTotalBytes);
            Row("Free", volume.IsMounted ? target.DisplayFreeBytes : string.Empty);
            Row("Ventoy", volume.HasVentoyCompanion ? "Ventoy boot partition found" : "No Ventoy boot partition found");
        }

        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(HasVolume));
        OnPropertyChanged(nameof(HasNoVolumes));
        OnPropertyChanged(nameof(NeedsMount));
        OnPropertyChanged(nameof(SafetyText));
        OnPropertyChanged(nameof(SafetyKind));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        MountCommand.Refresh();
        OpenCommand.Refresh();
        UseForToolkitCommand.Refresh();
        BenchmarkCommand.Refresh();
        ValidateCommand.Refresh();
        CancelCommand.Refresh();
    }

    private void UseForToolkit()
    {
        if (Volume?.MountPoint is { } mountPoint)
        {
            App.ToolkitFolder = mountPoint;
            App.Log.Info($"Toolkit folder set to {mountPoint}");
            App.Navigate?.Invoke("Toolkit");
        }
    }

    private async Task MountAsync()
    {
        var volume = Volume!;
        var result = await App.Services.Drives.MountAsync(volume);
        if (result.Succeeded)
        {
            App.Log.Success(result.Output.Trim());
        }
        else
        {
            App.Log.Error($"Could not mount {volume.DevicePath}. {result.Error.Trim()}");
        }

        await App.RefreshDrivesAsync();
    }

    private async Task<bool> IsStillTheListedVolumeAsync(LinuxVolume expected, CancellationToken cancellationToken)
    {
        var scan = await App.Services.Drives.ScanAsync(cancellationToken);
        if (scan.Error is not null)
        {
            Finish("Drive check blocked", "Could not re-check connected drives before starting. Refresh the drive list and try again.", StatusKind.Problem);
            return false;
        }

        var live = scan.Volumes.FirstOrDefault(v =>
            string.Equals(v.MountPoint, expected.MountPoint, StringComparison.Ordinal));
        if (live is null)
        {
            Finish("Drive changed or removed",
                $"The drive at {expected.MountPoint} is no longer mounted. Refresh the drive list and select it again.",
                StatusKind.Problem);
            return false;
        }

        var reason = UsbTargetSafety.GetChangedDriveReason(expected.ToTarget(), live.Label, live.SizeBytes, live.Uuid);
        if (reason is not null ||
            !string.Equals(live.DevicePath, expected.DevicePath, StringComparison.Ordinal) ||
            (!string.IsNullOrWhiteSpace(expected.Serial) &&
             !string.IsNullOrWhiteSpace(live.Serial) &&
             !string.Equals(live.Serial, expected.Serial, StringComparison.OrdinalIgnoreCase)))
        {
            Finish("Drive changed",
                $"The drive mounted at {expected.MountPoint} is not the one that was listed. Refresh the drive list and select it again.",
                StatusKind.Problem);
            return false;
        }

        return true;
    }

    private async Task BenchmarkAsync()
    {
        var volume = Volume!;
        var target = volume.ToTarget();
        using var operation = Begin("Measuring write and read speed", unknownProgress: true);
        try
        {
            if (!await IsStillTheListedVolumeAsync(volume, operation.Token))
            {
                return;
            }

            var result = await Task.Run(() => UsbFileBenchmarkEngine.RunAsync(target, null, operation.Token));
            if (!result.Succeeded)
            {
                Finish("Speed check did not complete", result.SummaryLine, StatusKind.Problem);
                return;
            }

            var read = result.ReadLikelyCached || result.ReadIsEstimate
                ? "Read not verified: the system cache probably served it."
                : $"Read {result.ReadSpeedMBps:0.0} MB/s.";
            Finish($"Write {result.WriteSpeedMBps:0.0} MB/s", $"{read} Test size {result.TestSizeMb} MB on {Volume?.DisplayName}.",
                StatusKind.Good);
        }
        catch (OperationCanceledException)
        {
            Finish("Speed check cancelled", "No result was recorded.", StatusKind.Neutral);
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }
    }

    private async Task ValidateAsync()
    {
        var volume = Volume!;
        var target = volume.ToTarget();
        var choice = ValidationChoice;
        var identity = string.IsNullOrWhiteSpace(volume.Uuid) ? volume.DevicePath : $"{volume.DevicePath} (UUID {volume.Uuid})";
        var confirmed = await App.ConfirmAsync(
            $"Validate {volume.DisplayName}?",
            (choice.Mode == DriveValidationMode.FullFreeSpaceValidation
                ? $"ForgerEMS fills all free space with test files in {DriveValidationTargetSafety.TempFolderName}, reads them back and removes them. This can take hours. " +
                  "If the drive is fake, writing this much can damage files already on it, so copy anything you need off it first."
                : $"ForgerEMS writes temporary test files into free space in {DriveValidationTargetSafety.TempFolderName}, reads them back and removes them. Your files are not changed.") +
            $"\n\nTarget: {identity} at {volume.MountPoint}",
            "Start " + choice.Name.ToLowerInvariant());
        if (!confirmed)
        {
            return;
        }

        using var operation = Begin("Preparing", unknownProgress: false);
        var progress = new Progress<DriveValidationProgress>(update =>
        {
            Progress = Math.Clamp(update.ProgressFraction * 100, 0, 100);
            OperationText = update.Message;
        });
        try
        {
            if (!await IsStillTheListedVolumeAsync(volume, operation.Token))
            {
                return;
            }
            var result = await Task.Run(() => _validation.RunAsync(
                target,
                new DriveValidationOptions { Mode = choice.Mode },
                null,
                ((IProgress<DriveValidationProgress>)progress).Report,
                operation.Token));

            var kind = result.IsSuccessfulForUsbBuilder ? StatusKind.Good
                : result.Status == DriveValidationStatus.Cancelled ? StatusKind.Neutral
                : result.ShouldWarnUsbBuilder ? StatusKind.Problem : StatusKind.Attention;
            // The engine's measurement line goes to the log; its warnings stay with the result.
            var lines = result.Detail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var metrics = $"{result.Status} · mode=";
            foreach (var line in lines.Where(l => l.StartsWith(metrics, StringComparison.Ordinal)))
            {
                App.Log.Info(line);
            }

            var warnings = lines.Where(l => !l.StartsWith(metrics, StringComparison.Ordinal));
            Finish(DriveValidationUiCopy.StatusDisplay(result.Status),
                string.Join(" ", warnings.Prepend(result.Summary)), kind);
        }
        catch (OperationCanceledException)
        {
            Finish("Validation cancelled", "Temporary test files are removed on the next run.", StatusKind.Neutral);
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }
    }

    public void Dispose()
    {
        var active = Interlocked.Exchange(ref _operation, null);
        if (active is null)
        {
            return;
        }

        try
        {
            active.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        active.Dispose();
    }

    private CancellationTokenSource Begin(string text, bool unknownProgress)
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _operation, next);
        previous?.Dispose();
        ResultTitle = string.Empty;
        ResultDetail = string.Empty;
        Progress = 0;
        IsProgressUnknown = unknownProgress;
        OperationText = text;
        IsBusy = true;
        App.Log.Info($"{text}: {Volume?.DisplayName}");
        return next;
    }

    private void ClearOperation(CancellationTokenSource operation)
    {
        Interlocked.CompareExchange(ref _operation, null, operation);
    }

    private void Finish(string title, string detail, StatusKind kind)
    {
        ResultTitle = title;
        ResultDetail = detail;
        ResultKind = kind;
        App.Log.Add($"{title}. {detail}", kind switch
        {
            StatusKind.Good => LogSeverity.Success,
            StatusKind.Problem => LogSeverity.Error,
            StatusKind.Attention => LogSeverity.Warning,
            _ => LogSeverity.Info
        });
    }
}
