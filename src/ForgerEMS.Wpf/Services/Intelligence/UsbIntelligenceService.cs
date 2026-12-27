using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;

namespace VentoyToolkitSetup.Wpf.Services.Intelligence;

public sealed class UsbIntelligenceService : IUsbIntelligenceService
{
    public static readonly JsonSerializerOptions UsbJsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public UsbTopologySnapshot BuildTopologySnapshot(UsbTargetInfo? selectedTarget, UsbTopologyBuildOptions? options = null)
    {
        options ??= new UsbTopologyBuildOptions();
        var generated = DateTimeOffset.UtcNow;
        var controllers = EnumerateControllers().ToList();
        var devices = EnumerateUsbMassStorage().ToList();
        AnnotateDriveLetters(devices);
        AnnotateVolumeIdentity(devices);
        EnrichDeviceHashes(devices);
        LinkDevicesToControllers(devices, controllers);
        FinalizeStablePortKeys(devices);
        ApplyMachineProfile(devices, options.MachineProfile, generated);
        foreach (var d in devices)
        {
            d.ConfidenceScore = ComputeDeviceConfidence(d);
        }

        var anyUsbDisk = devices.Any(d => d.IsRemovableMassStorage);
        var ports = BuildPorts(controllers, devices, anyUsbDisk);

        var summary =
            $"USB controllers: {controllers.Count}; removable USB storage devices: {devices.Count(d => d.IsRemovableMassStorage)}; " +
            $"dominant link speed: {DescribeDominantSpeed(controllers, devices)}.";

        var match = FindDeviceForTarget(selectedTarget, devices);
        var shell = new UsbTopologySnapshot
        {
            GeneratedUtc = generated,
            Controllers = controllers,
            Ports = ports,
            Devices = devices,
            SummaryLine = summary
        };

        var diff = UsbTopologyDiffService.Compare(options.PreviousSnapshot, shell);
        var portLabelStatus = UsbPortLabelResolver.Resolve(match, options.MachineProfile);
        var benchmarkRaw = ResolveBenchmark(match, options.MachineProfile, portLabelStatus);
        var portRec = portLabelStatus.CanAttachBenchmarkToVerifiedPort ? portLabelStatus.CurrentRecord : null;
        var recommendation = UsbBuilderRecommendationEngine.Build(
            selectedTarget,
            match,
            controllers,
            diff,
            options.MachineProfile,
            benchmarkRaw,
            portRec);

        var fingerprint = string.IsNullOrWhiteSpace(options.MachineProfile?.MachineFingerprintHash)
            ? UsbMachineProfileStore.ComputeMachineFingerprintHash()
            : options.MachineProfile!.MachineFingerprintHash;

        var refinedBench = UsbBenchmarkRefinery.Refine(benchmarkRaw, match?.InferredSpeed);
        var (combinedScore, combinedReason) = UsbConfidenceAggregator.Combine(
            match?.ConfidenceScore ?? 0,
            diff,
            refinedBench,
            portRec);
        var elevatedTelemetry = BuildElevatedTelemetrySummary(options.ElevatedScanTelemetry);

        var withRec = new UsbTopologySnapshot
        {
            GeneratedUtc = generated,
            Controllers = controllers,
            Ports = ports,
            Devices = devices,
            SelectedTargetRecommendation = recommendation,
            SummaryLine = summary,
            TopologyDiff = diff,
            MachineProfileFingerprint = fingerprint,
            SelectedTargetBenchmark = refinedBench,
            SelectedTargetStablePortKey = match?.StablePortKey,
            SelectedTargetPortUserLabel = portLabelStatus.CurrentLabel,
            SelectedTargetPortLabelValidity = portLabelStatus.Validity,
            SelectedTargetLastKnownPortUserLabel = portLabelStatus.LastKnownLabel,
            SelectedTargetPortLabelStatusLine = portLabelStatus.StatusLine,
            SelectedTargetPortLabelReasonLine = portLabelStatus.ReasonLine,
            SelectedTargetMappingConfidence = portLabelStatus.CanUseCurrentLabel ? portRec?.MappingConfidenceScore ?? 0 : 0,
            CombinedConfidenceScore = combinedScore,
            CombinedConfidenceReason = combinedReason,
            ElevatedTelemetryState = elevatedTelemetry.State,
            ElevatedTelemetryCollectedAtUtc = elevatedTelemetry.CollectedAtUtc,
            ElevatedTelemetrySource = elevatedTelemetry.Source,
            ElevatedTelemetryConfidence = elevatedTelemetry.Confidence,
            ElevatedTelemetrySummary = elevatedTelemetry.Summary
        };

        var usbDiag = UsbDiagnosticsComposer.Build(withRec, options.MachineProfile);

        IntelligenceLogWriter.Append("usb-intelligence.log", $"Topology snapshot: {summary}");
        if (match is not null)
        {
            IntelligenceLogWriter.Append(
                "usb-intelligence.log",
                "usbPortProfileStatus " +
                $"drive={NormalizeDriveLetterForProfile(match.DriveLetter)} " +
                $"status={portLabelStatus.Validity} " +
                $"currentLabel={(string.IsNullOrWhiteSpace(portLabelStatus.CurrentLabel) ? "none" : "present")} " +
                $"lastKnownLabel={(string.IsNullOrWhiteSpace(portLabelStatus.LastKnownLabel) ? "none" : "present")} " +
                $"currentConnectionEpoch={UsbPortLabelResolver.GetCurrentConnectionEpoch(match.DriveLetter)} " +
                $"benchmarkAttachedToVerifiedPort={portLabelStatus.CanAttachBenchmarkToVerifiedPort} " +
                $"savedMappedPortCount={options.MachineProfile?.KnownPorts?.Count(p => !string.IsNullOrWhiteSpace(p.UserLabel)) ?? 0} " +
                $"candidateLabels={string.Join(",", portLabelStatus.CandidateLabels)} " +
                $"matchScoreByLabel={string.Join(",", portLabelStatus.CandidateScoreSummaries)} " +
                $"reasonCodes={string.Join(",", portLabelStatus.ReasonCodes)}");
        }

        return new UsbTopologySnapshot
        {
            GeneratedUtc = generated,
            Controllers = controllers,
            Ports = ports,
            Devices = devices,
            SelectedTargetRecommendation = recommendation,
            SummaryLine = summary,
            TopologyDiff = diff,
            UsbDiagnostics = usbDiag,
            MachineProfileFingerprint = fingerprint,
            SelectedTargetBenchmark = refinedBench,
            SelectedTargetStablePortKey = match?.StablePortKey,
            SelectedTargetPortUserLabel = portLabelStatus.CurrentLabel,
            SelectedTargetPortLabelValidity = portLabelStatus.Validity,
            SelectedTargetLastKnownPortUserLabel = portLabelStatus.LastKnownLabel,
            SelectedTargetPortLabelStatusLine = portLabelStatus.StatusLine,
            SelectedTargetPortLabelReasonLine = portLabelStatus.ReasonLine,
            SelectedTargetMappingConfidence = portLabelStatus.CanUseCurrentLabel ? portRec?.MappingConfidenceScore ?? 0 : 0,
            CombinedConfidenceScore = combinedScore,
            CombinedConfidenceReason = combinedReason,
            ElevatedTelemetryState = elevatedTelemetry.State,
            ElevatedTelemetryCollectedAtUtc = elevatedTelemetry.CollectedAtUtc,
            ElevatedTelemetrySource = elevatedTelemetry.Source,
            ElevatedTelemetryConfidence = elevatedTelemetry.Confidence,
            ElevatedTelemetrySummary = elevatedTelemetry.Summary
        };
    }

