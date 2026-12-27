using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Core.Services;

// Offline prototype. Trust inputs come from the operator or release pipeline.
public sealed record ReleasePolicy(
    string Publisher,
    string Channel,
    string Revision,
    string Runtime,
    string ArtifactName,
    Version MinimumVersion,
    long LastSequence,
    string? MinimumVersionLabel = null);

public sealed record SignedReleaseManifest(
    string Product,
    string Publisher,
    string Channel,
    string Revision,
    string Runtime,
    string ArtifactName,
    string Version,
    long Sequence,
    DateTimeOffset Issued,
    DateTimeOffset Expires,
    string Sha256)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static SignedReleaseManifest Verify(byte[] metadata, byte[] signature,
        ECDsa trustedKey, ReleasePolicy policy, Stream artifact, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(trustedKey);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(artifact);

        if (metadata.Length is 0 or > 65536 || signature.Length == 0 ||
            !trustedKey.VerifyData(metadata, signature, HashAlgorithmName.SHA256))
            throw new InvalidDataException("Untrusted release metadata signature.");

        var manifest = JsonSerializer.Deserialize<SignedReleaseManifest>(metadata, SerializerOptions)
            ?? throw new InvalidDataException("Missing release metadata.");

        if (!TryParseCanonicalVersion(manifest.Version, out var parsedVersion) ||
            !TryResolveMinimumVersion(policy, out var minimumVersion) ||
            !MatchesChannelDiscipline(policy.Channel, parsedVersion))
            throw new InvalidDataException("Release version or channel policy failed.");

        if (manifest.Product != "ForgerEMS" || manifest.Publisher != policy.Publisher ||
            string.IsNullOrWhiteSpace(policy.Publisher) ||
            string.IsNullOrWhiteSpace(policy.Runtime) ||
            string.IsNullOrWhiteSpace(policy.ArtifactName) ||
            manifest.Channel != policy.Channel ||
            policy.Channel is not ("stable" or "preview") ||
            manifest.Runtime != policy.Runtime || manifest.ArtifactName != policy.ArtifactName ||
            manifest.Revision != policy.Revision || policy.Revision is not { Length: 40 } ||
            !policy.Revision.All(Uri.IsHexDigit) ||
            policy.LastSequence < 0 ||
            manifest.Issued > now || manifest.Expires <= now || manifest.Issued >= manifest.Expires ||
            manifest.Sequence <= policy.LastSequence ||
            parsedVersion < minimumVersion ||
            manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Release identity, freshness or version policy failed.");

        if (!artifact.CanSeek) throw new InvalidDataException("Verification requires the complete artifact.");
        artifact.Position = 0;
        var expectedHash = Convert.FromHexString(manifest.Sha256);
        var actualHash = SHA256.HashData(artifact);
        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            throw new InvalidDataException("Artifact checksum mismatch.");
        artifact.Position = 0;
        return manifest;
    }

    private static bool TryParseCanonicalVersion(string? raw, out AppSemanticVersion version)
    {
        version = default;
        if (string.IsNullOrEmpty(raw) || !char.IsAsciiDigit(raw[0]) || raw.Any(char.IsWhiteSpace))
            return false;

        return AppSemanticVersion.TryParse(raw, out version);
    }

    private static bool TryResolveMinimumVersion(ReleasePolicy policy, out AppSemanticVersion minimum)
    {
        if (policy.MinimumVersionLabel is not null)
            return TryParseCanonicalVersion(policy.MinimumVersionLabel, out minimum);

        if (policy.MinimumVersion is null || policy.MinimumVersion.Major < 0 || policy.MinimumVersion.Minor < 0)
        {
            minimum = default;
            return false;
        }

        minimum = new AppSemanticVersion(
            policy.MinimumVersion.Major,
            policy.MinimumVersion.Minor,
            Math.Max(0, policy.MinimumVersion.Build),
            Math.Max(0, policy.MinimumVersion.Revision));
        return true;
    }

    private static bool MatchesChannelDiscipline(string channel, AppSemanticVersion version) =>
        channel switch
        {
            "stable" => version.Prerelease is null,
            "preview" => !string.IsNullOrWhiteSpace(version.Prerelease),
            _ => false
        };
}

