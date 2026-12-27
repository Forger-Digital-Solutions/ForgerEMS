using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.Intelligence;
using ForgerEMS.Core.Services.StorageIntelligence;

namespace ForgerEMS.Linux.ViewModels;

public sealed record BenchmarkHistoryRow(
    string RunId,
    string Timestamp,
    string Target,
    string ProfileLabel,
    string WriteDisplay,
    string ReadDisplay,
    string LatencyP95Display,
    string IntegrityLabel,
    BenchmarkRunRecord Record);

public sealed class BenchmarkCenterPage : PageViewModel, IDisposable
{
    private CancellationTokenSource? _cts;
    private BenchmarkRunRecord? _latest;
    private BenchmarkHistoryRow? _baselineRow;
    private bool _isBusy;
    private int _workloadIndex;
    private int _blockSizeKiB = 1024;
    private int _testSizeMiB = 32;
    private int _durationSeconds = 20;
    private string _statusMessage = "Choose a workload, block size, and mounted USB drive (or toolkit folder) to benchmark using isolated temporary files.";
    private string _comparisonSummary = "Select a previous run from history to compare against the latest result.";
    private double _writeBarPercent;
    private double _readBarPercent;
    private double _baselineWriteBarPercent;

    public BenchmarkCenterPage(AppContextViewModel app)
        : base(app, "Benchmark Center", "Sequential & random throughput, IOPS, P50/P95/P99 latency, history, and comparison.", "IconGauge")
    {
        RunCommand = new AsyncCommand(RunBenchmarkAsync, app.Report, () => !IsBusy && HasTarget);
        CancelCommand = new Command(() => _cts?.Cancel(), () => IsBusy);
        ImportExternalCommand = new AsyncCommand(ImportExternalAsync, app.Report, () => !IsBusy);
        ExportJsonCommand = new AsyncCommand(ExportJsonAsync, app.Report, () => !IsBusy && History.Count > 0);
        ExportCsvCommand = new AsyncCommand(ExportCsvAsync, app.Report, () => !IsBusy && History.Count > 0);

        app.SelectionChanged += (_, _) => OnTargetChanged();
        app.ToolkitFolderChanged += (_, _) => OnTargetChanged();
        LoadHistory();
    }

    public string[] WorkloadNames { get; } =
    [
        "Sequential Read + Write",
        "Random Read + Write",
        "Sequential Read",
        "Sequential Write",
        "Random Read",
        "Random Write"
    ];

    public int[] BlockSizesKiB { get; } = BenchmarkRunConfig.SupportedBlockSizesKiB;
    public int[] TestSizesMiB { get; } = [16, 32, 64, 128, 256];
    public int[] DurationCapsSeconds { get; } = [5, 10, 20, 30, 60];

    public ObservableCollection<BenchmarkHistoryRow> History { get; } = new();

    public AsyncCommand RunCommand { get; }
    public Command CancelCommand { get; }
    public AsyncCommand ImportExternalCommand { get; }
    public AsyncCommand ExportJsonCommand { get; }
    public AsyncCommand ExportCsvCommand { get; }

    public int WorkloadIndex { get => _workloadIndex; set => SetProperty(ref _workloadIndex, value); }
    public int BlockSizeKiB { get => _blockSizeKiB; set => SetProperty(ref _blockSizeKiB, value); }
    public int TestSizeMiB { get => _testSizeMiB; set => SetProperty(ref _testSizeMiB, value); }
    public int DurationSeconds { get => _durationSeconds; set => SetProperty(ref _durationSeconds, value); }

    public bool HasTarget => App.SelectedVolume is { IsMounted: true, IsReadOnly: false } ||
                             (!string.IsNullOrWhiteSpace(App.ToolkitFolder) && Directory.Exists(App.ToolkitFolder));

