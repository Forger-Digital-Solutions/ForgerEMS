using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.DriveValidation;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

public sealed record CapacityDepthOption(string Label, long MaxTestBytes, CapacityCoverageScope Scope, string Description);

public sealed record CapacityRegionRow(string RegionLabel, string OffsetText, string StatusText, StatusKind Kind, string Detail);

public sealed class CapacityValidatorPage : PageViewModel, IDisposable
{
    private CancellationTokenSource? _cts;
    private AdvancedCapacityValidationReport? _report;
    private CapacityDepthOption _selectedDepth;
    private bool _isBusy;
    private double _progressPercent;
    private string _statusMessage = "Select a mounted USB drive to run F3-style LBA-tagged counterfeit and corruption detection.";

    public CapacityValidatorPage(AppContextViewModel app)
        : base(app, "Capacity Validator", "Detect address aliasing, fake reported capacity, and silent media corruption.", "IconShield")
    {
        DepthOptions =
        [
            new("Quick sample (16 MiB)", 16L * 1024 * 1024, CapacityCoverageScope.PartialFreeSpace, "Fast sanity check; does NOT certify full capacity."),
            new("Sampled check (64 MiB)", 64L * 1024 * 1024, CapacityCoverageScope.PartialFreeSpace, "Tests 64 MiB of free space; partial coverage only."),
            new("Extended check (256 MiB)", 256L * 1024 * 1024, CapacityCoverageScope.PartialFreeSpace, "Broader free-space test; partial coverage only."),
            new("Full free space", long.MaxValue, CapacityCoverageScope.FullFreeSpace, "Tests all available free space (minus 128 MiB margin). Reveals counterfeit wraparound across free space.")
        ];
        _selectedDepth = DepthOptions[0];

        RunCommand = new AsyncCommand(RunValidationAsync, app.Report, () => !IsBusy && App.SelectedVolume is { IsMounted: true, IsReadOnly: false });
        CancelCommand = new Command(() => _cts?.Cancel(), () => IsBusy);
        ExportCommand = new AsyncCommand(ExportReportAsync, app.Report, () => !IsBusy && _report is not null);

        app.SelectionChanged += (_, _) => OnTargetChanged();
        app.VolumesChanged += (_, _) => OnTargetChanged();
    }

    public CapacityDepthOption[] DepthOptions { get; }
    public ObservableCollection<CapacityRegionRow> Regions { get; } = new();
    public ObservableCollection<string> Errors { get; } = new();

    public AsyncCommand RunCommand { get; }
    public Command CancelCommand { get; }
    public AsyncCommand ExportCommand { get; }

