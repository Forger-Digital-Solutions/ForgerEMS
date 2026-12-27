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
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;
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
        try
        {
            snapshot = await _telemetryProvider.CollectAsync(device);
            var history = new StorageTelemetryHistoryStore(Path.Combine(PhaseThreeDataDir, "storage-telemetry-history.json"));
            history.Append(snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, $"Could not collect live telemetry: {ex.Message}", "Storage Intelligence");
            return;
        }

        var save = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"ForgerEMS-telemetry-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            Filter = "JSON report|*.json|CSV table|*.csv"
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            if (save.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                StorageTelemetryHistoryStore.ExportCsv([snapshot], save.FileName);
            }
            else
            {
                snapshot.ToStorageReport(device).Export(save.FileName);
            }

            MessageBox.Show(
                this,
                $"Health: {snapshot.OverallHealth}\nSMART: {snapshot.SmartStatus.SummaryText}\nTemperature: {snapshot.TemperatureCelsius.SummaryText}\nProviders: {string.Join(", ", snapshot.ActiveProviders)}\n\nSaved to {save.FileName}",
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
        var allRuns = historyStore.Append(result);
        var exportChoice = MessageBox.Show(
            this,
            $"{result.Summary}\nIntegrity: {(result.Integrity.Passed ? "PASSED" : "WARNING")}\n\nExport benchmark history as CSV or JSON?",
            "Benchmark Center",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (exportChoice != MessageBoxResult.Yes) return;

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

        _logScrollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        _logScrollTimer.Tick += OnLogScrollTimerTick;

        Loaded += OnLoaded;
        Closed += OnClosed;
        DataContextChanged += OnDataContextChanged;
        AttachToViewModel(viewModel);
    }

    private void CenterWindowForLaunch()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        const double margin = 40;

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
