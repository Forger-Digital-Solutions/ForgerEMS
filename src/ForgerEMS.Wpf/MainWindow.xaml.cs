using System.ComponentModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Navigation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ForgerEMS.Core.Backup;
using ForgerEMS.Core.Services.DriveValidation;
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Core.Services.UpdateTrust;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;
using VentoyToolkitSetup.Wpf.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.ViewModels;

namespace VentoyToolkitSetup.Wpf;

public partial class MainWindow : Window
{
    private readonly WindowsStorageTelemetryProvider _telemetryProvider = new();

    private static string PhaseThreeDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForgerEMS", "Phase3");

    private async void ExportStorageReport(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } device })
        {
            MessageBox.Show(this, "Select a USB volume first.", "Storage Intelligence");
            return;
        }

        StorageTelemetrySnapshot snapshot;
        IReadOnlyList<StorageTelemetrySnapshot> allSnapshots;
        try
        {
            snapshot = await _telemetryProvider.CollectAsync(device);
            var history = new StorageTelemetryHistoryStore(Path.Combine(PhaseThreeDataDir, "storage-telemetry-history.json"));
            allSnapshots = history.Append(snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, $"Could not collect live telemetry: {ex.Message}", "Storage Intelligence");
            return;
        }

        var save = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"ForgerEMS-telemetry-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            Filter = "JSON report (latest)|*.json|CSV history table (all saved runs)|*.csv"
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            if (save.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                StorageTelemetryHistoryStore.ExportCsv(allSnapshots, save.FileName);
            }
            else
            {
                snapshot.ToStorageReport(device).Export(save.FileName);
            }

            MessageBox.Show(
                this,
                $"Health: {snapshot.OverallHealth}\nSMART: {snapshot.SmartStatus.SummaryText}\nNVMe: {snapshot.NvmeTelemetry.SummaryText}\nTemperature: {snapshot.TemperatureCelsius.SummaryText}\nUSB controller: {snapshot.UsbController.SummaryText}\nProviders: {string.Join(", ", snapshot.ActiveProviders)}\nSaved history entries: {allSnapshots.Count}\n\nSaved to {save.FileName}",
                "Storage Intelligence");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Choose a new writable filename. {ex.Message}", "Storage Intelligence");
        }
    }

    private async void RunPhaseThreeBenchmark(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } device })
        {
            MessageBox.Show(this, "Select a USB volume first.", "Benchmark Center");
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Run an isolated 32 MiB sequential read/write benchmark (1024 KiB blocks) on {device.RootPath} ({device.DisplayName})?\n\nExisting user files are preserved and the temporary file is removed on completion.",
            "Benchmark Center",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var config = new BenchmarkRunConfig(BenchmarkWorkload.SequentialReadWrite, BlockSizeKiB: 1024, TestSizeMiB: 32, MaxDurationSeconds: 20);
        var result = await BenchmarkSuiteEngine.RunOnUsbAsync(device, config);
        if (!result.Succeeded)
        {
            MessageBox.Show(this, $"Benchmark did not complete: {result.Summary}", "Benchmark Center");
            return;
        }

        var historyStore = new BenchmarkHistoryStore(Path.Combine(PhaseThreeDataDir, "benchmark-history.json"));
        var priorRuns = historyStore.LoadAll();
        var baselineNote = BuildBenchmarkBaselineSummary(priorRuns, result);
        var allRuns = historyStore.Append(result);
        var exportChoice = MessageBox.Show(
            this,
            $"{result.Summary}\nIntegrity: {(result.Integrity.Passed ? "PASSED" : "WARNING")}\n{baselineNote}\nSaved history runs: {allRuns.Count}\n\nExport benchmark history as CSV or JSON?",
            "Benchmark Center",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (exportChoice != MessageBoxResult.Yes) return;

        SaveBenchmarkHistoryDialog(allRuns);
    }

    private async void ImportExternalBenchmark(object sender, RoutedEventArgs args)
    {
        var open = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import fio JSON or Microsoft DiskSpd XML report",
            Filter = "fio JSON or DiskSpd XML|*.json;*.xml|fio JSON|*.json|DiskSpd XML|*.xml"
        };
        if (open.ShowDialog(this) != true || string.IsNullOrWhiteSpace(open.FileName)) return;

        if (UsbTargetSafety.IsLinkOrReparsePoint(open.FileName))
        {
            MessageBox.Show(this, "Refused to import from a symbolic link or reparse point.", "Benchmark Center", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var content = await File.ReadAllTextAsync(open.FileName);
            var label = Path.GetFileNameWithoutExtension(open.FileName);
            var idHash = StorageTelemetrySnapshot.ComputeIdentityHash(open.FileName);
            var imported = open.FileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                ? ExternalBenchmarkParser.ParseDiskSpdXml(content, label, idHash)
                : ExternalBenchmarkParser.ParseFioJson(content, label, idHash);

            var historyStore = new BenchmarkHistoryStore(Path.Combine(PhaseThreeDataDir, "benchmark-history.json"));
            var priorRuns = historyStore.LoadAll();
            var baselineNote = BuildBenchmarkBaselineSummary(priorRuns, imported);
            var allRuns = historyStore.Append(imported);

            var exportChoice = MessageBox.Show(
                this,
                $"Imported external report:\n{imported.Summary}\n{baselineNote}\nSaved history runs: {allRuns.Count}\n\nExport combined benchmark history as CSV or JSON?",
                "Benchmark Center",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (exportChoice == MessageBoxResult.Yes)
            {
                SaveBenchmarkHistoryDialog(allRuns);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not import benchmark report: {ex.Message}", "Benchmark Center", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string BuildBenchmarkBaselineSummary(IReadOnlyList<BenchmarkRunRecord> priorRuns, BenchmarkRunRecord current)
    {
        for (var i = 0; i < priorRuns.Count; i++)
        {
            var cmp = BenchmarkSuiteEngine.Compare(priorRuns[i], current);
            if (cmp.Comparable)
            {
                var wDelta = cmp.WriteThroughputDeltaPercent is double wd ? $"Write {wd:+0.0;-0.0;0.0}%" : "Write n/a";
                var rDelta = cmp.ReadThroughputDeltaPercent is double rd ? $"Read {rd:+0.0;-0.0;0.0}%" : "Read n/a";
                var lDelta = cmp.WriteP95LatencyDeltaMs is double ld ? $" · Write P95 {ld:+0.00;-0.00;0.00} ms" : string.Empty;
                return $"Baseline vs {priorRuns[i].RunId}: {wDelta} · {rDelta}{lDelta}";
            }
        }

        return "Baseline: no prior matching workload/block-size run in history yet.";
    }

    private void SaveBenchmarkHistoryDialog(IReadOnlyList<BenchmarkRunRecord> allRuns)
    {
        var save = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"ForgerEMS-benchmarks-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            Filter = "CSV report|*.csv|JSON report|*.json"
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            if (save.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                BenchmarkHistoryStore.ExportJson(allRuns, save.FileName);
            else
                BenchmarkHistoryStore.ExportCsv(allRuns, save.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Choose a new writable filename. {ex.Message}", "Benchmark Center");
        }
    }

    private async void RunPhaseThreeCapacityCheck(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } device })
        {
            MessageBox.Show(this, "Select a USB volume first.", "Capacity Validator");
            return;
        }

        var blockReason = UsbTargetSafety.GetExecutionBlockReason(device);
        if (!string.IsNullOrWhiteSpace(blockReason))
        {
            MessageBox.Show(this, blockReason, "Capacity Validator");
            return;
        }

        const long marginBytes = 128L * 1024 * 1024;
        var availableForTest = Math.Max(0, device.FreeBytes - marginBytes);
        var plannedBytes = Math.Min(64L * 1024 * 1024, availableForTest);
        if (plannedBytes < 4L * 1024 * 1024)
        {
            MessageBox.Show(this, "Not enough free space (need at least 132 MiB free including 128 MiB safety margin).", "Capacity Validator");
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Run an isolated {UsbTargetInfo.FormatBytes(plannedBytes)} F3-style LBA-tagged capacity sample on {device.RootPath} ({device.DisplayName})?\n\nExisting user files are preserved and all temporary files are removed on completion. Note: partial samples do not certify full raw capacity.",
            "Capacity Validator",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var report = await Task.Run(async () =>
            {
                using var medium = new FileSystemCapacityMedium(device.RootPath, device.TotalBytes, device.FreeBytes);
                return await CapacityValidationEngine.RunAsync(
                    medium, device.DisplayName, plannedBytes, 1024 * 1024, CapacityCoverageScope.PartialFreeSpace);
            });

            var export = MessageBox.Show(
                this,
                $"{report.Summary}\nWrite: {report.WriteMBps:0.0} MB/s · Read: {report.ReadMBps:0.0} MB/s\n\n{report.LimitationsNotice}\n\nSave JSON report?",
                "Capacity Validator",
                MessageBoxButton.YesNo,
                report.Passed ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (export != MessageBoxResult.Yes) return;

            var save = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"ForgerEMS-capacity-{DateTime.Now:yyyyMMdd-HHmmss}.json",
                Filter = "JSON report|*.json"
            };
            if (save.ShowDialog(this) == true)
            {
                CapacityValidationEngine.ExportJson(report, save.FileName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Capacity check stopped: {ex.Message}", "Capacity Validator");
        }
    }

    private async void CreateToolkitBackup(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } device })
        {
            MessageBox.Show(this, "Select a USB volume first.", "Backup & Recovery");
            return;
        }

        try
        {
            var manifestPath = Path.Combine(AppContext.BaseDirectory, "manifests", "ForgerEMS.updates.json");
            if (!File.Exists(manifestPath))
            {
                MessageBox.Show(this, "Toolkit catalog manifest was not found next to the application.", "Backup & Recovery");
                return;
            }

            var catalog = ToolkitManifest.Load(manifestPath);
            var categories = catalog.Categories.Where(c => c.DefaultIncluded || c.Required).Select(c => c.Id).ToArray();
            var center = new ToolkitBackupCenter(Path.Combine(PhaseThreeDataDir, "backups"));
            var backup = await center.CreateBackupAsync(device.RootPath, catalog, "windows-active", categories,
                includeOwnedFiles: true, preferZstdCompression: true);
            var verify = ToolkitBackupCenter.VerifyBackup(Path.Combine(center.BackupsRoot, backup.BackupId));
            MessageBox.Show(
                this,
                $"Created verified backup {backup.BackupId}.\n{verify.Summary}\nStored under {center.BackupsRoot}",
                "Backup & Recovery");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"Backup stopped: {ex.Message}", "Backup & Recovery");
        }
    }

    private async void VerifyAndRestoreToolkitBackup(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } device } vm)
        {
            MessageBox.Show(this, "Select the target USB volume to restore into first.", "Backup & Recovery");
            return;
        }

        var blockReason = UsbTargetSafety.GetExecutionBlockReason(device);
        if (!string.IsNullOrWhiteSpace(blockReason))
        {
            MessageBox.Show(this, blockReason, "Backup & Recovery");
            return;
        }

        try
        {
            var manifestPath = Path.Combine(AppContext.BaseDirectory, "manifests", "ForgerEMS.updates.json");
            if (!File.Exists(manifestPath))
            {
                MessageBox.Show(this, "Toolkit catalog manifest was not found next to the application.", "Backup & Recovery");
                return;
            }

            var center = new ToolkitBackupCenter(Path.Combine(PhaseThreeDataDir, "backups"));
            var history = center.LoadHistory();
            var latest = history.Count > 0 ? history[0] : null;
            if (latest is null)
            {
                MessageBox.Show(this, $"No backups found yet under {center.BackupsRoot}. Create a backup first.", "Backup & Recovery");
                return;
            }

            var verify = await Task.Run(() => ToolkitBackupCenter.VerifyBackup(latest.BackupDirectory));
            if (!verify.Valid)
            {
                MessageBox.Show(this, $"Latest backup {latest.BackupId} failed SHA-256 verification and cannot be restored:\n{verify.Summary}", "Backup & Recovery", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var confirm = MessageBox.Show(
                this,
                $"Verified backup {latest.BackupId} ({verify.Summary}).\n\nRestore verified ForgerEMS-owned files and categories into {device.RootPath} ({device.DisplayName})?\nUnowned user files on the USB drive are never overwritten.",
                "Backup & Recovery",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            var catalog = ToolkitManifest.Load(manifestPath);
            var restore = await Task.Run(() => ToolkitBackupCenter.RestoreToTarget(latest.BackupDirectory, device.RootPath, catalog, restoreOwnedFiles: true));
            if (restore.Succeeded && restore.RestoredCategories.Length > 0)
            {
                var restoredSet = new HashSet<string>(restore.RestoredCategories, StringComparer.OrdinalIgnoreCase);
                foreach (var option in vm.UsbBuilderProfileOptions)
                {
                    option.IsIncluded = option.IsRequired || restoredSet.Contains(option.CategoryId);
                }
            }

            MessageBox.Show(this, restore.Summary, "Backup & Recovery");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"Restore stopped: {ex.Message}", "Backup & Recovery");
        }
    }

    private async void MigrateToolkitToAnotherUsb(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { SelectedUsbTarget: { } source } vm)
        {
            MessageBox.Show(this, "Select the source USB volume first.", "Backup & Recovery");
            return;
        }

        var destinationCandidates = vm.UsbTargets
            .Where(t => !string.Equals(t.RootPath, source.RootPath, StringComparison.OrdinalIgnoreCase) &&
                        string.IsNullOrWhiteSpace(UsbTargetSafety.GetExecutionBlockReason(t)))
            .ToList();
        if (destinationCandidates.Count == 0)
        {
            MessageBox.Show(
                this,
                "No second eligible non-system USB drive is connected. Connect the destination USB drive, click Refresh USB Targets, and try again.",
                "Backup & Recovery");
            return;
        }

        var destination = destinationCandidates[0];
        if (destinationCandidates.Count > 1)
        {
            MessageBox.Show(
                this,
                $"Multiple candidate destination USB drives detected ({string.Join(", ", destinationCandidates.Select(d => d.RootPath))}). For device safety, keep only the source and single intended destination USB connected before migrating.",
                "Backup & Recovery",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Migrate ForgerEMS toolkit configuration and verified owned files:\n\nFrom: {source.RootPath} ({source.DisplayName})\nTo:   {destination.RootPath} ({destination.DisplayName})\n\nPrivate user files on the destination drive are preserved and never overwritten. Proceed?",
            "Backup & Recovery",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var manifestPath = Path.Combine(AppContext.BaseDirectory, "manifests", "ForgerEMS.updates.json");
            if (!File.Exists(manifestPath))
            {
                MessageBox.Show(this, "Toolkit catalog manifest was not found next to the application.", "Backup & Recovery");
                return;
            }

            var catalog = ToolkitManifest.Load(manifestPath);
            var categories = vm.UsbBuilderProfileOptions.Where(o => o.IsIncluded).Select(o => o.CategoryId).ToArray();
            var center = new ToolkitBackupCenter(Path.Combine(PhaseThreeDataDir, "backups"));
            var result = await center.MigrateToolkitAsync(source.RootPath, destination.RootPath, catalog, "windows-active", categories, preferZstd: true);
            MessageBox.Show(this, result.Summary, "Backup & Recovery");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"Migration stopped: {ex.Message}", "Backup & Recovery");
        }
    }

    private void OpenExperimentalImageInspector(object sender, RoutedEventArgs args)
    {
        var dialog = new ImageInspectorWindow { Owner = this };
        dialog.ShowDialog();
    }

    private void InitializePhaseThreeControls()
    {
        if (CuratedProfileSelector is not null)
        {
            CuratedProfileSelector.ItemsSource = CuratedToolkitProfiles.All;
            CuratedProfileSelector.SelectedIndex = 0;
            UpdateCuratedProfilePlanText();
        }

        if (UpdateTrustStatusText is not null)
        {
            UpdateTrustStatusText.Text = ProductionUpdateTrustEngine.DescribeRuntimeTrustPolicy(isWindows: true);
        }
    }

    private void OnCuratedProfileSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        UpdateCuratedProfilePlanText();
    }

    private void UpdateCuratedProfilePlanText()
    {
        if (CuratedProfilePlanText is null || CuratedProfileSelector?.SelectedItem is not CuratedToolkitProfile profile)
            return;

        try
        {
            var manifestPath = Path.Combine(AppContext.BaseDirectory, "manifests", "ForgerEMS.updates.json");
            if (!File.Exists(manifestPath))
            {
                CuratedProfilePlanText.Text = profile.Description;
                return;
            }

            var manifest = ToolkitManifest.Load(manifestPath);
            var items = CuratedToolkitProfiles.ResolveItems(manifest, profile);
            var target = (DataContext as MainViewModel)?.SelectedUsbTarget;
            var plan = ToolkitComponentManager.CalculateStoragePlan(items, target?.RootPath, target?.FreeBytes);
            var fit = plan.AvailableFreeBytes is null
                ? "Select a USB target for free-space fit check."
                : plan.FitsWithMargin
                    ? $"Fits with {UsbTargetInfo.FormatBytes(plan.SafetyMarginBytes)} safety margin."
                    : $"Exceeds available free space ({UsbTargetInfo.FormatBytes(plan.AvailableFreeBytes.Value)}).";
            CuratedProfilePlanText.Text =
                $"{profile.Description} — {plan.SelectedItemCount} items ({plan.ManagedDownloadCount} downloads, est. {UsbTargetInfo.FormatBytes(plan.AdditionalNeededBytes)} additional). {fit}";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            CuratedProfilePlanText.Text = profile.Description;
        }
    }

    private void ApplyCuratedToolkitProfile(object sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel vm || CuratedProfileSelector?.SelectedItem is not CuratedToolkitProfile profile)
            return;

        var targetCategories = new HashSet<string>(profile.CategoryIds, StringComparer.OrdinalIgnoreCase);
        foreach (var option in vm.UsbBuilderProfileOptions)
        {
            option.IsIncluded = option.IsRequired || targetCategories.Contains(option.CategoryId);
        }

        UpdateCuratedProfilePlanText();
    }

    private bool _initialized;
    private bool _viewModelInitialized;
    private bool _logScrollPending;
    private MainViewModel? _currentViewModel;
    private readonly DispatcherTimer _logScrollTimer;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        CenterWindowForLaunch();
        DataContext = viewModel;
        InitializePhaseThreeControls();

        _logScrollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        _logScrollTimer.Tick += OnLogScrollTimerTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
        PreviewKeyDown += OnMainWindowPreviewKeyDown;
        DataContextChanged += OnDataContextChanged;
        AttachToViewModel(viewModel);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        CenterWindowForLaunch();
    }

    private void OnMainWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (FullLogsOverlay.Visibility == Visibility.Visible)
            {
                OnCloseFullLogsClick(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (BetaWelcomeOverlay.Visibility == Visibility.Visible && DataContext is MainViewModel vmEsc)
            {
                vmEsc.DismissBetaWelcome();
                e.Handled = true;
                return;
            }
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.L)
            {
                if (FullLogsOverlay.Visibility == Visibility.Visible)
                {
                    OnCloseFullLogsClick(this, new RoutedEventArgs());
                }
                else
                {
                    OnShowFullLogsClick(this, new RoutedEventArgs());
                }

                e.Handled = true;
                return;
            }

            var tabIndex = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                Key.D6 or Key.NumPad6 => 5,
                _ => -1
            };
            if (tabIndex >= 0 && tabIndex < MainTabControl.Items.Count && DataContext is MainViewModel { MainToolsEnabled: true })
            {
                MainTabControl.SelectedIndex = tabIndex;
                UpdateSidebarSelection();
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None &&
            DataContext is MainViewModel { MainToolsEnabled: true, IsIdle: true } vmRefresh &&
            vmRefresh.RefreshUsbTargetsCommand.CanExecute(null))
        {
            vmRefresh.RefreshUsbTargetsCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void CenterWindowForLaunch()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        const double margin = 24;

        var workArea = SystemParameters.WorkArea;
        var maxWidth = Math.Max(720, workArea.Width - margin);
        var maxHeight = Math.Max(520, workArea.Height - margin);

        MinWidth = Math.Min(MinWidth, maxWidth);
        MinHeight = Math.Min(MinHeight, maxHeight);

        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);

        Left = workArea.Left + ((workArea.Width - Width) / 2);
        Top = workArea.Top + ((workArea.Height - Height) / 2);

        if (Left + Width > workArea.Right)
        {
            Left = Math.Max(workArea.Left, workArea.Right - Width);
        }

        if (Top + Height > workArea.Bottom)
        {
            Top = Math.Max(workArea.Top, workArea.Bottom - Height);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.PostConsentInitializeAsync = () => InitializeViewModelAfterConsentAsync(viewModel);
            if (viewModel.MainToolsEnabled)
            {
                await InitializeViewModelAfterConsentAsync(viewModel);
            }
        }

        UpdateSidebarSelection();
    }

    private async Task InitializeViewModelAfterConsentAsync(MainViewModel viewModel)
    {
        if (_viewModelInitialized)
        {
            return;
        }

        _viewModelInitialized = true;
        try
        {
            // Install the WM_DEVICECHANGE hook before initialization so the
            // debounced refresh path is ready as soon as the first device
            // arrival/removal arrives. This is required for the "no USB at
            // launch + later plug-in" flow: the hook will refresh the target
            // list automatically once Windows broadcasts the volume mount.
            viewModel.AttachUsbDeviceChangeNotifier(this);
            await viewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            StartupDiagnosticLog.AppendException("MainWindow.OnLoaded.Initialize", exception);
        }

        UpdateSidebarSelection();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachFromViewModel(_currentViewModel);
        AttachToViewModel(e.NewValue as MainViewModel);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DetachFromViewModel(_currentViewModel);
        _currentViewModel?.Dispose();
    }

    private void AttachToViewModel(MainViewModel? viewModel)
    {
        _currentViewModel = viewModel;
        if (_currentViewModel is not null)
        {
            _currentViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _currentViewModel.MainTabNavigationAction = NavigateMainTab;
            _currentViewModel.WelcomeCenterInfoAction = ShowWelcomeCenterInfoWindow;
        }
    }

    private void DetachFromViewModel(MainViewModel? viewModel)
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.MainTabNavigationAction = null;
            viewModel.WelcomeCenterInfoAction = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if ((e.PropertyName == nameof(MainViewModel.AutoScrollLogs) ||
             e.PropertyName == nameof(MainViewModel.LogsText)) &&
            _currentViewModel?.AutoScrollLogs == true)
        {
            QueueLogScroll();
        }

    }

    private void NavigateMainTab(string key)
    {
        if (MainTabControl == null || string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        foreach (var item in MainTabControl.Items)
        {
            if (item is TabItem { Header: string h } && h.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                MainTabControl.SelectedItem = item;
                UpdateSidebarSelection();
                return;
            }
        }
    }

    private void QueueLogScroll()
    {
        _logScrollPending = true;
        if (!_logScrollTimer.IsEnabled)
        {
            _logScrollTimer.Start();
        }
    }

    private void OnLogScrollTimerTick(object? sender, EventArgs e)
    {
        if (_currentViewModel?.AutoScrollLogs != true || string.IsNullOrEmpty(LogTextBox.Text))
        {
            _logScrollPending = false;
            _logScrollTimer.Stop();
            return;
        }

        var lastVisibleLine = LogTextBox.GetLastVisibleLineIndex();
        var lastLine = LogTextBox.LineCount - 1;
        if (lastLine <= 0 || lastVisibleLine >= lastLine - 1)
        {
            if (_logScrollPending)
            {
                LogTextBox.ScrollToEnd();
                _logScrollPending = false;
                return;
            }

            _logScrollTimer.Stop();
            return;
        }

        var nextLine = Math.Min(lastLine, lastVisibleLine + 4);
        LogTextBox.ScrollToLine(nextLine);
        _logScrollPending = lastVisibleLine < lastLine - 1;
    }

    private void OnMainContentPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsFromTextBox(e.OriginalSource as DependencyObject))
        {
            return;
        }

        e.Handled = true;
        var offsetDelta = -e.Delta * 0.32;
        MainContentScrollViewer.ScrollToVerticalOffset(MainContentScrollViewer.VerticalOffset + offsetDelta);
    }


    private static void ShowWelcomeCenterInfoWindow(string title, string body, string? actionText, Action? action)
    {
        ScrollableInfoWindow.ShowModeless(null, title, body, actionText, action);
    }

    // Opens the Dr. Forge Advanced Sensors roadmap copy. Intentionally not wired
    // to a download: the Toolkit Manager surface now accepts a packaged CLI path
    // and keeps the separate download/install flow out of the app until it is
    // backed by a real release channel.
    private void OnLearnAboutDrForgeClick(object sender, RoutedEventArgs e)
    {
        ScrollableInfoWindow.ShowModeless(
            this,
            "Dr. Forge Advanced Sensors — Roadmap",
            VentoyToolkitSetup.Wpf.Infrastructure.InfoDocumentTexts.BuildDrForgeRoadmap(),
            actionText: null,
            action: null);
    }

    private void OnSidebarNavigateClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button &&
            button.Tag is string tag &&
            int.TryParse(tag, out var selectedIndex) &&
            selectedIndex >= 0 &&
            selectedIndex < MainTabControl.Items.Count)
        {
            MainTabControl.SelectedIndex = selectedIndex;
            UpdateSidebarSelection();
            Dispatcher.BeginInvoke(UpdateSidebarSelection, DispatcherPriority.Background);

            // A mouse click should not leave the keyboard focus ring on the rail;
            // keyboard users keep their place.
            if (InputManager.Current.MostRecentInputDevice is MouseDevice)
            {
                MainContentScrollViewer.Focus();
            }
        }
    }

    private void OnMainTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, MainTabControl))
        {
            UpdateSidebarSelection();
            Dispatcher.BeginInvoke(UpdateSidebarSelection, DispatcherPriority.Background);
        }
    }

    /// <summary>One line under the page title, in MainTabControl order.</summary>
    private static readonly string[] PageSummaries =
    {
        "What is connected and what needs attention.",
        "Choose a removable drive, pick what it should carry, then build or update it.",
        "Connected USB devices, port mapping, speed checks and drive validation.",
        "Health of the toolkit on the selected drive, with reports and Dr. Forge intake.",
        "Official vendor pages for drivers and firmware. Nothing is installed automatically.",
        "Updates, preferences and legal documents."
    };

    private void UpdateSidebarSelection()
    {
        if (NavUsbButton is null)
        {
            return;
        }

        // Order must match the MainTabControl TabItem order (and the sidebar
        // button Tag indices). System Intelligence and Diagnostics were removed
        // when those surfaces moved to Dr. Forge; the duplicate Live Logs tab and
        // its NavLiveLogsButton were removed in favor of the activity drawer.
        var navButtons = new[]
        {
            NavOverviewButton,
            NavUsbButton,
            NavPortUsbIntelligenceButton,
            NavToolkitButton,
            NavDriverHubButton,
            NavSettingsButton
        };

        for (var index = 0; index < navButtons.Length; index++)
        {
            if (index == MainTabControl.SelectedIndex)
            {
                navButtons[index].SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                navButtons[index].SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
                navButtons[index].FontWeight = FontWeights.SemiBold;
            }
            else
            {
                navButtons[index].ClearValue(BackgroundProperty);
                navButtons[index].ClearValue(ForegroundProperty);
                navButtons[index].ClearValue(FontWeightProperty);
            }
        }

        if (MainTabControl.SelectedIndex >= 0 && MainTabControl.SelectedIndex < PageSummaries.Length)
        {
            PageSummaryText.Text = PageSummaries[MainTabControl.SelectedIndex];
        }
    }

    private void OnShowFullLogsClick(object sender, RoutedEventArgs e)
    {
        // Tell the VM first: the joined full-log text is rebuilt lazily and is
        // intentionally stale while the overlay is hidden (perf: no O(all lines)
        // string join per live-log flush when nothing displays it).
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.IsFullLogsOverlayVisible = true;
        }

        FullLogsOverlay.Visibility = Visibility.Visible;
        LogTextBox.ScrollToEnd();
    }

    private void OnCloseFullLogsClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.IsFullLogsOverlayVisible = false;
        }

        FullLogsOverlay.Visibility = Visibility.Collapsed;
    }

    private void OnUsbBuilderProfileCardMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsFromInteractiveControl(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: UsbBuilderProfileOption option } &&
            DataContext is MainViewModel viewModel &&
            viewModel.CustomizeUsbBuilderCategoryCommand.CanExecute(option))
        {
            e.Handled = true;
            viewModel.CustomizeUsbBuilderCategoryCommand.Execute(option);
        }
    }

    private void OnStartUsbBuilderFromBetaWelcomeClick(object sender, RoutedEventArgs e)
    {
        NavigateMainTab("USB Builder");
        UpdateSidebarSelection();
    }

    private void OnRunUsbBenchmarkFromWelcomeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        NavigateMainTab("Port / USB Intelligence");
        if (viewModel.SelectedUsbTarget is null)
        {
            ShowWelcomeCenterInfoWindow(
                "Run USB Benchmark",
                "No removable USB target is selected. Insert a USB drive, pick it in USB Builder, then return here or use Run USB Benchmark from Port / USB Intelligence.",
                null,
                null);
            return;
        }

        if (viewModel.RunUsbIntelligenceBenchmarkCommand.CanExecute(null))
        {
            viewModel.RunUsbIntelligenceBenchmarkCommand.Execute(null);
            ShowWelcomeCenterInfoWindow(
                "Run USB Benchmark",
                "USB benchmark started. The Port / USB Intelligence tab is open behind the Welcome Center, and the Welcome Center will stay available until you close it.",
                null,
                null);
            return;
        }

        ShowWelcomeCenterInfoWindow(
            "Run USB Benchmark",
            "USB benchmark is not available for the current target. It may be busy, unsafe to test, not removable, already running, or still settling after insertion.",
            null,
            null);
    }

    private void OnOpenLogsFromBetaWelcomeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && viewModel.OpenLogsFolderCommand.CanExecute(null))
        {
            viewModel.OpenLogsFolderCommand.Execute(null);
            ShowWelcomeCenterInfoWindow(
                "Open Logs Folder",
                "ForgerEMS asked Windows to open the logs folder. If File Explorer does not appear, use Create Support Bundle on the Toolkit Manager tab to copy a safe support summary without sharing API keys, passwords, private paths, or raw logs.",
                null,
                null);
            return;
        }

        ShowWelcomeCenterInfoWindow(
            "Open Logs Folder",
            "The logs folder is not available yet. Start ForgerEMS initialization or run a diagnostic action, then try again.",
            null,
            null);
    }

    private void OnDismissBetaWelcomeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.DismissBetaWelcome();
        }
    }

    private void SupportMailto_OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static bool IsFromTextBox(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextBox)
            {
                return true;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private static bool IsFromInteractiveControl(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or TextBox or ComboBox or Selector)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }
}
