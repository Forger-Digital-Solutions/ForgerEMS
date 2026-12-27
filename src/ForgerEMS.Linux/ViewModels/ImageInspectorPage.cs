using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ForgerEMS.Core.ImageInspection;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

public sealed record ImageFieldRow(string Label, string Value, StatusKind Kind);

public sealed class ImageInspectorPage : PageViewModel
{
    private string _selectedImagePath = string.Empty;
    private string _expectedSha256 = string.Empty;
    private bool _isBusy;
    private string _statusMessage = "EXPERIMENTAL READ-ONLY LAB: Choose a regular .iso or .img file to inspect partition tables, ISO descriptors, filesystem signatures, and SHA-256 without mounting or writing.";
    private ImageInspectionReport? _report;

    public ImageInspectorPage(AppContextViewModel app)
        : base(app, "Image Lab (Exp.)", "Experimental strictly read-only ISO/IMG inspector (zero raw writes, zero mount/extract).", "IconShield")
    {
        PickImageCommand = new AsyncCommand(PickImageAsync, app.Report, () => !IsBusy);
        InspectCommand = new AsyncCommand(InspectAsync, app.Report, () => !IsBusy && !string.IsNullOrWhiteSpace(SelectedImagePath));
        ExportJsonCommand = new AsyncCommand(ExportJsonAsync, app.Report, () => !IsBusy && _report is not null);
    }

    public ObservableCollection<ImageFieldRow> SummaryRows { get; } = new();
    public ObservableCollection<string> Warnings { get; } = new();

    public AsyncCommand PickImageCommand { get; }
    public AsyncCommand InspectCommand { get; }
    public AsyncCommand ExportJsonCommand { get; }

    public string SelectedImagePath
    {
        get => _selectedImagePath;
        set
        {
            if (SetProperty(ref _selectedImagePath, value ?? string.Empty))
            {
                InspectCommand.Refresh();
            }
        }
    }

    public string ExpectedSha256
    {
        get => _expectedSha256;
        set => SetProperty(ref _expectedSha256, value ?? string.Empty);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                PickImageCommand.Refresh();
                InspectCommand.Refresh();
                ExportJsonCommand.Refresh();
            }
        }
    }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    private async Task PickImageAsync()
    {
        if (App.Dialogs is null) return;
        var chosen = await App.Dialogs.PickFileAsync("Choose an ISO or IMG file to inspect (read-only)", App.Services.Paths.DataDirectory, ["*.iso", "*.img"]);
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            SelectedImagePath = chosen;
            await InspectAsync();
        }
    }

    public async Task InspectAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedImagePath)) return;
        IsBusy = true;
        StatusMessage = $"Inspecting {Path.GetFileName(SelectedImagePath)} (read-only)…";
        SummaryRows.Clear();
        Warnings.Clear();

        try
        {
            var path = SelectedImagePath;
            var expected = string.IsNullOrWhiteSpace(ExpectedSha256) ? null : ExpectedSha256.Trim();
            var report = await Task.Run(() => ImageInspectorService.Inspect(path, expected));
            _report = report;

            SummaryRows.Add(new("File", $"{report.FileName} ({UsbTargetInfo.FormatBytes(report.SizeBytes)})", StatusKind.Good));
            SummaryRows.Add(new("SHA-256", report.Sha256, report.MatchedExpectedSha256 ? StatusKind.Good : StatusKind.Neutral));
            SummaryRows.Add(new("MBR", report.HasMbrSignature
                ? $"Present · {report.MbrPartitions.Count} partition(s){(report.MbrHasOverlap ? " · OVERLAP" : string.Empty)}"
                : "Not present", report.MbrHasOverlap ? StatusKind.Problem : StatusKind.Neutral));
            SummaryRows.Add(new("GPT", report.Gpt.Present
                ? $"Present · Header CRC {(report.Gpt.HeaderCrcValid ? "OK" : "INVALID")} · Entries CRC {(report.Gpt.EntriesCrcValid ? "OK" : "INVALID")} · {report.Gpt.ActivePartitions.Count} partition(s)"
                : "Not present", report.Gpt.Present && (!report.Gpt.HeaderCrcValid || !report.Gpt.EntriesCrcValid || report.Gpt.HasOverlap) ? StatusKind.Problem : StatusKind.Good));
            SummaryRows.Add(new("ISO 9660", report.Iso.Present
                ? $"Volume '{report.Iso.VolumeId}' · El Torito {(report.Iso.ElToritoBootable ? "bootable" : "not detected")} · Bounds {(report.Iso.VolumeSpaceFits ? "OK" : "TRUNCATED")}"
                : "Not present", report.Iso.Present && !report.Iso.VolumeSpaceFits ? StatusKind.Problem : StatusKind.Good));
            SummaryRows.Add(new("Filesystems", report.FilesystemSignatures.Count > 0
                ? string.Join(", ", report.FilesystemSignatures)
                : "None detected in header/first-partition probes", StatusKind.Neutral));

            foreach (var w in report.Warnings) Warnings.Add(w);
            StatusMessage = report.Warnings.Count == 0
                ? $"Read-only inspection passed for {report.FileName} with zero structural warnings."
                : $"Inspection completed with {report.Warnings.Count} structural warning(s).";
            App.Log.Info($"Image Lab inspected {report.FileName} ({report.Sha256[..12]}…).");
            ExportJsonCommand.Refresh();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _report = null;
            StatusMessage = $"Inspection refused: {ex.Message}";
            App.Log.Warning(StatusMessage);
            ExportJsonCommand.Refresh();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportJsonAsync()
    {
        if (_report is null) return;
        var outPath = Path.Combine(App.Services.Paths.DataDirectory, $"image-inspect-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.json");
        await Task.Run(() => ImageInspectorService.ExportJson(_report, outPath));
        StatusMessage = $"Exported read-only image report to {outPath}";
        App.Log.Success(StatusMessage);
    }
}
