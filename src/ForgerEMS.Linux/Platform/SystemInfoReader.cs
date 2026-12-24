using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ForgerEMS.Linux.Platform;

public sealed record InfoRow(string Label, string Value);

public sealed record InfoSection(string Title, IReadOnlyList<InfoRow> Rows, string EmptyText);

/// <summary>
/// Reads facts from /proc and /sys without root. A value the kernel does not expose is
/// left out; nothing is estimated or filled in.
/// </summary>
public sealed class SystemInfoReader
{
    private readonly string _root;

    public SystemInfoReader(string root = "/") => _root = root;

    public IReadOnlyList<InfoSection> Read() => new[]
    {
        Computer(), Processor(), Battery(), Temperatures(), UsbDevices(), Network()
    };

    public InfoSection Computer()
    {
        var rows = new List<InfoRow>();
        Add(rows, "Maker", Text("sys/class/dmi/id/sys_vendor"));
        Add(rows, "Model", Text("sys/class/dmi/id/product_name"));
        Add(rows, "Firmware", Join(Text("sys/class/dmi/id/bios_version"), Text("sys/class/dmi/id/bios_date")));
        Add(rows, "Boot mode", Directory.Exists(At("sys/firmware/efi")) ? "UEFI" : Directory.Exists(At("sys/firmware")) ? "Legacy BIOS" : null);
        Add(rows, "Secure Boot", SecureBoot());
        Add(rows, "System", OsName());
        Add(rows, "Kernel", Text("proc/sys/kernel/osrelease"));
        Add(rows, "Architecture", RuntimeInformation.OSArchitecture.ToString());
        return new InfoSection("This computer", rows, "Firmware details are not exposed on this system.");
    }

    public InfoSection Processor()
    {
        var rows = new List<InfoRow>();
        var cpu = Lines("proc/cpuinfo").ToList();
        Add(rows, "Processor", cpu.Where(l => l.StartsWith("model name", StringComparison.Ordinal))
            .Select(AfterColon).FirstOrDefault());
        var threads = cpu.Count(l => l.StartsWith("processor", StringComparison.Ordinal));
        Add(rows, "Threads", threads > 0 ? threads.ToString(CultureInfo.CurrentCulture) : null);

        var memory = Lines("proc/meminfo").ToDictionary(l => l.Split(':')[0], AfterColon, StringComparer.Ordinal);
        Add(rows, "Memory", Kilobytes(memory, "MemTotal"));
        Add(rows, "Memory available", Kilobytes(memory, "MemAvailable"));
        return new InfoSection("Processor and memory", rows, "Processor details are not available.");
    }

    public InfoSection Battery()
    {
        var rows = new List<InfoRow>();
        foreach (var battery in Entries("sys/class/power_supply")
                     .Where(path => ReadFile(Path.Combine(path, "type")) == "Battery" &&
                                    ReadFile(Path.Combine(path, "scope")) != "Device"))
        {
            var name = Path.GetFileName(battery);
            Add(rows, name + " charge", Suffix(ReadFile(Path.Combine(battery, "capacity")), "%"));
            Add(rows, name + " status", ReadFile(Path.Combine(battery, "status")));

            var full = Long(battery, "energy_full") ?? Long(battery, "charge_full");
            var design = Long(battery, "energy_full_design") ?? Long(battery, "charge_full_design");
            if (full is > 0 && design is > 0)
            {
                Add(rows, name + " health", $"{Math.Min(100, 100.0 * full.Value / design.Value):0}% of design capacity");
            }

            var cycles = Long(battery, "cycle_count");
            Add(rows, name + " cycles", cycles is > 0 ? cycles.Value.ToString(CultureInfo.CurrentCulture) : null);
        }

        return new InfoSection("Battery", rows, "No battery detected.");
    }

