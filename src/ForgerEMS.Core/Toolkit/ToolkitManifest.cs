using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ForgerEMS.Core.Toolkit;

public enum ToolkitItemKind
{
    /// <summary>A file ForgerEMS can download and verify (manifest type "file").</summary>
    ManagedFile,

    /// <summary>A shortcut to an official vendor page (manifest type "page").</summary>
    VendorShortcut
}

public sealed record ToolkitItem(
    string Name,
    ToolkitItemKind Kind,
    string Destination,
    string Url,
    string CategoryId,
    string ResourceId,
    string PinnedSha256,
    string Family,
    string Description,
    string LicenseNote)
{
    public string FileName => Destination.Split('\\', '/').Last();
}

public sealed record ToolkitCategory(string Id, string DisplayName, bool DefaultIncluded, bool Required);

public sealed record ToolkitReadme(string Destination, string CategoryId, string Body);

/// <summary>Read-only view of manifests/ForgerEMS.updates.json.</summary>
public sealed class ToolkitManifest
{
    public required string Version { get; init; }
    public required IReadOnlyList<ToolkitItem> Items { get; init; }
    public required IReadOnlyList<ToolkitCategory> Categories { get; init; }
    public required IReadOnlyList<string> SeedDirectories { get; init; }
    public required IReadOnlyList<ToolkitReadme> Readmes { get; init; }

    public static ToolkitManifest Load(string path) => Parse(File.ReadAllText(path));

    public static ToolkitManifest Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;

        var items = new List<ToolkitItem>();
        foreach (var element in Array(root, "items"))
        {
            if (element.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False)
            {
                continue;
            }

            var name = Text(element, "name");
            var destination = Text(element, "dest");
            var url = Text(element, "url");
            if (name.Length == 0 || destination.Length == 0 || url.Length == 0)
            {
                throw new InvalidDataException($"Manifest item '{name}' is missing name, dest or url.");
            }

            if (!ToolkitPaths.TryValidateRelativePath(destination, out var destError))
            {
                throw new InvalidDataException(destError);
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) ||
                !string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Manifest item '{name}' must use an https URL: '{url}'.");
            }

            var pinnedSha = Text(element, "sha256").ToLowerInvariant();
            if (pinnedSha.Length > 0 && (pinnedSha.Length != 64 || !pinnedSha.All(Uri.IsHexDigit)))
            {
                throw new InvalidDataException($"Manifest item '{name}' has an invalid SHA-256 digest.");
            }

            var type = Text(element, "type");
            var kind = type.Equals("page", StringComparison.OrdinalIgnoreCase)
                ? ToolkitItemKind.VendorShortcut
                : ToolkitItemKind.ManagedFile;
            var family = Text(element, "family");

            items.Add(new ToolkitItem(
                name,
                kind,
                destination,
                url,
                ToolkitCategories.Resolve(Text(element, "categoryId"), destination, name, family),
                Text(element, "resourceId"),
                pinnedSha,
                family,
                Text(element, "recommendedUse"),
                Text(element, "licenseNote")));
        }

        var categories = Array(root, "builderCategories")
            .Select(element => new ToolkitCategory(
                Text(element, "categoryId"),
                Text(element, "categoryDisplayName"),
                Flag(element, "defaultIncluded"),
                Flag(element, "required")))
            .Where(category => category.Id.Length > 0)
            .ToList();

        var seeds = new List<string>();
        var readmes = new List<ToolkitReadme>();
        if (root.TryGetProperty("extras", out var extras) && extras.ValueKind == JsonValueKind.Object)
        {
            foreach (var seed in Array(extras, "seedDirectories")
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                if (!ToolkitPaths.TryValidateRelativePath(seed, out var seedError))
                {
                    throw new InvalidDataException(seedError);
                }

                seeds.Add(seed);
            }

            foreach (var element in Array(extras, "readmes"))
            {
                var destination = Text(element, "dest");
                if (destination.Length == 0)
                {
                    continue;
                }

                if (!ToolkitPaths.TryValidateRelativePath(destination, out var readmeError))
                {
                    throw new InvalidDataException(readmeError);
                }

                var body = element.TryGetProperty("body", out var bodyElement) && bodyElement.ValueKind == JsonValueKind.Array
                    ? string.Join('\n', bodyElement.EnumerateArray().Select(line => line.GetString() ?? string.Empty))
                    : Text(element, "body");

                readmes.Add(new ToolkitReadme(
                    destination,
                    ToolkitCategories.Resolve(Text(element, "categoryId"), destination, string.Empty, string.Empty),
                    body));
            }
        }

        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in items.Select(i => i.Destination).Concat(readmes.Select(r => r.Destination)))
        {
            if (!files.Add(path.Replace('\\', '/').Normalize()))
                throw new InvalidDataException($"Duplicate toolkit destination: {path}");
        }
        foreach (var seed in seeds)
            folders.Add(seed.Replace('\\', '/').Normalize());
        foreach (var key in files.Concat(folders.ToArray()))
        {
            for (var slash = key.IndexOf('/'); slash >= 0; slash = key.IndexOf('/', slash + 1))
                folders.Add(key[..slash]);
        }
        if (files.Overlaps(folders))
            throw new InvalidDataException("A toolkit file conflicts with a required directory.");

        return new ToolkitManifest
        {
            Version = Text(root, "coreVersion"),
            Items = items,
            Categories = categories,
            SeedDirectories = seeds,
            Readmes = readmes
        };
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : Enumerable.Empty<JsonElement>();

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? name == "dest" ? value.GetString()! : value.GetString()!.Trim()
            : string.Empty;

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