    private static ElevatedUsbTelemetrySummary BuildElevatedTelemetrySummary(ElevatedScanTelemetrySnapshot? telemetry)
    {
        if (telemetry is null || telemetry.IsMissing)
        {
            return new ElevatedUsbTelemetrySummary(
                ElevatedScanTelemetryState.Missing,
                null,
                "Elevated Scan",
                PortPowerTelemetryConfidence.Unavailable.ToString(),
                ElevatedScanTelemetrySnapshot.RunElevatedScanPrompt);
        }

        var summary = telemetry.StatusLine;
        if (!string.IsNullOrWhiteSpace(telemetry.UsbThunderboltDockSummary))
        {
            summary = $"{summary} {telemetry.UsbThunderboltDockSummary}";
        }

        return new ElevatedUsbTelemetrySummary(
            telemetry.State,
            telemetry.CollectedAtUtc,
            telemetry.Source,
            telemetry.Confidence.ToString(),
            summary);
    }

    private sealed record ElevatedUsbTelemetrySummary(
        ElevatedScanTelemetryState State,
        DateTimeOffset? CollectedAtUtc,
        string Source,
        string Confidence,
        string Summary);

    private static UsbIntelligenceBenchmarkResult? ResolveBenchmark(
        UsbDeviceInfo? match,
        UsbMachineProfile? profile,
        UsbPortLabelStatus portLabelStatus)
    {
        if (match is null || profile is null)
        {
            return null;
        }

        var letter = NormalizeDriveLetterForProfile(match.DriveLetter);
        if (!string.IsNullOrEmpty(letter) &&
            profile.PendingBenchmarkByDriveLetter.TryGetValue(letter, out var pending) &&
            pending.MatchesVolume(match.VolumeIdentityHash))
        {
            return pending;
        }

        if (!portLabelStatus.CanAttachBenchmarkToVerifiedPort &&
            !string.IsNullOrEmpty(letter) &&
            profile.UnverifiedBenchmarkByDriveLetter.TryGetValue(letter, out var unverified) &&
            unverified.MatchesVolume(match.VolumeIdentityHash))
        {
            return unverified;
        }

        if (string.IsNullOrWhiteSpace(match.StablePortKey))
        {
            return null;
        }

        var last = portLabelStatus.CurrentRecord?.LastBenchmark;
        return portLabelStatus.CanAttachBenchmarkToVerifiedPort && last?.MatchesVolume(match.VolumeIdentityHash) == true
            ? last
            : null;
    }