    public InfoSection Temperatures()
    {
        var rows = new List<InfoRow>();
        foreach (var monitor in Entries("sys/class/hwmon"))
        {
            var name = ReadFile(Path.Combine(monitor, "name")) ?? Path.GetFileName(monitor);
            foreach (var input in Files(monitor, "temp*_input"))
            {
                var label = ReadFile(input.Replace("_input", "_label", StringComparison.Ordinal));
                if (long.TryParse(ReadFile(input), out var milli) && milli > 0)
                {
                    Add(rows, label is null ? name : $"{name}: {label}", $"{milli / 1000.0:0.#} °C");
                }
            }
        }

        return new InfoSection("Temperatures", rows, "No temperature sensors are exposed by the kernel.");
    }

    /// <summary>Negotiated link speed per USB device: a slow value points at the port or cable.</summary>
    public InfoSection UsbDevices()
    {
        var rows = new List<InfoRow>();
        foreach (var device in Entries("sys/bus/usb/devices").Order(StringComparer.Ordinal))
        {
            var port = Path.GetFileName(device);
            var product = ReadFile(Path.Combine(device, "product"));
            var speed = ReadFile(Path.Combine(device, "speed"));
            if (port.StartsWith("usb", StringComparison.Ordinal) || port.Contains(':') || product is null || speed is null)
            {
                continue;
            }

            var version = ReadFile(Path.Combine(device, "version"))?.Trim();
            Add(rows, product, $"Port {port} · {DescribeSpeed(speed)}" + (version is null ? "" : $" · USB {version} device"));
        }

        return new InfoSection("USB devices and link speed", rows, "No USB devices detected.");
    }

    public InfoSection Network()
    {
        var rows = new List<InfoRow>();
        foreach (var adapter in Entries("sys/class/net").Where(p => Path.GetFileName(p) != "lo").Order(StringComparer.Ordinal))
        {
            var state = ReadFile(Path.Combine(adapter, "operstate")) ?? "unknown";
            var kind = Directory.Exists(Path.Combine(adapter, "wireless")) ? "Wireless" : "Network";
            Add(rows, Path.GetFileName(adapter), $"{kind} · {state}");
        }

        return new InfoSection("Network adapters", rows, "No network adapters detected.");
    }

    internal static string DescribeSpeed(string megabits) => megabits switch
    {
        "1.5" => "1.5 Mb/s (Low speed)",
        "12" => "12 Mb/s (Full speed)",
        "480" => "480 Mb/s (USB 2.0)",
        "5000" => "5 Gb/s",
        "10000" => "10 Gb/s",
        "20000" => "20 Gb/s",
        "40000" => "40 Gb/s",
        _ => megabits + " Mb/s"
    };

    private string? SecureBoot()
    {
        var variable = Files(At("sys/firmware/efi/efivars"), "SecureBoot-*").FirstOrDefault();
        if (variable is null)
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(variable);
            return bytes.Length < 5 ? null : bytes[4] == 1 ? "On" : "Off";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? OsName() => Lines("etc/os-release")
        .Where(l => l.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
        .Select(l => l["PRETTY_NAME=".Length..].Trim('"'))
        .FirstOrDefault();

    private string At(string relative) => Path.Combine(_root, relative);

    private string? Text(string relative) => ReadFile(At(relative));

    private static string? ReadFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var text = File.ReadAllText(path).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private IEnumerable<string> Lines(string relative)
    {
        var text = Text(relative);
        return text is null ? Enumerable.Empty<string>() : text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private IEnumerable<string> Entries(string relative)
    {
        var path = At(relative);
        return Directory.Exists(path) ? Directory.EnumerateFileSystemEntries(path) : Enumerable.Empty<string>();
    }

    private static IEnumerable<string> Files(string directory, string pattern)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetFiles(directory, pattern) : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private long? Long(string directory, string file) =>
        long.TryParse(ReadFile(Path.Combine(directory, file)), out var value) ? value : null;

    private static string AfterColon(string line) => line[(line.IndexOf(':') + 1)..].Trim();

    private static string? Kilobytes(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var raw) && long.TryParse(raw.Split(' ')[0], out var kb)
            ? $"{kb / 1048576.0:0.0} GB"
            : null;

    private static string? Suffix(string? value, string suffix) => value is null ? null : value + suffix;

    private static string? Join(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first} ({second})";

    private static void Add(ICollection<InfoRow> rows, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            rows.Add(new InfoRow(label, value));
        }
    }
}
