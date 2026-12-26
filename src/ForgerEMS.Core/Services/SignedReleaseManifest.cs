using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ForgerEMS.Core.Services;

// Offline prototype. Trust inputs come from the operator or release pipeline.
public sealed record ReleasePolicy(string Publisher, string Channel, string Revision,
    string Runtime, string ArtifactName, Version MinimumVersion, long LastSequence);

public sealed record SignedReleaseManifest(string Product, string Publisher, string Channel,
    string Revision, string Runtime, string ArtifactName, string Version, long Sequence,
    DateTimeOffset Issued, DateTimeOffset Expires, string Sha256)
{
    public static SignedReleaseManifest Verify(byte[] metadata, byte[] signature,
        ECDsa trustedKey, ReleasePolicy policy, Stream artifact, DateTimeOffset now)
    {
        if (metadata.Length > 65536 || !trustedKey.VerifyData(metadata, signature, HashAlgorithmName.SHA256))
            throw new InvalidDataException("Untrusted release metadata signature.");

        var manifest = JsonSerializer.Deserialize<SignedReleaseManifest>(metadata,
            new JsonSerializerOptions { AllowDuplicateProperties = false,
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
            ?? throw new InvalidDataException("Missing release metadata.");

        if (manifest.Product != "ForgerEMS" || manifest.Publisher != policy.Publisher ||
            string.IsNullOrWhiteSpace(policy.Publisher) || manifest.Channel != policy.Channel ||
            policy.Channel is not ("stable" or "preview") ||
            manifest.Runtime != policy.Runtime || manifest.ArtifactName != policy.ArtifactName ||
            manifest.Revision != policy.Revision || policy.Revision is not { Length: 40 } ||
            !System.Linq.Enumerable.All(policy.Revision, Uri.IsHexDigit) ||
            manifest.Issued > now || manifest.Expires <= now || manifest.Issued >= manifest.Expires ||
            manifest.Sequence <= policy.LastSequence ||
            !System.Version.TryParse(manifest.Version, out var version) || version < policy.MinimumVersion)
            throw new InvalidDataException("Release identity, freshness or version policy failed.");

        if (!artifact.CanSeek) throw new InvalidDataException("Verification requires the complete artifact.");
        artifact.Position = 0;
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(artifact)), manifest.Sha256,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Artifact checksum mismatch.");
        artifact.Position = 0;
        return manifest;
    }
}