    private static string NormalizeDriveLetterForProfile(string? driveLetter)
    {
        if (string.IsNullOrWhiteSpace(driveLetter))
        {
            return string.Empty;
        }

        return driveLetter.TrimEnd('\\').TrimEnd(':').ToUpperInvariant();
    }

    public async Task WriteLatestReportAsync(string reportsDirectory, UsbTopologySnapshot snapshot)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(reportsDirectory);
            var path = Path.Combine(reportsDirectory, "usb-intelligence-latest.json");
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot, JsonWriteOptions));
        }).ConfigureAwait(false);
    }

    public UsbBuilderPreflightResult GetVentoyPreflight(UsbTargetInfo? selectedTarget, UsbTopologySnapshot? snapshot)
    {
        snapshot ??= BuildTopologySnapshot(selectedTarget);
        var rec = snapshot.SelectedTargetRecommendation;
        if (rec is null)
        {
            return new UsbBuilderPreflightResult
            {
                ShouldWarn = true,
                Message = "USB speed could not be confirmed for the selected target. Consider testing on a blue USB 3.x port.",
                Speed = UsbSpeedClassification.Unknown,
                Risk = UsbPortRiskLevel.Unknown,
                Quality = UsbBuilderQuality.Unknown
            };
        }

        var warn = rec.Quality is UsbBuilderQuality.Slow or UsbBuilderQuality.Unknown or UsbBuilderQuality.Risky ||
                   rec.Speed == UsbSpeedClassification.Usb2 ||
                   rec.Risk is UsbPortRiskLevel.High or UsbPortRiskLevel.Unknown;

        return new UsbBuilderPreflightResult
        {
            ShouldWarn = warn,
            Message = $"{rec.ClassificationLine} {rec.Summary} {rec.Detail}".Trim(),
            Speed = rec.Speed,
            Risk = rec.Risk,
            Quality = rec.Quality
        };
    }

    private static UsbDeviceInfo? FindDeviceForTarget(UsbTargetInfo? selectedTarget, List<UsbDeviceInfo> devices)
    {
        if (selectedTarget is null || string.IsNullOrWhiteSpace(selectedTarget.DriveLetter))
        {
            return null;
        }

        var letter = selectedTarget.DriveLetter.TrimEnd('\\').TrimEnd(':');
        return devices.FirstOrDefault(d =>
            !string.IsNullOrWhiteSpace(d.DriveLetter) &&
            string.Equals(d.DriveLetter.TrimEnd(':'), letter, StringComparison.OrdinalIgnoreCase));
    }

    private static string DescribeDominantSpeed(List<UsbControllerInfo> controllers, List<UsbDeviceInfo> devices)
    {
        var all = controllers.Select(c => c.InferredSpeed)
            .Concat(devices.Select(d => d.InferredSpeed))
            .ToList();
        if (all.Any(s => s == UsbSpeedClassification.UsbC || s == UsbSpeedClassification.Usb3))
        {
            return "USB 3.x / USB-C class";
        }

        if (all.Any(s => s == UsbSpeedClassification.Usb2))
        {
            return "USB 2 class";
        }

        return "unknown";
    }

    private static List<UsbPortInfo> BuildPorts(
        List<UsbControllerInfo> controllers,
        List<UsbDeviceInfo> devices,
        bool anyUsbDisk)
    {
        var ports = controllers
            .Select((c, i) => new UsbPortInfo
            {
                PortLabel = string.IsNullOrWhiteSpace(c.Name) ? $"Controller {i + 1}" : c.Name,
                StablePortKey = UsbIdentityHasher.Sha256Hex($"{c.ControllerKey}|port-index:{i}"),
                ControllerKey = c.ControllerKey,
                HubKey = c.HubKey,
                FriendlyLocation = c.FriendlyLocation,
                InferredSpeed = c.InferredSpeed,
                DeviceAttached = anyUsbDisk && (ControllerMatches(c, devices) || controllers.Count == 1),
                Risk = ToPortRisk(c.InferredSpeed, anyUsbDisk && (ControllerMatches(c, devices) || controllers.Count == 1)),
                ConfidenceScore = c.ConfidenceScore,
                ConfidenceReason = c.ConfidenceReason
            })
            .ToList();

        if (ports.Count == 0 && controllers.Count > 0)
        {
            ports.AddRange(controllers.Select((c, i) => new UsbPortInfo
            {
                PortLabel = c.Name,
                StablePortKey = UsbIdentityHasher.Sha256Hex($"{c.ControllerKey}|port-index:{i}"),
                ControllerKey = c.ControllerKey,
                HubKey = c.HubKey,
                FriendlyLocation = c.FriendlyLocation,
                InferredSpeed = c.InferredSpeed,
                DeviceAttached = anyUsbDisk,
                Risk = ToPortRisk(c.InferredSpeed, anyUsbDisk),
                ConfidenceScore = c.ConfidenceScore,
                ConfidenceReason = c.ConfidenceReason
            }));
        }

        return ports;
    }

    private static UsbPortRiskLevel ToPortRisk(UsbSpeedClassification speed, bool hasDevice)
    {
        if (!hasDevice)
        {
            return UsbPortRiskLevel.Low;
        }

        return speed switch
        {
            UsbSpeedClassification.Usb2 => UsbPortRiskLevel.Medium,
            UsbSpeedClassification.Unknown => UsbPortRiskLevel.Unknown,
            _ => UsbPortRiskLevel.Low
        };
    }

    private static bool ControllerMatches(UsbControllerInfo controller, List<UsbDeviceInfo> devices)
    {
        return devices.Any(device =>
        {
            if (string.IsNullOrWhiteSpace(device.LinkedControllerName))
            {
                return false;
            }

            return device.LinkedControllerName.Contains(controller.Name, StringComparison.OrdinalIgnoreCase) ||
                   controller.Name.Contains(device.LinkedControllerName, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static List<UsbControllerInfo> EnumerateControllers()
    {
        var list = new List<UsbControllerInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DeviceID, PNPDeviceID FROM Win32_USBController");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var name = $"{o["Name"]}";
                    var id = $"{o["PNPDeviceID"] ?? o["DeviceID"]}";
                    var speed = ClassifySpeed(id + " " + name);
                    var key = UsbIdentityHasher.Sha256Hex(id);
                    var hubKey = ExtractHubKey(id);
                    var conf = 50 + (speed != UsbSpeedClassification.Unknown ? 20 : 0) +
                               (id.Contains("XHCI", StringComparison.OrdinalIgnoreCase) ? 15 : 0);
                    list.Add(new UsbControllerInfo
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? "USB controller" : name.Trim(),
                        ControllerKey = key,
                        HubKey = hubKey,
                        FriendlyLocation = string.IsNullOrWhiteSpace(name) ? "USB controller" : name.Trim(),
                        InferredSpeed = speed,
                        SpeedRationale = DescribeSpeed(id, name, speed),
                        ConfidenceScore = Math.Min(95, conf),
                        ConfidenceReason = "WMI Win32_USBController PnP heuristic"
                    });
                }
            }
        }
        catch (Exception ex)
        {
            IntelligenceLogWriter.Append("usb-intelligence.log", $"Controller enumeration failed: {ex.Message}");
        }

        return list;
    }

    private static HashSet<int> QueryStorageUsbDiskNumbers()
    {
        var usbDisks = new HashSet<int>();
        if (!OperatingSystem.IsWindows())
        {
            return usbDisks;
        }

        try
        {
            var scope = new ManagementScope(@"\\.\ROOT\Microsoft\Windows\Storage");
            scope.Connect();
            // BusType = 7 is USB in MSFT_Disk (covers both legacy USBSTOR and modern UASP SCSI\DISK USB 3.x drives).
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Number, BusType FROM MSFT_Disk WHERE BusType = 7"));
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var number = TryReadInt(o, "Number");
                    if (number.HasValue)
                    {
                        usbDisks.Add(number.Value);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            IntelligenceLogWriter.Append("usb-intelligence.log", $"MSFT_Disk USB query fell back to Win32_DiskDrive: {ex.Message}");
        }

        return usbDisks;
    }

    private static List<UsbDeviceInfo> EnumerateUsbMassStorage()
    {
        var list = new List<UsbDeviceInfo>();
        try
        {
            var storageUsbDiskNumbers = QueryStorageUsbDiskNumbers();
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID,Index,Model,PNPDeviceID,InterfaceType,MediaType FROM Win32_DiskDrive");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var pnp = $"{o["PNPDeviceID"]}";
                    var devId = $"{o["DeviceID"]}";
                    var iface = $"{o["InterfaceType"]}";
                    var model = $"{o["Model"]}";
                    var diskNumber = TryReadInt(o, "Index");
                    var isStorageBusUsb = diskNumber.HasValue && storageUsbDiskNumbers.Contains(diskNumber.Value);
                    if (!isStorageBusUsb &&
                        !iface.Equals("USB", StringComparison.OrdinalIgnoreCase) &&
                        pnp.IndexOf("USBSTOR", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    var speed = ClassifySpeed(pnp + " " + model);
                    list.Add(new UsbDeviceInfo
                    {
                        FriendlyName = string.IsNullOrWhiteSpace(model) ? "USB disk" : model.Trim(),
                        IsRemovableMassStorage = true,
                        InferredSpeed = speed,
                        PnpDeviceId = pnp,
                        WmiDeviceId = devId,
                        DiskNumber = diskNumber
                    });
                }
            }
        }
        catch (Exception ex)
        {
            IntelligenceLogWriter.Append("usb-intelligence.log", $"Disk enumeration failed: {ex.Message}");
        }

        return list;
    }

    private static void AnnotateDriveLetters(List<UsbDeviceInfo> devices)
    {
        try
        {
            var storagePartitionMap = QueryStorageDataDriveLetters();
            foreach (var device in devices)
            {
                if (device.DiskNumber.HasValue &&
                    storagePartitionMap.TryGetValue(device.DiskNumber.Value, out var storageVolume) &&
                    !string.IsNullOrWhiteSpace(storageVolume.DriveLetter))
                {
                    device.DriveLetter = storageVolume.DriveLetter;
                    device.PartitionNumber = storageVolume.PartitionNumber;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(device.WmiDeviceId))
                {
                    continue;
                }

                var volume = ResolveVolumeForDisk(device.WmiDeviceId);
                if (!string.IsNullOrWhiteSpace(volume.DriveLetter))
                {
                    device.DriveLetter = volume.DriveLetter;
                    device.PartitionNumber = volume.PartitionNumber;
                }
            }
        }
        catch (Exception ex)
        {
            IntelligenceLogWriter.Append("usb-intelligence.log", $"Drive letter mapping failed: {ex.Message}");
        }
    }

    private static Dictionary<int, (string DriveLetter, int? PartitionNumber)> QueryStorageDataDriveLetters()
    {
        var map = new Dictionary<int, (string DriveLetter, int? PartitionNumber, long SizeBytes, bool IsEfi)>();
        if (!OperatingSystem.IsWindows())
        {
            return new Dictionary<int, (string DriveLetter, int? PartitionNumber)>();
        }

        try
        {
            var scope = new ManagementScope(@"\\.\ROOT\Microsoft\Windows\Storage");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT DiskNumber, PartitionNumber, DriveLetter, Size, MbrType, GptType FROM MSFT_Partition"));
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var diskNumber = TryReadInt(o, "DiskNumber");
                    if (!diskNumber.HasValue)
                    {
                        continue;
                    }

                    var rawLetter = o["DriveLetter"];
                    char letterChar = rawLetter switch
                    {
                        char c => c,
                        ushort u => (char)u,
                        string s when s.Length > 0 => s[0],
                        _ => '\0'
                    };
                    if (!char.IsAsciiLetter(letterChar))
                    {
                        continue;
                    }

                    var driveLetter = $"{char.ToUpperInvariant(letterChar)}:";
                    var partNum = TryReadInt(o, "PartitionNumber");
                    long sizeBytes = 0;
                    if (o["Size"] is not null)
                    {
                        long.TryParse(Convert.ToString(o["Size"], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out sizeBytes);
                    }

                    var mbrType = TryReadInt(o, "MbrType");
                    var gptType = $"{o["GptType"]}".Trim('{', '}');
                    var isEfi = mbrType == 239 ||
                                gptType.Equals("c12a7328-f81f-11d2-ba4b-00a0c93ec93b", StringComparison.OrdinalIgnoreCase) ||
                                (sizeBytes > 0 && sizeBytes < 1024L * 1024L * 1024L);

                    // Prefer non-EFI large data partitions over small VTOYEFI boot partitions on the same disk.
                    if (!map.TryGetValue(diskNumber.Value, out var existing) ||
                        (existing.IsEfi && !isEfi) ||
                        (existing.IsEfi == isEfi && sizeBytes > existing.SizeBytes))
                    {
                        map[diskNumber.Value] = (driveLetter, partNum, sizeBytes, isEfi);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            IntelligenceLogWriter.Append("usb-intelligence.log", $"MSFT_Partition letter map fell back to WMI associations: {ex.Message}");
        }

        return map.ToDictionary(kvp => kvp.Key, kvp => (kvp.Value.DriveLetter, kvp.Value.PartitionNumber));
    }

    private static void AnnotateVolumeIdentity(List<UsbDeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            if (string.IsNullOrWhiteSpace(d.DriveLetter))
            {
                continue;
            }

            var letter = d.DriveLetter.TrimEnd('\\');
            if (!letter.EndsWith(':'))
            {
                letter += ":";
            }

            var volume = TryGetLogicalDiskInfo(letter);
            if (!string.IsNullOrWhiteSpace(volume.VolumeName))
            {
                d.VolumeLabel = volume.VolumeName;
            }

            if (!string.IsNullOrWhiteSpace(volume.FileSystem))
            {
                d.FileSystem = volume.FileSystem;
            }

            var serial = string.IsNullOrWhiteSpace(volume.VolumeSerialNumber)
                ? TryGetVolumeSerialNumber(letter)
                : volume.VolumeSerialNumber;
            if (!string.IsNullOrWhiteSpace(serial))
            {
                d.VolumeIdentityHash = UsbIdentityHasher.Sha256Hex(serial);
            }
        }
    }

    private static string? TryGetVolumeSerialNumber(string driveLetter)
    {
        try
        {
            var esc = driveLetter.Replace("'", "''");
            using var searcher =
                new ManagementObjectSearcher($"SELECT VolumeSerialNumber FROM Win32_LogicalDisk WHERE DeviceID='{esc}'");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var s = $"{o["VolumeSerialNumber"]}";
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        return s;
                    }
                }
            }
        }
        catch
        {
            // best effort
        }

        return null;
    }

    private static void EnrichDeviceHashes(List<UsbDeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            var pnp = d.PnpDeviceId ?? string.Empty;
            d.DeviceInstanceIdHash = UsbIdentityHasher.Sha256Hex(pnp);
            d.PnpDeviceIdHash = d.DeviceInstanceIdHash;
            d.WmiDeviceIdHash = string.IsNullOrWhiteSpace(d.WmiDeviceId)
                ? string.Empty
                : UsbIdentityHasher.Sha256Hex(d.WmiDeviceId);
            var parent = ParentPnpPath(pnp);
            d.ParentDeviceIdHash = string.IsNullOrEmpty(parent) ? string.Empty : UsbIdentityHasher.Sha256Hex(parent);
            d.HubKey = ExtractHubKey(pnp);
            d.SerialHash = HashUsbSerialCandidate(pnp);
            d.ParentIdPrefixHash = HashParentIdPrefix(pnp);
            var pnpTopology = TryQueryPnpTopologyHashes(pnp);
            d.LocationPathHash = pnpTopology.LocationHash;
            d.LocationInformationHash = pnpTopology.LocationInformationHash;
            d.LocationPathsHash = pnpTopology.LocationPathsHash;
            d.ContainerIdHash = pnpTopology.ContainerIdHash;
            var controllerTopology = TryQueryUsbControllerEvidenceHashes(pnp);
            d.UsbControllerAssociationHash = controllerTopology.ControllerAssociationHash;
            d.UsbHubNameHash = controllerTopology.HubNameHash;
            d.UsbHubPathHash = controllerTopology.HubPathHash;
            d.StableDeviceKey = UsbIdentityHasher.Sha256Hex(
                $"{d.VolumeIdentityHash}|{d.SerialHash}|{d.FriendlyName}|{d.DeviceInstanceIdHash}");
            d.FriendlyLocation = string.IsNullOrWhiteSpace(d.DriveLetter)
                ? "Removable USB (no drive letter yet)"
                : $"Removable disk {d.DriveLetter.TrimEnd('\\')}";
            d.ConfidenceReason = "WMI USBSTOR disk + volume serial hash (if available)";
        }
    }

    private static void LinkDevicesToControllers(List<UsbDeviceInfo> devices, List<UsbControllerInfo> controllers)
    {
        if (controllers.Count == 0)
        {
            return;
        }

        if (controllers.Count == 1)
        {
            var c = controllers[0];
            foreach (var d in devices)
            {
                d.LinkedControllerName = c.Name;
                d.ControllerKey = c.ControllerKey;
            }

            return;
        }

        foreach (var d in devices)
        {
            var matchCtrl = controllers.FirstOrDefault(c => c.InferredSpeed == d.InferredSpeed)
                            ?? controllers.FirstOrDefault(c =>
                                c.InferredSpeed is UsbSpeedClassification.Usb3 or UsbSpeedClassification.UsbC)
                            ?? controllers[0];
            d.LinkedControllerName = matchCtrl.Name;
            d.ControllerKey = matchCtrl.ControllerKey;
        }
    }

    private static void FinalizeStablePortKeys(List<UsbDeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            d.StablePortKey = UsbIdentityHasher.Sha256Hex(
                $"{d.ControllerKey}|{d.DeviceInstanceIdHash}|{d.LocationPathHash}|{d.LocationPathsHash}|{d.UsbHubPathHash}|{d.UsbControllerAssociationHash}");
        }
    }

    private static void ApplyMachineProfile(List<UsbDeviceInfo> devices, UsbMachineProfile? profile, DateTimeOffset generated)
    {
        if (profile is null)
        {
            foreach (var d in devices)
            {
                d.FirstSeenUtc = generated;
                d.LastSeenUtc = generated;
                d.SeenCount = 1;
            }

            return;
        }

        foreach (var d in devices)
        {
            if (string.IsNullOrWhiteSpace(d.StableDeviceKey))
            {
                d.FirstSeenUtc = generated;
                d.LastSeenUtc = generated;
                d.SeenCount = 1;
                continue;
            }

            if (profile.KnownDevicesByStableKey.TryGetValue(d.StableDeviceKey, out var rec))
            {
                d.FirstSeenUtc = rec.FirstSeenUtc;
                d.LastSeenUtc = generated;
                d.SeenCount = rec.SeenCount + 1;
            }
            else
            {
                d.FirstSeenUtc = generated;
                d.LastSeenUtc = generated;
                d.SeenCount = 1;
            }
        }
    }

    private static int ComputeDeviceConfidence(UsbDeviceInfo d)
    {
        var score = 45;
        if (!string.IsNullOrWhiteSpace(d.VolumeIdentityHash))
        {
            score += 25;
        }

        if (!string.IsNullOrWhiteSpace(d.LocationPathHash))
        {
            score += 15;
        }

        if (d.SeenCount >= 3)
        {
            score += 10;
        }

        return Math.Min(95, score);
    }

    private static string? ParentPnpPath(string? pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return null;
        }

        var i = pnp.LastIndexOf('\\');
        return i > 0 ? pnp[..i] : null;
    }

    private static string ExtractHubKey(string? pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return string.Empty;
        }

        foreach (var part in pnp.Split('\\'))
        {
            if (part.Contains("HUB", StringComparison.OrdinalIgnoreCase))
            {
                return UsbIdentityHasher.Sha256Hex(part);
            }
        }

        return string.Empty;
    }

    private static (string LocationHash, string LocationInformationHash, string LocationPathsHash, string ContainerIdHash) TryQueryPnpTopologyHashes(string pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return (string.Empty, string.Empty, string.Empty, string.Empty);
        }

        try
        {
            var esc = pnp.Replace("\\", "\\\\").Replace("'", "''");
            using var searcher =
                new ManagementObjectSearcher($"SELECT * FROM Win32_PnPEntity WHERE PNPDeviceID='{esc}'");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    return (
                        HashProperty(o, "Location"),
                        HashProperty(o, "LocationInformation"),
                        HashProperty(o, "LocationPaths"),
                        HashProperty(o, "ContainerID"));
                }
            }
        }
        catch
        {
            // ignore
        }

        return (string.Empty, string.Empty, string.Empty, string.Empty);
    }

    private static (string ControllerAssociationHash, string HubNameHash, string HubPathHash) TryQueryUsbControllerEvidenceHashes(string pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        try
        {
            var escapedNeedle = pnp.Replace("\\", "\\\\", StringComparison.OrdinalIgnoreCase);
            using var searcher = new ManagementObjectSearcher("SELECT Antecedent,Dependent FROM Win32_USBControllerDevice");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var dependent = Convert.ToString(o["Dependent"], CultureInfo.InvariantCulture) ?? string.Empty;
                    if (dependent.IndexOf(escapedNeedle, StringComparison.OrdinalIgnoreCase) < 0 &&
                        dependent.IndexOf(pnp, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    var antecedent = Convert.ToString(o["Antecedent"], CultureInfo.InvariantCulture) ?? string.Empty;
                    return (
                        string.IsNullOrWhiteSpace(antecedent) ? string.Empty : UsbIdentityHasher.Sha256Hex(antecedent),
                        string.Empty,
                        string.IsNullOrWhiteSpace(dependent) ? string.Empty : UsbIdentityHasher.Sha256Hex(dependent));
                }
            }
        }
        catch
        {
            // best effort
        }

        try
        {
            var parent = ParentPnpPath(pnp);
            if (string.IsNullOrWhiteSpace(parent))
            {
                return (string.Empty, string.Empty, string.Empty);
            }

            var esc = parent.Replace("\\", "\\\\").Replace("'", "''");
            using var searcher =
                new ManagementObjectSearcher($"SELECT Name,DeviceID,PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID='{esc}'");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    return (
                        string.Empty,
                        HashProperty(o, "Name"),
                        HashProperty(o, "PNPDeviceID"));
                }
            }
        }
        catch
        {
            // best effort
        }

        return (string.Empty, string.Empty, string.Empty);
    }

    private static string HashProperty(ManagementObject obj, string propertyName)
    {
        try
        {
            if (obj.Properties[propertyName]?.Value is null)
            {
                return string.Empty;
            }

            var value = obj.Properties[propertyName].Value;
            var text = value is Array values
                ? string.Join("|", values.Cast<object>().Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)))
                : Convert.ToString(value, CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(text) ? string.Empty : UsbIdentityHasher.Sha256Hex(text);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static (string? DriveLetter, int? PartitionNumber) ResolveVolumeForDisk(string diskDeviceId)
    {
        try
        {
            // WMI object paths require backslashes (e.g. \\.\PHYSICALDRIVE3) to be escaped.
            var path = diskDeviceId.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal);
            using var disk = new ManagementObject($"Win32_DiskDrive.DeviceID='{path}'");
            disk.Get();
            (string? DriveLetter, int? PartitionNumber, long SizeBytes, bool IsEfi)? best = null;
            foreach (ManagementObject partition in disk.GetRelated("Win32_DiskPartition"))
            {
                using (partition)
                {
                    var partitionNumber = TryReadInt(partition, "Index");
                    foreach (ManagementObject logical in partition.GetRelated("Win32_LogicalDisk"))
                    {
                        using (logical)
                        {
                            var id = $"{logical["DeviceID"]}";
                            if (string.IsNullOrWhiteSpace(id))
                            {
                                continue;
                            }

                            long sizeBytes = 0;
                            if (logical["Size"] is not null)
                            {
                                long.TryParse(Convert.ToString(logical["Size"], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out sizeBytes);
                            }

                            var label = $"{logical["VolumeName"]}";
                            var isEfi = label.Contains("VTOYEFI", StringComparison.OrdinalIgnoreCase) ||
                                        (sizeBytes > 0 && sizeBytes < 1024L * 1024L * 1024L);
                            if (best is null ||
                                (best.Value.IsEfi && !isEfi) ||
                                (best.Value.IsEfi == isEfi && sizeBytes > best.Value.SizeBytes))
                            {
                                best = (id, partitionNumber, sizeBytes, isEfi);
                            }
                        }
                    }
                }
            }

            if (best is not null)
            {
                return (best.Value.DriveLetter, best.Value.PartitionNumber);
            }
        }
        catch
        {
            // Best effort.
        }

        return (null, null);
    }

    private static (string VolumeName, string FileSystem, string VolumeSerialNumber) TryGetLogicalDiskInfo(string driveLetter)
    {
        try
        {
            var esc = driveLetter.Replace("'", "''");
            using var searcher =
                new ManagementObjectSearcher($"SELECT VolumeName,FileSystem,VolumeSerialNumber FROM Win32_LogicalDisk WHERE DeviceID='{esc}'");
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    return (
                        $"{o["VolumeName"]}".Trim(),
                        $"{o["FileSystem"]}".Trim(),
                        $"{o["VolumeSerialNumber"]}".Trim());
                }
            }
        }
        catch
        {
            // best effort
        }

        return (string.Empty, string.Empty, string.Empty);
    }

    private static string HashUsbSerialCandidate(string? pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return string.Empty;
        }

        var parts = pnp.Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var serial = parts[^1];
        return string.IsNullOrWhiteSpace(serial) ? string.Empty : UsbIdentityHasher.Sha256Hex(serial);
    }

    private static string HashParentIdPrefix(string? pnp)
    {
        if (string.IsNullOrWhiteSpace(pnp))
        {
            return string.Empty;
        }

        var parts = pnp.Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var last = parts[^1];
        var amp = last.IndexOf('&', StringComparison.Ordinal);
        var prefix = amp > 0 ? last[..amp] : last;
        return string.IsNullOrWhiteSpace(prefix) ? string.Empty : UsbIdentityHasher.Sha256Hex(prefix);
    }

    private static int? TryReadInt(ManagementBaseObject obj, string propertyName)
    {
        try
        {
            var value = obj[propertyName];
            if (value is null)
            {
                return null;
            }

            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static UsbSpeedClassification ClassifySpeed(string blob)
    {
        var b = blob.ToUpperInvariant();
        if (b.Contains("USB4", StringComparison.Ordinal) ||
            b.Contains("TYPE-C", StringComparison.Ordinal) ||
            b.Contains("USB-C", StringComparison.Ordinal))
        {
            return UsbSpeedClassification.UsbC;
        }

        if (b.Contains("3.1", StringComparison.Ordinal) ||
            b.Contains("3.2", StringComparison.Ordinal) ||
            b.Contains("310", StringComparison.Ordinal) ||
            b.Contains("HUB30", StringComparison.Ordinal) ||
            b.Contains("USB31", StringComparison.Ordinal) ||
            b.Contains("XHCI", StringComparison.Ordinal))
        {
            return UsbSpeedClassification.Usb3;
        }

        if (b.Contains("2.0", StringComparison.Ordinal) ||
            b.Contains("HUB20", StringComparison.Ordinal) ||
            b.Contains("EHCI", StringComparison.Ordinal) ||
            b.Contains("1.1", StringComparison.Ordinal))
        {
            return UsbSpeedClassification.Usb2;
        }

        return UsbSpeedClassification.Unknown;
    }

    private static string DescribeSpeed(string id, string name, UsbSpeedClassification speed) =>
        speed switch
        {
            UsbSpeedClassification.Usb2 => "Heuristic: USB 2 / EHCI indicators in PnP path.",
            UsbSpeedClassification.Usb3 => "Heuristic: USB 3 / xHCI indicators in PnP path.",
            UsbSpeedClassification.UsbC => "Heuristic: USB4 / Type-C style indicators.",
            _ => "Heuristic: no reliable USB generation markers."
        };
}
