using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace ForgerEMS.Linux.Platform;

public sealed record SupportBundleExportResult(bool Succeeded, string BundlePath, string Message);

/// <summary>
/// Exports a local-only, redacted ZIP support bundle for ForgerEMS on Linux.
/// Redacts home directory paths, username, hostname, and obvious token/key patterns before writing.
/// </summary>
public static partial class SupportBundleExporter
{
    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9._\-]{12,}", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenPattern();

    [GeneratedRegex(@"(?i)\b(sk-[A-Za-z0-9]{10,}|gh[pousr]_[A-Za-z0-9]{12,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPattern();

    [GeneratedRegex(@"(?i)((?:api[_-]?key|token|secret|password)\s*[:=]\s*[""']?)([^""'\s,;]{6,})", RegexOptions.CultureInvariant)]
    private static partial Regex GenericSecretPattern();

    public static SupportBundleExportResult Export(
        LinuxPaths paths,
        SystemInfoReader systemInfo,
        string? outputDirectory = null)
    {
        try
        {
            var destinationDir = string.IsNullOrWhiteSpace(outputDirectory)
                ? Path.Combine(paths.StateDirectory, "support-bundles")
                : outputDirectory;
            Directory.CreateDirectory(destinationDir);

            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var bundlePath = Path.Combine(destinationDir, $"forgerems-support-linux-{stamp}.zip");

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var user = Environment.UserName;
            var host = Environment.MachineName;

            using (var archive = ZipFile.Open(bundlePath, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "README.txt",
                    $"""
                    ForgerEMS Linux Support Bundle
                    Generated UTC: {DateTimeOffset.UtcNow:O}
                    Version: {AppReleaseInfo.DisplayVersion}

                    Contents:
                    - version.txt: Application version, runtime, and OS summary.
                    - system-summary.txt: Local hardware summary (serial numbers omitted).
                    - forgerems.log: Application log with home paths, username, hostname, and token patterns redacted.
                    - preferences.json: Saved preferences with home paths and username redacted.

                    Review the contents before emailing or attaching to an issue report.
                    """);

                WriteEntry(archive, "version.txt",
                    $"""
                    Product: {AppReleaseInfo.DisplayVersion}
                    Version: {AppReleaseInfo.Version}
                    OS: {RuntimeInformation.OSDescription}
                    Architecture: {RuntimeInformation.OSArchitecture}
                    Runtime: {RuntimeInformation.FrameworkDescription}
                    """);

                var systemText = new StringBuilder();
                foreach (var section in systemInfo.Read())
                {
                    systemText.AppendLine(section.Title);
                    if (section.Rows.Count == 0)
                    {
                        systemText.Append("  ").AppendLine(section.EmptyText);
                    }

                    foreach (var row in section.Rows)
                    {
                        systemText.Append("  ").Append(row.Label).Append(": ").AppendLine(row.Value);
                    }
                }

                WriteEntry(archive, "system-summary.txt", Redact(systemText.ToString(), home, user, host));

                if (File.Exists(paths.LogFile))
                {
                    WriteEntry(archive, "forgerems.log", Redact(File.ReadAllText(paths.LogFile), home, user, host));
                }

                if (File.Exists(paths.PreferencesFile))
                {
                    WriteEntry(archive, "preferences.json", Redact(File.ReadAllText(paths.PreferencesFile), home, user, host));
                }
            }

            return new SupportBundleExportResult(
                true,
                bundlePath,
                $"Support bundle exported (redacted): {bundlePath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new SupportBundleExportResult(false, string.Empty, "Could not export support bundle: " + ex.Message);
        }
    }

    public static string Redact(string text, string? homePath, string? userName, string? hostName)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        if (!string.IsNullOrWhiteSpace(homePath) && homePath.Length > 1)
        {
            result = result.Replace(homePath.TrimEnd('/'), "~", StringComparison.Ordinal);
        }

        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
        {
            result = Regex.Replace(result, $@"(?<![A-Za-z0-9]){Regex.Escape(userName)}(?![A-Za-z0-9])", "<user>", RegexOptions.IgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(hostName) && hostName.Length >= 3)
        {
            result = Regex.Replace(result, $@"(?<![A-Za-z0-9]){Regex.Escape(hostName)}(?![A-Za-z0-9])", "<host>", RegexOptions.IgnoreCase);
        }

        result = BearerTokenPattern().Replace(result, "$1<redacted>");
        result = ApiKeyPattern().Replace(result, "<redacted>");
        result = GenericSecretPattern().Replace(result, "$1<redacted>");
        return result;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
