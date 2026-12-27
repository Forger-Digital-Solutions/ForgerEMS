#pragma warning disable CA1305 // Locale-sensitive calls; text is diagnostic/UI output
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using VentoyToolkitSetup.Wpf.Configuration;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace VentoyToolkitSetup.Wpf.Services;

/// <summary>Creates a redacted ZIP support bundle for email to support (no API keys in clear text).</summary>
public static class SupportBundleExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static bool TryCreateSupportBundle(
        string zipPath,
        IAppRuntimeService runtime,
        string? usbRootForManagedJson,
        string updateDiagnosticsSummary,
        string configHealthSummary,
        out string? error,
        DrForgeSupportBundleArtifacts? drForgeArtifacts = null)
    {
        error = null;
        try
        {
            if (string.IsNullOrWhiteSpace(zipPath))
            {
                error = "ZIP path was empty.";
                return false;
            }

            var dir = Path.GetDirectoryName(Path.GetFullPath(zipPath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(zipPath))
            {
                error = "Choose a new ZIP name. Existing files are never overwritten.";
                return false;
            }

            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            AddReadme(zip);
            AddHeader(zip, runtime);
            AddRedactedString(zip, "redacted/update-check-diagnostics.txt", updateDiagnosticsSummary);
            AddRedactedString(zip, "redacted/config-health-summary.txt", configHealthSummary);

            AddRedactedFileIfExists(zip, "runtime/session-latest.log", runtime.SessionLogPath);

            foreach (var (name, path) in CollectRuntimeLogPairs(runtime.LogsRoot))
            {
                AddRedactedFileIfExists(zip, name, path);
            }

            foreach (var (name, path) in CollectLocalAppLogPairs())
            {
                AddRedactedFileIfExists(zip, name, path);
            }

            // An attached USB and hardware caches are not trusted support inputs.
            AddDrForgeArtifacts(zip, runtime, drForgeArtifacts);

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void AddReadme(ZipArchive zip)
    {
        AddPlain(zip, "README.txt",
            """
            ForgerEMS support bundle (redacted)
            ------------------------------------
            This ZIP is meant for troubleshooting with Forger Digital Solutions.

            What is included (when available on this PC):
            - App version header
            - Redacted runtime session log and recent runtime logs
            - Redacted shared logs under %LOCALAPPDATA%\ForgerEMS\logs (startup, diagnostics, intelligence)
            - Runtime, OS and architecture, without a hardware inventory
            - Dr. Forge intake report/archive files only when explicitly included from the app
            - No files from the USB, device caches or system inventory
            - Update-check diagnostics and configuration health summaries from the app

            Redaction:
            - Private paths may appear as [REDACTED_PRIVATE_PATH] where the redactor applies.
            - API keys and tokens are not exported from environment variables.
            - Review before sharing. Reports may include hardware details, network adapter data, USB device details, provider status, and diagnostic notes.

            Where to send:
            ForgerDigitalSolutions@outlook.com

            Do not email passwords, product keys, API keys, tokens, private documents, sensitive personal files, or full disk images.
            """);
    }

    private static void AddHeader(ZipArchive zip, IAppRuntimeService runtime)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ForgerEMS support bundle metadata");
        sb.AppendLine($"GeneratedUtc: {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"AppVersion: {AppReleaseInfo.Version}");
        sb.AppendLine($"DisplayVersion: {AppReleaseInfo.DisplayVersion}");
        sb.AppendLine($"FORGEREMS_RELEASE_CHANNEL: {ForgerEmsEnvironmentConfiguration.ReleaseChannel}");
        sb.AppendLine($"UpdateSource: {ForgerEmsEnvironmentConfiguration.GitHubOwner}/{ForgerEmsEnvironmentConfiguration.GitHubRepo}");
        sb.AppendLine($"TelemetryEnabled(env): {ForgerEmsEnvironmentConfiguration.TelemetryEnabled}");
        sb.AppendLine($"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
        sb.AppendLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Architecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        AddPlain(zip, "bundle-metadata.txt", sb.ToString());
    }

    private static void AddDrForgeArtifacts(
        ZipArchive zip,
        IAppRuntimeService runtime,
        DrForgeSupportBundleArtifacts? artifacts)
    {
        if (artifacts is not { Include: true })
        {
            return;
        }

        var reportsRoot = Path.Combine(runtime.RuntimeRoot, "reports", "drforge");

        if (IsExistingPathUnderRoot(artifacts.ReportPath, reportsRoot, expectDirectory: false))
        {
            AddRedactedFileIfExists(zip, "reports/drforge/intake-report.json", artifacts.ReportPath);
        }

        if (!IsExistingPathUnderRoot(artifacts.ArchiveDirectory, reportsRoot, expectDirectory: true))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(artifacts.ArchiveDirectory!, "*", SearchOption.TopDirectoryOnly)
                     .Where(IsAllowedDrForgeArchiveFile)
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                     .Take(8))
        {
            AddRedactedFileIfExists(zip, "reports/drforge/archive/" + SanitizeEntryFileName(Path.GetFileName(file)), file);
        }
    }

    private static bool IsAllowedDrForgeArchiveFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("report.json", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("report.md", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("README.txt", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("snapshot.json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExistingPathUnderRoot(string? path, string root, bool expectDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullRoot = Path.GetFullPath(root);
            var exists = expectDirectory ? Directory.Exists(fullPath) : File.Exists(fullPath);
            return exists && DrForgeCliManifestReader.IsPathInside(fullPath, fullRoot);
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<(string EntryName, string Path)> CollectRuntimeLogPairs(string logsRoot)
    {
        if (!Directory.Exists(logsRoot))
        {
            yield break;
        }

        var files = Directory.EnumerateFiles(logsRoot, "*.log", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(8)
            .ToList();

        var i = 0;
        foreach (var f in files)
        {
            i++;
            yield return ($"runtime/logs/{i:00}-{SanitizeEntryFileName(f.Name)}", f.FullName);
        }
    }

    private static IEnumerable<(string EntryName, string Path)> CollectLocalAppLogPairs()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            yield break;
        }

        var logs = Path.Combine(root, "ForgerEMS", "logs");
        if (!Directory.Exists(logs))
        {
            yield break;
        }

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "startup.log",
            "diagnostics.log",
            "system-intelligence.log",
            "usb-intelligence.log"
        };

        foreach (var name in wanted)
        {
            var p = Path.Combine(logs, name);
            if (File.Exists(p))
            {
                yield return ($"localappdata-logs/{SanitizeEntryFileName(name)}", p);
            }
        }
    }

    private static string SanitizeEntryFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "file.log" : name;
    }

    private static void AddPlain(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
        using var w = new StreamWriter(entry.Open(), Utf8NoBom);
        w.Write(text);
    }

    private static void AddRedactedString(ZipArchive zip, string entryName, string? text)
    {
        var body = DiagnosticRedactor.Redact(text ?? string.Empty, enabled: true);
        AddPlain(zip, entryName, body);
    }

    private static void AddRedactedFileIfExists(ZipArchive zip, string entryName, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        string raw;
        try
        {
            var file = new FileInfo(path);
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return;
            for (var parent = file.Directory; parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return;
            const int limit = 2 * 1024 * 1024;
            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > limit) return;
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            raw = Utf8NoBom.GetString(bytes);
        }
        catch
        {
            return;
        }

        AddRedactedString(zip, entryName, raw);
    }
}

public sealed record DrForgeSupportBundleArtifacts(
    bool Include,
    string? ReportPath,
    string? ArchiveDirectory);
