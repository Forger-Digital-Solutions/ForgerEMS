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
    [GeneratedRegex(@"(?i)((?:Bearer|Basic)\s+)[A-Za-z0-9._\-+/=]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeaderTokenPattern();

    [GeneratedRegex(@"(?i)\b(sk-(?:ant-)?[A-Za-z0-9\-_]{10,}|gh[pousr]_[A-Za-z0-9]{12,}|AIza[0-9A-Za-z\-_]{20,}|AKIA[0-9A-Z]{16})\b", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPattern();

    [GeneratedRegex(@"(?i)((?:api[_-]?key|token|secret|password)\s*[:=]\s*[""']?)([^""'\s,;]{6,})", RegexOptions.CultureInvariant)]
    private static partial Regex GenericSecretPattern();

    [GeneratedRegex(@"(?i)([?&](?:token|key|api_key|apikey|sig|signature|secret|auth|access_token)=)([^&\s""'<>]+)", RegexOptions.CultureInvariant)]
    private static partial Regex QuerySecretPattern();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?i)\b(SERIAL|SERVICE\s*TAG|S/N)([:\s]+)([A-Z0-9][A-Z0-9\-_.]{4,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex SerialPattern();

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateKeyBlockPattern();

    public static SupportBundleExportResult Export(
        LinuxPaths paths,
        SystemInfoReader systemInfo,
        string? outputDirectory = null)
    {
        string? tempPath = null;
        var ownsTemp = false;
        try
        {
            var destinationDir = string.IsNullOrWhiteSpace(outputDirectory)
                ? Path.Combine(paths.StateDirectory, "support-bundles")
                : outputDirectory;
            if (HasLink(destinationDir))
            {
                return new SupportBundleExportResult(false, string.Empty,
                    "Could not export support bundle: output folder is a symbolic link.");
            }

            Directory.CreateDirectory(destinationDir);

            var bundlePath = ResolveUniqueBundlePath(destinationDir);
            tempPath = bundlePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(bundlePath) ||
                VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(tempPath))
            {
                return new SupportBundleExportResult(false, string.Empty,
                    "Could not export support bundle: target file path is a symbolic link.");
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var user = Environment.UserName;
            var host = Environment.MachineName;

            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(tempPath, options))
            {
                ownsTemp = true;
                using var archive = new ZipArchive(output, ZipArchiveMode.Create);
                WriteEntry(archive, "README.txt",
                    $"""
                    ForgerEMS Linux Support Bundle
                    Generated UTC: {DateTimeOffset.UtcNow:O}
                    Version: {AppReleaseInfo.DisplayVersion}

                    Contents:
                    - version.txt: Application version, runtime, and OS summary.
                    - system-summary.txt: Process architecture and available processor count.
                    - forgerems.log: Application log with home paths, username, hostname, emails, serials, and token patterns redacted.
                    - Preferences and device inventories are excluded. Logs over 2 MiB are omitted.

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

                WriteEntry(archive, "system-summary.txt",
                    $"Process: {RuntimeInformation.ProcessArchitecture}, processors: {Environment.ProcessorCount}");

                if (File.Exists(paths.LogFile) && !HasLink(paths.LogFile))
                {
                    using var input = File.Open(paths.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (input.Length <= 2 * 1024 * 1024)
                    {
                        var bytes = new byte[(int)input.Length];
                        input.ReadExactly(bytes);
                        WriteEntry(archive, "forgerems.log", Redact(Encoding.UTF8.GetString(bytes), home, user, host));
                    }
                }
            }

            File.Move(tempPath, bundlePath, overwrite: false);
            tempPath = null;

            return new SupportBundleExportResult(
                true,
                bundlePath,
                $"Support bundle exported (redacted): {bundlePath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException)
        {
            if (ownsTemp && !string.IsNullOrEmpty(tempPath))
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup of incomplete temporary archive.
                }
            }

            return new SupportBundleExportResult(false, string.Empty, "Could not export support bundle: " + ex.Message);
        }
    }

    private static bool HasLink(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if (VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(current)) return true;
        return false;
    }

    private static string ResolveUniqueBundlePath(string destinationDir)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var suffix = attempt == 0 ? string.Empty : $"-{attempt}";
            var candidate = Path.Combine(destinationDir, $"forgerems-support-linux-{stamp}{suffix}.zip");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) &&
                !VentoyToolkitSetup.Wpf.Models.UsbTargetSafety.IsLinkOrReparsePoint(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(destinationDir, $"forgerems-support-linux-{stamp}-{Guid.NewGuid():N}.zip");
    }

    public static string Redact(string text, string? homePath, string? userName, string? hostName)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = PrivateKeyBlockPattern().Replace(text, "<private-key-redacted>");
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

        // Quoted JSON values may contain spaces, escaped quotes and short secrets.
        result = Regex.Replace(result, @"(?i)""(?:password|api[_-]?key|access_token|token|secret|authorization)""\s*:\s*""(?:\\.|[^""\\])*""",
            "<redacted>", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        result = AuthHeaderTokenPattern().Replace(result, "$1<redacted>");
        result = ApiKeyPattern().Replace(result, "<redacted>");
        result = QuerySecretPattern().Replace(result, "$1<redacted>");
        result = GenericSecretPattern().Replace(result, "$1<redacted>");
        result = EmailPattern().Replace(result, "<email-redacted>");
        result = SerialPattern().Replace(result, "$1$2<id-redacted>");
        return result;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
