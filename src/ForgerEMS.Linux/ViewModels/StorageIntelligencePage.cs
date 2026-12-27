using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ForgerEMS.Core.Services.StorageIntelligence;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

public sealed record TelemetryMetricRow(string Label, string StateLabel, string ValueText, StatusKind Kind);

public sealed record TelemetryHistoryRow(string Timestamp, string Device, string Health, string Temperature, string Smart);

public sealed class StorageIntelligencePage : PageViewModel
{
    private StorageTelemetrySnapshot? _snapshot;
    private string _selectedDevice = string.Empty;
    private bool _isBusy;
    private string _statusMessage = "Select a connected USB drive or read-only local block device to collect live telemetry.";

    public StorageIntelligencePage(AppContextViewModel app)
        : base(app, "Storage Intelligence", "Live SMART, NVMe, thermal, endurance, and USB controller diagnostics.", "IconPulse")
    {
        RefreshCommand = new AsyncCommand(RefreshDevicesAndCollectAsync, app.Report, () => !IsBusy);
        CollectCommand = new AsyncCommand(CollectSelectedAsync, app.Report, () => !IsBusy && !string.IsNullOrWhiteSpace(SelectedDevice));
        ExportJsonCommand = new AsyncCommand(ExportJsonAsync, app.Report, () => !IsBusy && _snapshot is not null);
        ExportCsvCommand = new AsyncCommand(ExportCsvAsync, app.Report, () => !IsBusy && History.Count > 0);

        app.VolumesChanged += (_, _) => PopulateDeviceChoices();
        PopulateDeviceChoices();
        LoadHistoryRows();
    }

    public ObservableCollection<string> DeviceChoices { get; } = new();
    public ObservableCollection<TelemetryMetricRow> Metrics { get; } = new();
    public ObservableCollection<TelemetryHistoryRow> History { get; } = new();

    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand CollectCommand { get; }
    public AsyncCommand ExportJsonCommand { get; }
    public AsyncCommand ExportCsvCommand { get; }