    public string TargetSummary => App.SelectedVolume is { IsMounted: true } vol
        ? $"USB target: {vol.DisplayName} ({vol.MountPoint})"
        : !string.IsNullOrWhiteSpace(App.ToolkitFolder) && Directory.Exists(App.ToolkitFolder)
            ? $"Selected folder: {App.ToolkitFolder} (isolated temporary file)"
            : "No mounted USB drive or toolkit folder selected. Choose one on USB drives or Toolkit.";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RunCommand.Refresh();
                CancelCommand.Refresh();
                ImportExternalCommand.Refresh();
                ExportJsonCommand.Refresh();
                ExportCsvCommand.Refresh();
            }
        }
    }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string ComparisonSummary { get => _comparisonSummary; private set => SetProperty(ref _comparisonSummary, value); }

    public BenchmarkHistoryRow? BaselineRow
    {
        get => _baselineRow;
        set
        {
            if (SetProperty(ref _baselineRow, value))
            {
                RefreshComparison();
            }
        }
    }

    public string WriteSpeedText => _latest?.Write is { } w ? $"{w.ThroughputMBps:0.0} MB/s" : "—";
    public string WriteIopsText => _latest?.Write is { } w ? $"{w.Iops:0.0} IOPS" : "—";
    public string WriteLatencyText => _latest?.Write is { } w
        ? $"Avg {w.Latency.AverageMs:0.00} ms · P50 {w.Latency.P50Ms:0.00} · P95 {w.Latency.P95Ms:0.00} · P99 {w.Latency.P99Ms:0.00} ms"
        : "No write latency sample yet.";

    public string ReadSpeedText => _latest?.Read is { } r
        ? $"{r.ThroughputMBps:0.0} MB/s{(r.CacheSuspected ? " (cache suspected)" : string.Empty)}"
        : "—";
    public string ReadIopsText => _latest?.Read is { } r ? $"{r.Iops:0.0} IOPS" : "—";
    public string ReadLatencyText => _latest?.Read is { } r
        ? $"Avg {r.Latency.AverageMs:0.00} ms · P50 {r.Latency.P50Ms:0.00} · P95 {r.Latency.P95Ms:0.00} · P99 {r.Latency.P99Ms:0.00} ms"
        : "No read latency sample yet.";

    public string IntegrityText => _latest is null
        ? "Not run"
        : _latest.Integrity.Passed
            ? (_latest.Integrity.CacheInflationSuspected ? "Integrity OK · OS cache warning" : "Integrity PASSED (unique offsets, non-sparse, complete reads)")
            : "INTEGRITY WARNING: " + string.Join(" ", _latest.Integrity.Warnings);

    public double WriteBarPercent { get => _writeBarPercent; private set => SetProperty(ref _writeBarPercent, value); }
    public double ReadBarPercent { get => _readBarPercent; private set => SetProperty(ref _readBarPercent, value); }
    public double BaselineWriteBarPercent { get => _baselineWriteBarPercent; private set => SetProperty(ref _baselineWriteBarPercent, value); }

    private double _writeP50BarPercent;
    private double _writeP95BarPercent;
    private double _writeP99BarPercent;
    private double _readP50BarPercent;
    private double _readP95BarPercent;
    private double _readP99BarPercent;
    private string _historyTrendSummary = "Run or import benchmarks to build a latency and throughput history.";

    public double WriteP50BarPercent { get => _writeP50BarPercent; private set => SetProperty(ref _writeP50BarPercent, value); }
    public double WriteP95BarPercent { get => _writeP95BarPercent; private set => SetProperty(ref _writeP95BarPercent, value); }
    public double WriteP99BarPercent { get => _writeP99BarPercent; private set => SetProperty(ref _writeP99BarPercent, value); }
    public double ReadP50BarPercent { get => _readP50BarPercent; private set => SetProperty(ref _readP50BarPercent, value); }
    public double ReadP95BarPercent { get => _readP95BarPercent; private set => SetProperty(ref _readP95BarPercent, value); }
    public double ReadP99BarPercent { get => _readP99BarPercent; private set => SetProperty(ref _readP99BarPercent, value); }
    public string HistoryTrendSummary { get => _historyTrendSummary; private set => SetProperty(ref _historyTrendSummary, value); }
    public string WriteP50Label => _latest?.Write is { } w ? $"P50 {w.Latency.P50Ms:0.00} ms" : "P50 —";
    public string WriteP95Label => _latest?.Write is { } w ? $"P95 {w.Latency.P95Ms:0.00} ms" : "P95 —";
    public string WriteP99Label => _latest?.Write is { } w ? $"P99 {w.Latency.P99Ms:0.00} ms" : "P99 —";
    public string ReadP50Label => _latest?.Read is { } r ? $"P50 {r.Latency.P50Ms:0.00} ms" : "P50 —";
    public string ReadP95Label => _latest?.Read is { } r ? $"P95 {r.Latency.P95Ms:0.00} ms" : "P95 —";
    public string ReadP99Label => _latest?.Read is { } r ? $"P99 {r.Latency.P99Ms:0.00} ms" : "P99 —";

    private void OnTargetChanged()
    {
        OnPropertyChanged(nameof(HasTarget));
        OnPropertyChanged(nameof(TargetSummary));
        RunCommand.Refresh();
    }

    private async Task RunBenchmarkAsync()
    {
        var config = new BenchmarkRunConfig(
            (BenchmarkWorkload)Math.Clamp(WorkloadIndex, 0, 5),
            BlockSizeKiB,
            TestSizeMiB,
            DurationSeconds);

        var selectedVolume = App.SelectedVolume;
        var rootPath = selectedVolume is { IsMounted: true, IsReadOnly: false }
            ? selectedVolume.MountPoint!
            : App.ToolkitFolder;
        var displayName = selectedVolume is { IsMounted: true } ? selectedVolume.DisplayName : Path.GetFileName(rootPath);
        if (string.IsNullOrWhiteSpace(displayName)) displayName = rootPath;

        if (selectedVolume is not { IsMounted: true, IsReadOnly: false })
        {
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsProtectedUnixMountPoint(rootPath) ||
                VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(rootPath))
            {
                StatusMessage = $"Refused to benchmark protected or symbolic-link folder '{rootPath}'.";
                App.Log.Warning(StatusMessage);
                return;
            }
        }

        if (!await App.ConfirmAsync(
            "Run isolated file benchmark?",
            $"ForgerEMS will write a temporary {config.TestSizeMiB} MiB file ({config.BlockSizeKiB} KiB blocks, {WorkloadNames[WorkloadIndex]}) in:\n{rootPath}\n\nExisting user files are preserved and the temporary file is removed on completion or cancellation.",
            "Run benchmark"))
        {
            return;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsBusy = true;

        try
        {
            var progress = new Progress<string>(msg => StatusMessage = msg);
            BenchmarkRunRecord result;
            if (selectedVolume is { IsMounted: true, IsReadOnly: false })
            {
                var scan = await App.Services.Drives.ScanAsync(_cts.Token);
                var resolved = scan.ResolveForWrite(selectedVolume);
                if (resolved is not { IsMounted: true, IsReadOnly: false })
                {
                    StatusMessage = "Selected USB drive changed or became unavailable before benchmark start. Refresh and try again.";
                    return;
                }

                result = await Task.Run(() =>
                    BenchmarkSuiteEngine.RunOnUsbAsync(resolved.ToTarget(), config, progress, _cts.Token));
            }
            else
            {
                var idHash = StorageTelemetrySnapshot.ComputeIdentityHash(rootPath);
                result = await Task.Run(() =>
                    BenchmarkSuiteEngine.RunInDirectoryAsync(rootPath, idHash, displayName, config, progress, _cts.Token));
            }

            _latest = result;
            if (result.Succeeded)
            {
                App.Services.BenchmarkHistory.Append(result);
                LoadHistory();
                App.Log.Success($"Benchmark {result.RunId}: {result.Summary}");
            }
            else
            {
                App.Log.Warning($"Benchmark stopped: {result.Summary}");
            }

            StatusMessage = result.Summary;
            RefreshMetricsAndBars();
            RefreshComparison();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportExternalAsync()
    {
        if (App.Dialogs is null) return;
        var file = await App.Dialogs.PickFileAsync("Import fio JSON or Microsoft DiskSpd XML report", App.Services.Paths.DataDirectory, ["*.json", "*.xml"]);
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return;
        if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(file))
        {
            StatusMessage = "Refused to import from a symbolic link.";
            return;
        }

        IsBusy = true;
        try
        {
            var content = await File.ReadAllTextAsync(file);
            var label = Path.GetFileNameWithoutExtension(file);
            var idHash = StorageTelemetrySnapshot.ComputeIdentityHash(file);
            var imported = file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                ? ExternalBenchmarkParser.ParseDiskSpdXml(content, label, idHash)
                : ExternalBenchmarkParser.ParseFioJson(content, label, idHash);

            _latest = imported;
            App.Services.BenchmarkHistory.Append(imported);
            LoadHistory();
            RefreshMetricsAndBars();
            RefreshComparison();
            StatusMessage = imported.Summary;
            App.Log.Success(StatusMessage);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            StatusMessage = $"Could not import benchmark report: {ex.Message}";
            App.Log.Warning(StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadHistory()
    {
        History.Clear();
        var records = App.Services.BenchmarkHistory.LoadAll();
        foreach (var r in records.Take(40))
        {
            History.Add(new BenchmarkHistoryRow(
                r.RunId,
                r.CompletedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                r.TargetDisplayName,
                $"{r.Config.Workload} · {r.Config.BlockSizeKiB}K",
                r.Write is { } w ? $"{w.ThroughputMBps:0.0} MB/s" : "—",
                r.Read is { } rd ? $"{rd.ThroughputMBps:0.0} MB/s" : "—",
                r.Write is { } wl ? $"W {wl.Latency.P95Ms:0.00}ms" : (r.Read is { } rl ? $"R {rl.Latency.P95Ms:0.00}ms" : "—"),
                r.Integrity.Passed ? "PASS" : "WARN",
                r));
        }

        if (_latest is null && records.Count > 0)
        {
            _latest = records[0];
            RefreshMetricsAndBars();
        }

        ExportJsonCommand.Refresh();
        ExportCsvCommand.Refresh();
    }

    private void RefreshMetricsAndBars()
    {
        OnPropertyChanged(nameof(WriteSpeedText));
        OnPropertyChanged(nameof(WriteIopsText));
        OnPropertyChanged(nameof(WriteLatencyText));
        OnPropertyChanged(nameof(ReadSpeedText));
        OnPropertyChanged(nameof(ReadIopsText));
        OnPropertyChanged(nameof(ReadLatencyText));
        OnPropertyChanged(nameof(IntegrityText));
        OnPropertyChanged(nameof(WriteP50Label));
        OnPropertyChanged(nameof(WriteP95Label));
        OnPropertyChanged(nameof(WriteP99Label));
        OnPropertyChanged(nameof(ReadP50Label));
        OnPropertyChanged(nameof(ReadP95Label));
        OnPropertyChanged(nameof(ReadP99Label));

        var w = _latest?.Write?.ThroughputMBps ?? 0;
        var r = _latest?.Read?.ThroughputMBps ?? 0;
        var bw = BaselineRow?.Record.Write?.ThroughputMBps ?? 0;
        var max = Math.Max(Math.Max(w, r), Math.Max(bw, 1.0));
        WriteBarPercent = Math.Round(100.0 * w / max, 1);
        ReadBarPercent = Math.Round(100.0 * r / max, 1);
        BaselineWriteBarPercent = Math.Round(100.0 * bw / max, 1);

        var maxLatency = Math.Max(
            Math.Max(_latest?.Write?.Latency.P99Ms ?? 0, _latest?.Read?.Latency.P99Ms ?? 0),
            0.01);
        WriteP50BarPercent = _latest?.Write is { } wl ? Math.Round(100.0 * wl.Latency.P50Ms / maxLatency, 1) : 0;
        WriteP95BarPercent = _latest?.Write is { } wl95 ? Math.Round(100.0 * wl95.Latency.P95Ms / maxLatency, 1) : 0;
        WriteP99BarPercent = _latest?.Write is { } wl99 ? Math.Round(100.0 * wl99.Latency.P99Ms / maxLatency, 1) : 0;
        ReadP50BarPercent = _latest?.Read is { } rl ? Math.Round(100.0 * rl.Latency.P50Ms / maxLatency, 1) : 0;
        ReadP95BarPercent = _latest?.Read is { } rl95 ? Math.Round(100.0 * rl95.Latency.P95Ms / maxLatency, 1) : 0;
        ReadP99BarPercent = _latest?.Read is { } rl99 ? Math.Round(100.0 * rl99.Latency.P99Ms / maxLatency, 1) : 0;

        if (History.Count == 0)
        {
            HistoryTrendSummary = "Run or import benchmarks to build a latency and throughput history.";
        }
        else
        {
            var writes = History.Select(h => h.Record.Write?.ThroughputMBps).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            var reads = History.Select(h => h.Record.Read?.ThroughputMBps).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            var wPeak = writes.Length > 0 ? $"peak write {writes.Max():0.0} MB/s" : "no writes";
            var rPeak = reads.Length > 0 ? $"peak read {reads.Max():0.0} MB/s" : "no reads";
            HistoryTrendSummary = $"{History.Count} saved run(s) · {wPeak} · {rPeak}";
        }
    }

    private void RefreshComparison()
    {
        if (_latest is null || BaselineRow is null)
        {
            ComparisonSummary = "Select a run in history to compare against the latest result.";
            RefreshMetricsAndBars();
            return;
        }

        var cmp = BenchmarkSuiteEngine.Compare(BaselineRow.Record, _latest);
        if (!cmp.Comparable)
        {
            ComparisonSummary = cmp.Note;
        }
        else
        {
            var wDelta = cmp.WriteThroughputDeltaPercent is double wd ? $"Write {wd:+0.0;-0.0;0.0}%" : "Write n/a";
            var rDelta = cmp.ReadThroughputDeltaPercent is double rd ? $"Read {rd:+0.0;-0.0;0.0}%" : "Read n/a";
            var lDelta = cmp.WriteP95LatencyDeltaMs is double ld ? $"Write P95 {ld:+0.00;-0.00;0.00} ms" : "";
            ComparisonSummary = $"vs {BaselineRow.RunId}: {wDelta} · {rDelta} {lDelta}".Trim();
        }

        RefreshMetricsAndBars();
    }

    private async Task ExportJsonAsync()
    {
        var all = App.Services.BenchmarkHistory.LoadAll();
        var path = Path.Combine(App.Services.Paths.DataDirectory, $"benchmarks-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.json");
        await Task.Run(() => BenchmarkHistoryStore.ExportJson(all, path));
        StatusMessage = $"Exported {all.Count} benchmark run(s) to {path}";
        App.Log.Success(StatusMessage);
    }

    private async Task ExportCsvAsync()
    {
        var all = App.Services.BenchmarkHistory.LoadAll();
        var path = Path.Combine(App.Services.Paths.DataDirectory, $"benchmarks-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.csv");
        await Task.Run(() => BenchmarkHistoryStore.ExportCsv(all, path));
        StatusMessage = $"Exported {all.Count} benchmark run(s) to {path}";
        App.Log.Success(StatusMessage);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
