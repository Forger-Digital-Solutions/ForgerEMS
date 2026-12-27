using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using ForgerEMS.Core.ImageInspection;

namespace VentoyToolkitSetup.Wpf;

/// <summary>
/// Isolated experimental read-only ISO/IMG inspector dialog for Windows.
/// Opens regular .iso/.img files strictly read-only; never writes disks, mounts filesystems, or extracts archives.
/// </summary>
public partial class ImageInspectorWindow : Window
{
    private ImageInspectionReport? _lastResult;

    public ImageInspectorWindow()
    {
        InitializeComponent();
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var open = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select ISO or IMG file for strictly read-only inspection",
            Filter = "Disk & optical images (*.iso;*.img)|*.iso;*.img"
        };
        if (open.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(open.FileName))
        {
            ImagePathBox.Text = open.FileName;
        }
    }

    private async void OnInspectClick(object sender, RoutedEventArgs e)
    {
        var path = (ImagePathBox.Text ?? string.Empty).Trim();
        var expectedSha = (ExpectedShaBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText.Text = "Select an .iso or .img file first.";
            return;
        }

        InspectButton.IsEnabled = false;
        ExportButton.IsEnabled = false;
        StatusText.Text = "Inspecting image strictly read-only (hashing + parsing partition/ISO descriptors)…";
        try
        {
            var shaArg = string.IsNullOrWhiteSpace(expectedSha) ? null : expectedSha;
            var result = await Task.Run(() => ImageInspectorService.Inspect(path, shaArg));
            ApplyInspectionResult(result, shaArg is not null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _lastResult = null;
            SummaryList.Items.Clear();
            WarningsList.Items.Clear();
            StatusText.Text = $"Inspection refused: {ex.Message}";
        }
        finally
        {
            InspectButton.IsEnabled = true;
            ExportButton.IsEnabled = _lastResult is not null;
        }
    }

    internal ImageInspectionReport InspectSynchronouslyForTest(string path, string? expectedSha256 = null)
    {
        ImagePathBox.Text = path;
        ExpectedShaBox.Text = expectedSha256 ?? string.Empty;
        var result = ImageInspectorService.Inspect(path, expectedSha256);
        ApplyInspectionResult(result, !string.IsNullOrWhiteSpace(expectedSha256));
        return result;
    }

    private void ApplyInspectionResult(ImageInspectionReport result, bool shaChecked)
    {
        _lastResult = result;
        SummaryList.Items.Clear();
        WarningsList.Items.Clear();

        var rows = new List<string>
        {
            $"File: {result.FileName} ({result.SizeBytes:N0} bytes)",
            $"SHA-256: {result.Sha256}",
            $"Digest match: {(!shaChecked ? "Not checked" : result.MatchedExpectedSha256 ? "MATCHED" : "MISMATCH")}",
            $"MBR: {(result.HasMbrSignature ? $"Present ({result.MbrPartitions.Count} partition entries{(result.MbrHasOverlap ? ", OVERLAP WARNING" : string.Empty)})" : "Not present")}",
            $"GPT: {(result.Gpt.Present ? $"Present · CRC32 {(result.Gpt.HeaderCrcValid && result.Gpt.EntriesCrcValid ? "VALID" : "INVALID")} · {result.Gpt.ActivePartitions.Count} active entries" : "Not present")}",
            $"ISO 9660: {(result.Iso.Present ? $"Present · Volume '{result.Iso.VolumeId}' · El Torito {(result.Iso.ElToritoBootable ? "YES" : "NO")}" : "Not present")}",
            $"Filesystem signatures: {(result.FilesystemSignatures.Count > 0 ? string.Join(", ", result.FilesystemSignatures) : "None detected at standard offsets")}"
        };
        foreach (var row in rows)
        {
            SummaryList.Items.Add(row);
        }

        if (result.Warnings.Count == 0)
        {
            WarningsList.Items.Add("No structural warnings detected.");
        }
        else
        {
            foreach (var warning in result.Warnings)
            {
                WarningsList.Items.Add(warning);
            }
        }

        ExportButton.IsEnabled = true;
        StatusText.Text = result.Warnings.Count == 0
            ? $"Read-only inspection passed with 0 warnings for {result.FileName}."
            : $"Read-only inspection completed with {result.Warnings.Count} structural warning(s) for {result.FileName}.";
    }

    private void OnExportJsonClick(object sender, RoutedEventArgs e)
    {
        if (_lastResult is null) return;
        var save = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"ForgerEMS-image-inspect-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            Filter = "JSON report|*.json"
        };
        if (save.ShowDialog(this) != true || string.IsNullOrWhiteSpace(save.FileName)) return;

        try
        {
            ImageInspectorService.ExportJson(_lastResult, save.FileName);
            StatusText.Text = $"Exported read-only inspection report to {save.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Choose a new writable filename. {ex.Message}", "Image Lab (Experimental)");
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