    public string SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (SetProperty(ref _selectedDevice, value ?? string.Empty))
            {
                CollectCommand.Refresh();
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
                RefreshCommand.Refresh();
                CollectCommand.Refresh();
                ExportJsonCommand.Refresh();
                ExportCsvCommand.Refresh();
            }
        }
    }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public string OverallHealthText => _snapshot is null ? "Not scanned" : _snapshot.OverallHealth.ToString();

    public StatusKind OverallHealthKind => _snapshot?.OverallHealth switch
    {
        StorageHealthLevel.Healthy => StatusKind.Good,
        StorageHealthLevel.Warning => StatusKind.Attention,
        StorageHealthLevel.Critical => StatusKind.Problem,
        _ => StatusKind.Neutral
    };

    public string TemperatureDisplay => _snapshot?.TemperatureCelsius.SummaryText ?? "Unavailable";
    public double TemperatureBarValue => _snapshot?.TemperatureCelsius.NumericValue is double c ? Math.Clamp(c, 0, 80) : 0;
    public string SmartDisplay => _snapshot?.SmartStatus.SummaryText ?? "Unavailable";
    public string SpeedDisplay => _snapshot?.NegotiatedUsbSpeed.SummaryText ?? "Unavailable";
    public string ProvidersDisplay => _snapshot is null
        ? "Providers: none queried yet"
        : _snapshot.ActiveProviders.Count > 0
            ? "Providers: " + string.Join(", ", _snapshot.ActiveProviders)
            : "Providers: OS fallback (no extended hardware sensors reported)";

    public override void Activate()
    {
        PopulateDeviceChoices();
        if (_snapshot is null && DeviceChoices.Count > 0 && !IsBusy)
        {
            _ = CollectSafeAsync();
        }
    }

    private async Task CollectSafeAsync()
    {
        try
        {
            await CollectSelectedAsync();
        }
        catch (Exception ex)
        {
            App.Report(ex);
        }
    }

    private void PopulateDeviceChoices()
    {
        var previous = SelectedDevice;
        DeviceChoices.Clear();
        foreach (var vol in App.Volumes)
        {
            DeviceChoices.Add($"USB: {vol.DevicePath} — {vol.DisplayName}");
        }

        foreach (var disk in App.Services.Telemetry.EnumerateSysfsBlockDevices())
        {
            var entry = $"Read-only local block: /dev/{disk}";
            if (!DeviceChoices.Any(c => c.StartsWith($"USB: /dev/{disk}", StringComparison.Ordinal) ||
                                        c.Equals(entry, StringComparison.Ordinal)))
            {
                DeviceChoices.Add(entry);
            }
        }

        SelectedDevice = DeviceChoices.Contains(previous) ? previous : (DeviceChoices.FirstOrDefault() ?? string.Empty);
    }

    private async Task RefreshDevicesAndCollectAsync()
    {
        await App.RefreshDrivesAsync();
        PopulateDeviceChoices();
        if (!string.IsNullOrWhiteSpace(SelectedDevice))
        {
            await CollectSelectedAsync();
        }
    }

    private async Task CollectSelectedAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedDevice)) return;
        IsBusy = true;
        StatusMessage = $"Reading live storage telemetry for {SelectedDevice}…";
        try
        {
            StorageTelemetrySnapshot snap;
            var matchedVol = App.Volumes.FirstOrDefault(v =>
                SelectedDevice.StartsWith($"USB: {v.DevicePath} — ", StringComparison.Ordinal));
            if (matchedVol is not null)
            {
                snap = await App.Services.Telemetry.CollectForVolumeAsync(matchedVol);
            }
            else
            {
                var devIndex = SelectedDevice.IndexOf("/dev/", StringComparison.Ordinal);
                var devPath = devIndex >= 0 ? SelectedDevice[devIndex..].Trim() : SelectedDevice;
                var target = new UsbTargetInfo
                {
                    RootPath = devPath,
                    DeviceModel = devPath,
                    BusType = devPath.Contains("nvme", StringComparison.OrdinalIgnoreCase) ? "NVMe" : "Internal",
                    IsLikelyUsb = false,
                    IsSelectable = false
                };
                snap = await App.Services.Telemetry.CollectAsync(target, devPath);
            }

            _snapshot = snap;
            App.Services.TelemetryHistory.Append(snap);
            RebuildMetrics(snap);
            LoadHistoryRows();
            RaiseSummaryChanged();
            StatusMessage = $"Captured telemetry at {snap.ObservedUtc:HH:mm:ss} UTC via {string.Join(", ", snap.ActiveProviders.DefaultIfEmpty("sysfs"))}.";
            App.Log.Info($"Storage telemetry captured for {snap.DisplayName} ({snap.OverallHealth}).");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RebuildMetrics(StorageTelemetrySnapshot s)
    {
        Metrics.Clear();
        void Add(string label, TelemetryReading r)
        {
            var kind = r.State switch
            {
                TelemetryState.Available => StatusKind.Good,
                TelemetryState.Failed => StatusKind.Problem,
                TelemetryState.Unavailable or TelemetryState.Unsupported => StatusKind.Neutral,
                _ => StatusKind.Attention
            };
            Metrics.Add(new TelemetryMetricRow(label, r.StateLabel, r.SummaryText, kind));
        }

        Add("SMART health status", s.SmartStatus);
        Add("Temperature", s.TemperatureCelsius);
        Add("NVMe telemetry", s.NvmeTelemetry);
        Add("Power-on hours", s.PowerOnHours);
        Add("Drive endurance", s.EndurancePercentRemaining);
        Add("Media errors", s.MediaErrors);
        Add("USB controller", s.UsbController);
        Add("Negotiated USB speed", s.NegotiatedUsbSpeed);
        Add("Manufacturer", s.Manufacturer);
        Add("Model", s.Model);
        Add("Firmware", s.FirmwareRevision);
        Add("Hardware serial", s.HardwareSerialRedacted);
        Add("Reported capacity", s.ReportedCapacityBytes);
        Add("Available capacity", s.AvailableCapacityBytes);
        Add("Partition layout", s.PartitionLayout);
        Add("File system", s.FileSystem);
        Add("Connection status", s.ConnectionStatus);
    }

    private void LoadHistoryRows()
    {
        History.Clear();
        foreach (var entry in App.Services.TelemetryHistory.LoadAll().Take(25))
        {
            History.Add(new TelemetryHistoryRow(
                entry.ObservedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                entry.DisplayName,
                entry.OverallHealth.ToString(),
                entry.TemperatureCelsius.SummaryText,
                entry.SmartStatus.SummaryText));
        }

        ExportCsvCommand.Refresh();
    }

    private async Task ExportJsonAsync()
    {
        if (_snapshot is null) return;
        var path = Path.Combine(App.Services.Paths.DataDirectory, $"telemetry-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.json");
        await Task.Run(() => StorageTelemetryHistoryStore.ExportJson(_snapshot, path));
        StatusMessage = $"Exported JSON telemetry report to {path}";
        App.Log.Success(StatusMessage);
    }

    private async Task ExportCsvAsync()
    {
        var all = App.Services.TelemetryHistory.LoadAll();
        if (all.Count == 0) return;
        var path = Path.Combine(App.Services.Paths.DataDirectory, $"telemetry-history-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.csv");
        await Task.Run(() => StorageTelemetryHistoryStore.ExportCsv(all, path));
        StatusMessage = $"Exported {all.Count} telemetry history record(s) to {path}";
        App.Log.Success(StatusMessage);
    }

    private void RaiseSummaryChanged()
    {
        OnPropertyChanged(nameof(OverallHealthText));
        OnPropertyChanged(nameof(OverallHealthKind));
        OnPropertyChanged(nameof(TemperatureDisplay));
        OnPropertyChanged(nameof(TemperatureBarValue));
        OnPropertyChanged(nameof(SmartDisplay));
        OnPropertyChanged(nameof(SpeedDisplay));
        OnPropertyChanged(nameof(ProvidersDisplay));
        ExportJsonCommand.Refresh();
    }
}