    public CapacityDepthOption SelectedDepth
    {
        get => _selectedDepth;
        set => SetProperty(ref _selectedDepth, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RunCommand.Refresh();
                CancelCommand.Refresh();
                ExportCommand.Refresh();
            }
        }
    }

    public double ProgressPercent { get => _progressPercent; private set => SetProperty(ref _progressPercent, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public string TargetLabel => App.SelectedVolume is { } v
        ? $"{v.DisplayName} ({v.MountPoint ?? "unmounted"})"
        : "No USB drive selected. Connect a drive and select it on USB drives.";

    public string AdvertisedText => _report is not null
        ? UsbTargetInfo.FormatBytes(_report.AdvertisedCapacityBytes)
        : (App.SelectedVolume is { } v ? UsbTargetInfo.FormatBytes(v.SizeBytes) : "—");

    public string AvailableText => _report is not null
        ? UsbTargetInfo.FormatBytes(_report.AvailableCapacityBytes)
        : (App.SelectedVolume is { IsMounted: true } v ? UsbTargetInfo.FormatBytes(v.FreeBytes) : "—");

    public string TestedText => _report is not null ? UsbTargetInfo.FormatBytes(_report.TestedCapacityBytes) : "Not tested";
    public string VerifiedText => _report is not null ? UsbTargetInfo.FormatBytes(_report.VerifiedCapacityBytes) : "Not tested";

    public string VerdictText => _report is null
        ? "Not tested"
        : _report.Passed ? "PASSED (tested range verified)" : $"FAILED — {_report.PrimaryFailure}";

    public StatusKind VerdictKind => _report is null
        ? StatusKind.Neutral
        : _report.Passed ? StatusKind.Good : StatusKind.Problem;

    public string LimitationsText => _report?.LimitationsNotice
        ?? "File-level capacity validation tests available free space only. Partial tests cannot certify full-device capacity. Back up files before testing suspected counterfeit media.";

    private void OnTargetChanged()
    {
        OnPropertyChanged(nameof(TargetLabel));
        OnPropertyChanged(nameof(AdvertisedText));
        OnPropertyChanged(nameof(AvailableText));
        RunCommand.Refresh();
    }

    private async Task RunValidationAsync()
    {
        var volume = App.SelectedVolume;
        if (volume is not { IsMounted: true, IsReadOnly: false }) return;

        var margin = 128L * 1024 * 1024;
        var testable = Math.Max(0, volume.FreeBytes - margin);
        var planned = Math.Min(SelectedDepth.MaxTestBytes, testable);
        if (planned < 4L * 1024 * 1024)
        {
            StatusMessage = "Not enough free space (need at least 132 MiB free including 128 MiB safety margin).";
            return;
        }

        if (!await App.ConfirmAsync(
            "Run capacity validation?",
            $"Write and verify {UsbTargetInfo.FormatBytes(planned)} of LBA-tagged temporary files on {volume.DisplayName} ({volume.MountPoint})?\n\n{SelectedDepth.Description}\nExisting files are left untouched and temporary files are removed afterward.",
            "Start validation"))
        {
            return;
        }

        var scan = await App.Services.Drives.ScanAsync();
        var resolvedVolume = scan.ResolveForWrite(volume);
        if (resolvedVolume is not { IsMounted: true, IsReadOnly: false })
        {
            StatusMessage = "Selected USB drive changed before validation started. Refresh drives and re-select.";
            return;
        }

        var resolvedTestable = Math.Max(0, resolvedVolume.FreeBytes - margin);
        planned = Math.Min(SelectedDepth.MaxTestBytes, resolvedTestable);
        if (planned < 4L * 1024 * 1024)
        {
            StatusMessage = "Not enough free space after re-checking drive (need at least 132 MiB free including 128 MiB safety margin).";
            return;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        ProgressPercent = 0;
        Regions.Clear();
        Errors.Clear();

        try
        {
            var chunkSize = planned >= 64L * 1024 * 1024 ? 4 * 1024 * 1024 : 1 * 1024 * 1024;
            var progress = new Progress<CapacityValidationProgressUpdate>(u =>
            {
                ProgressPercent = Math.Round(u.FractionComplete * 100.0, 1);
                StatusMessage = $"{u.Phase} ({UsbTargetInfo.FormatBytes(u.BytesVerified)} verified)";
            });

            var report = await Task.Run(async () =>
            {
                using var medium = new FileSystemCapacityMedium(resolvedVolume.MountPoint!, resolvedVolume.SizeBytes, resolvedVolume.FreeBytes);
                return await CapacityValidationEngine.RunAsync(
                    medium, resolvedVolume.DisplayName, planned, chunkSize, SelectedDepth.Scope, progress, _cts.Token);
            });

            _report = report;
            ProgressPercent = 100;
            StatusMessage = report.Summary;
            foreach (var reg in report.Regions.Take(128))
            {
                Regions.Add(new CapacityRegionRow(
                    $"Chunk {reg.Index + 1}",
                    UsbTargetInfo.FormatBytes(reg.OffsetBytes),
                    reg.Verified ? "Verified" : reg.FailureKind.ToString(),
                    reg.Verified ? StatusKind.Good : StatusKind.Problem,
                    reg.Detail));
            }

            foreach (var err in report.DetectedErrors) Errors.Add(err);

            OnPropertyChanged(nameof(AdvertisedText));
            OnPropertyChanged(nameof(AvailableText));
            OnPropertyChanged(nameof(TestedText));
            OnPropertyChanged(nameof(VerifiedText));
            OnPropertyChanged(nameof(VerdictText));
            OnPropertyChanged(nameof(VerdictKind));
            OnPropertyChanged(nameof(LimitationsText));
            ExportCommand.Refresh();
            App.Log.Info($"Capacity validation ({report.CoverageScope}): {report.Summary}");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Capacity validation cancelled. Temporary files were cleaned up.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportReportAsync()
    {
        if (_report is null) return;
        var path = Path.Combine(App.Services.Paths.DataDirectory, $"capacity-validation-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.json");
        await Task.Run(() => CapacityValidationEngine.ExportJson(_report, path));
        StatusMessage = $"Saved capacity validation report to {path}";
        App.Log.Success(StatusMessage);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
