using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Wpf.Services.Resources;

using ForgerEMS.Core.Rebuild;

namespace ForgerEMS.Core.Toolkit;

public sealed record ToolkitBuildResult(
    int FoldersCreated,
    int ReadmesWritten,
    int ShortcutsWritten,
    IReadOnlyList<string> Errors);

public enum ManagedDownloadOutcome
{
    Downloaded,
    AlreadyPresent,

    /// <summary>The vendor offers no verifiable download; a shortcut to the official page was added.</summary>
    ManualStepRequired,
    Failed
}

public sealed record ManagedDownloadReport(ToolkitItem Item, ManagedDownloadOutcome Outcome, string Detail);

/// <summary>
/// Writes a toolkit layout to a folder. It only adds: nothing is formatted, deleted or
/// overwritten.
/// </summary>
public static class ToolkitBuilder
{
    public static ToolkitBuildResult BuildLayout(
        ToolkitManifest manifest,
        string root,
        IReadOnlyCollection<string> categories,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"The toolkit folder does not exist: {root}");
        }

        bool Included(string category) => categories.Contains(category, StringComparer.OrdinalIgnoreCase);

        var folders = 0;
        var readmes = 0;
        var shortcuts = 0;
        var errors = new List<string>();

        foreach (var seed in manifest.SeedDirectories.Where(s => Included(ToolkitCategories.Resolve("", s, "", ""))))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempt(seed, path =>
            {
                if (Directory.Exists(path)) return;
                Directory.CreateDirectory(path);
                folders++;
            });
        }

        foreach (var readme in manifest.Readmes.Where(r => Included(r.CategoryId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(readme.Destination.Replace('\\', '/'));
            if (!extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Refused to write non-text readme: {readme.Destination}");
                continue;
            }

            Attempt(readme.Destination, path =>
            {
                if (File.Exists(path)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, readme.Body, new UTF8Encoding(false));
                readmes++;
            });
        }

        foreach (var item in manifest.Items.Where(i => i.Kind == ToolkitItemKind.VendorShortcut && Included(i.CategoryId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempt(item.Destination, path =>
            {
                if (WriteShortcut(path, item.Url)) shortcuts++;
            });
        }

        return new ToolkitBuildResult(folders, readmes, shortcuts, errors);

        void Attempt(string relative, Action<string> write)
        {
            if (!ToolkitPaths.TryResolve(root, relative, out var path, out var error))
            {
                errors.Add(error);
                return;
            }

            try
            {
                write(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{relative}: {ex.Message}");
            }
        }
    }

    /// <summary>Writes a Windows/Linux readable .url shortcut. Existing files are kept.</summary>
    public static bool WriteShortcut(string path, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"Only https shortcuts are written: {url}");
        }

        if (File.Exists(path))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"[InternetShortcut]\r\nURL={uri.AbsoluteUri}\r\n", Encoding.ASCII);
        return true;
    }
}

/// <summary>Downloads managed files through the shared verified pipeline.</summary>
public sealed class ManagedToolkitDownloader
{
    private readonly ResourceCheckService _resources;
    private readonly ArtifactDownloadService _downloads;
    private readonly VerificationStore _records;

    public ManagedToolkitDownloader(
        ResourceCheckService resources,
        ArtifactDownloadService downloads,
        VerificationStore records)
    {
        _resources = resources;
        _downloads = downloads;
        _records = records;
    }

    public async Task<ManagedDownloadReport> DownloadAsync(
        ToolkitItem item,
        string root,
        CancellationToken cancellationToken = default)
    {
        if (!ToolkitPaths.TryResolve(root, item.Destination, out var destination, out var error))
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, error);
        }

        if (File.Exists(destination))
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.AlreadyPresent,
                "Already on the drive. Use Full verify to check it.");
        }

        var resolutions = await _resources.CheckAsync(
            new ResourceCheckRequest { ResourceIds = new[] { item.ResourceId } },
            cancellationToken).ConfigureAwait(false);
        var resolution = resolutions.Count > 0 ? resolutions[0] : null;

        if (resolution is null || resolution.State == ResourceResolutionState.RequiresUserAction)
        {
            return ManualStep(item, root, resolution?.Reason ?? "No verified download source is listed for this item.");
        }

        if (!resolution.IsDownloadEligible)
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                resolution.Reason ?? "The download could not be verified, so nothing was downloaded.");
        }

        var staging = Path.Combine(root, "_downloads", "staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            var result = await _downloads.DownloadAsync(
                new ArtifactDownloadService.ArtifactDownloadRequest
                {
                    RequestedId = item.ResourceId,
                    Version = resolution.Version ?? string.Empty,
                    Source = resolution.Descriptor.SourceUri,
                    ArtifactUri = new Uri(resolution.ArtifactUri!),
                    ExpectedSha256 = resolution.ExpectedSha256!,
                    ExpectedSizeBytes = resolution.SizeBytes,
                    AllowedHosts = AllowedHosts(resolution.Descriptor)
                },
                staging,
                cancellationToken).ConfigureAwait(false);

            if (!result.VerifiedArtifactPresent)
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed,
                    result.Reason ?? result.State.ToString());
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(result.FinalPath!, destination, overwrite: false);
            _records.Save(root, item.Destination,
                VerificationRecord.For(new FileInfo(destination), result.ActualSha256!.ToLowerInvariant()));
            // Recorded on the drive too, so Windows and Linux both know ForgerEMS put it there.
            var ledger = OwnedFileLedger.Load(root);
            ledger.Record(item.Destination, destination, result.ActualSha256!);
            ledger.Save();

            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Downloaded,
                $"Version {resolution.Version ?? "current"}, SHA-256 verified");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UriFormatException)
        {
            return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, ex.Message);
        }
        finally
        {
            TryDelete(staging);
        }
    }

    private static ManagedDownloadReport ManualStep(ToolkitItem item, string root, string reason)
    {
        var folder = item.Destination.Contains('\\') ? item.Destination[..item.Destination.LastIndexOf('\\')] + "\\" : "";
        var safeName = string.Concat(item.Name.Select(c => "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim();
        if (ToolkitPaths.TryResolve(root, folder + "DOWNLOAD - " + safeName + ".url", out var shortcut, out _))
        {
            try
            {
                ToolkitBuilder.WriteShortcut(shortcut, item.Url);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new ManagedDownloadReport(item, ManagedDownloadOutcome.Failed, ex.Message);
            }
        }

        return new ManagedDownloadReport(item, ManagedDownloadOutcome.ManualStepRequired, reason);
    }

    private static List<string> AllowedHosts(ResourceDescriptor descriptor)
    {
        var hosts = new List<string>(descriptor.AllowedHosts);
        foreach (var value in new[] { descriptor.SourceUri, descriptor.BaseUrl })
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                hosts.Add(uri.Host);
            }
        }

        return hosts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover staging folders are harmless and removed on the next build.
        }
    }
}
