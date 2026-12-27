using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text;

namespace VentoyToolkitSetup.Wpf.Services;

public sealed record LiveHardwareSnapshotResult(
    SystemProfile Profile,
    string BiosSummary,
    IReadOnlyList<string> ProblemDevices,
    DateTimeOffset CollectedAtUtc);

/// <summary>
/// Fast, strictly read-only local Windows WMI hardware &amp; installed-driver snapshot for Driver Hub.
/// Never installs, modifies, removes, or downloads drivers and requires no administrator elevation.
/// </summary>
public static class LiveHardwareSnapshotService
{
    public static LiveHardwareSnapshotResult? CollectReadOnly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var manufacturer = "Unknown";
            var model = "Unknown";
            double? totalRamGb = null;

            using (var cs = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem"))
            {
                foreach (ManagementObject o in cs.Get())
                {
                    using (o)
                    {
                        var mfg = $"{o["Manufacturer"]}".Trim();
                        var mdl = $"{o["Model"]}".Trim();
                        if (!string.IsNullOrWhiteSpace(mfg)) manufacturer = mfg;
                        if (!string.IsNullOrWhiteSpace(mdl)) model = mdl;
                        if (o["TotalPhysicalMemory"] is not null &&
                            double.TryParse(Convert.ToString(o["TotalPhysicalMemory"], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var bytes) &&
                            bytes > 0)
                        {
                            totalRamGb = Math.Round(bytes / (1024d * 1024d * 1024d), 1);
                        }

                        break;
                    }
                }
            }

            var biosSummary = string.Empty;
            using (var bios = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
            {
                foreach (ManagementObject o in bios.Get())
                {
                    using (o)
                    {
                        var ver = $"{o["SMBIOSBIOSVersion"]}".Trim();
                        var rawDate = $"{o["ReleaseDate"]}".Trim();
                        var dateFormatted = rawDate.Length >= 8
                            ? $"{rawDate[..4]}-{rawDate[4..6]}-{rawDate[6..8]}"
                            : string.Empty;
                        biosSummary = string.IsNullOrWhiteSpace(ver)
                            ? string.Empty
                            : (string.IsNullOrWhiteSpace(dateFormatted) ? ver : $"{ver} ({dateFormatted})");
                        break;
                    }
                }
            }

            var cpu = "Unknown CPU";
            int? cpuCores = null;
            int? cpuThreads = null;
            using (var proc = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
            {
                foreach (ManagementObject o in proc.Get())
                {
                    using (o)
                    {
                        var name = $"{o["Name"]}".Trim();
                        if (!string.IsNullOrWhiteSpace(name)) cpu = name;
                        if (o["NumberOfCores"] is not null && int.TryParse(Convert.ToString(o["NumberOfCores"], CultureInfo.InvariantCulture), out var c)) cpuCores = c;
                        if (o["NumberOfLogicalProcessors"] is not null && int.TryParse(Convert.ToString(o["NumberOfLogicalProcessors"], CultureInfo.InvariantCulture), out var t)) cpuThreads = t;
                        break;
                    }
                }
            }

            var osCaption = "Windows";
            var osVersion = string.Empty;
            using (var os = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem"))
            {
                foreach (ManagementObject o in os.Get())
                {
                    using (o)
                    {
                        var cap = $"{o["Caption"]}".Trim();
                        var ver = $"{o["Version"]}".Trim();
                        if (!string.IsNullOrWhiteSpace(cap)) osCaption = cap;
                        if (!string.IsNullOrWhiteSpace(ver)) osVersion = ver;
                        break;
                    }
                }
            }

            var gpus = new List<SystemGpuProfile>();
            using (var gpuSearcher = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
            {
                foreach (ManagementObject o in gpuSearcher.Get())
                {
                    using (o)
                    {
                        var name = $"{o["Name"]}".Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        var driverVer = $"{o["DriverVersion"]}".Trim();
                        gpus.Add(new SystemGpuProfile
                        {
                            Name = name,
                            DriverVersion = string.IsNullOrWhiteSpace(driverVer) ? "UNKNOWN" : driverVer
                        });
                    }
                }
            }

            var activeNetAdapters = new List<string>();
            using (var netSearcher = new ManagementObjectSearcher("SELECT Name, NetConnectionStatus, PhysicalAdapter FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE"))
            {
                foreach (ManagementObject o in netSearcher.Get())
                {
                    using (o)
                    {
                        var name = $"{o["Name"]}".Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        var connected = o["NetConnectionStatus"] is not null &&
                                        int.TryParse(Convert.ToString(o["NetConnectionStatus"], CultureInfo.InvariantCulture), out var st) &&
                                        st == 2;
                        if (connected)
                        {
                            activeNetAdapters.Add(name);
                        }
                    }
                }
            }

            // Strictly read-only Device Manager error / missing-driver check (ConfigManagerErrorCode != 0).
            var problemDevices = new List<string>();
            using (var pnpSearcher = new ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
            {
                foreach (ManagementObject o in pnpSearcher.Get())
                {
                    using (o)
                    {
                        var name = $"{o["Name"]}".Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        var code = o["ConfigManagerErrorCode"] is not null &&
                                   int.TryParse(Convert.ToString(o["ConfigManagerErrorCode"], CultureInfo.InvariantCulture), out var c)
                            ? c
                            : -1;
                        // Code 22 = manually disabled by user; report clearly distinct from driver errors (Code 1/10/28/31/43).
                        var codeNote = code switch
                        {
                            1 => "not configured (Code 1)",
                            10 => "failed to start (Code 10)",
                            22 => "disabled (Code 22)",
                            28 => "driver missing (Code 28)",
                            31 => "driver load failed (Code 31)",
                            43 => "reported problem (Code 43)",
                            > 0 => $"Code {code}",
                            _ => "needs attention"
                        };
                        problemDevices.Add($"{name} — {codeNote}");
                    }
                }
            }

            var osDisplay = string.IsNullOrWhiteSpace(osVersion) ? osCaption : $"{osCaption} ({osVersion})";
            var netSummary = activeNetAdapters.Count > 0
                ? string.Join(", ", activeNetAdapters.Take(2))
                : "No active physical network link detected";

            var profile = new SystemProfile
            {
                Manufacturer = manufacturer,
                Model = model,
                OperatingSystem = osDisplay,
                OsBuild = string.IsNullOrWhiteSpace(osVersion) ? "UNKNOWN" : osVersion,
                Cpu = cpu,
                CpuCores = cpuCores,
                CpuThreads = cpuThreads,
                RamTotal = totalRamGb.HasValue ? $"{totalRamGb.Value.ToString("0.#", CultureInfo.InvariantCulture)} GB" : "Unknown",
                RamTotalGb = totalRamGb,
                Gpus = gpus,
                NetworkStatus = netSummary,
                ObviousProblems = problemDevices
            };

            return new LiveHardwareSnapshotResult(profile, biosSummary, problemDevices, DateTimeOffset.UtcNow);
        }
        catch
        {
            return null;
        }
    }

    public static string FormatDriverHubSummary(LiveHardwareSnapshotResult snapshot)
    {
        var sb = new StringBuilder();
        var profile = snapshot.Profile;
        var oemLine = $"OEM: {profile.Manufacturer} {profile.Model}".Trim();
        if (!string.IsNullOrWhiteSpace(snapshot.BiosSummary))
        {
            oemLine += $" · BIOS {snapshot.BiosSummary}";
        }

        sb.AppendLine(oemLine);
        var ramPart = !string.IsNullOrWhiteSpace(profile.RamTotal) && !profile.RamTotal.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            ? $" · {profile.RamTotal} RAM"
            : string.Empty;
        sb.AppendLine($"CPU: {profile.Cpu}{ramPart}");

        if (profile.Gpus.Count == 0)
        {
            sb.AppendLine("GPU: unknown");
        }
        else
        {
            var gpuDisplay = profile.Gpus.Take(2).Select(g =>
                string.IsNullOrWhiteSpace(g.DriverVersion) || g.DriverVersion.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    ? g.Name
                    : $"{g.Name} [driver {g.DriverVersion}]");
            sb.AppendLine("GPU: " + string.Join("; ", gpuDisplay));
        }

        sb.AppendLine($"OS: {profile.OperatingSystem}");

        var activeErrors = snapshot.ProblemDevices
            .Where(d => !d.Contains("disabled (Code 22)", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (activeErrors.Length > 0)
        {
            sb.AppendLine("Device attention: " + string.Join("; ", activeErrors.Take(2)));
        }
        else if (snapshot.ProblemDevices.Count > 0)
        {
            sb.AppendLine($"Device status: no active driver errors ({snapshot.ProblemDevices.Count} manually disabled)");
        }
        else
        {
            sb.AppendLine("Device status: no Device Manager driver errors detected");
        }

        sb.Append($"Live read-only snapshot · {snapshot.CollectedAtUtc.ToLocalTime():g}");
        return sb.ToString();
    }
}
