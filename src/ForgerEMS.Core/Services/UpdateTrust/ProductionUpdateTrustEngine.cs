using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgerEMS.Core.Services.StorageIntelligence;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Core.Services.UpdateTrust;

public sealed record KeySignature(string KeyId, string SignatureBase64);

public sealed record SignedEnvelope(string PayloadBase64, KeySignature[] Signatures);

public sealed record TrustRootMetadata(
    int Schema,
    long RootVersion,
    string Publisher,
    DateTimeOffset Issued,
    DateTimeOffset Expires,
    int RootThreshold,
    int ReleaseThreshold,
    Dictionary<string, string> Keys,
    string[] RootKeyIds,
    string[] ReleaseKeyIds,
    string[] RevokedKeyIds);

public sealed record ChannelWatermark(long LastSequence, string HighestVersion, DateTimeOffset UpdatedUtc);

public sealed record PersistentTrustState(
    int Schema,
    long PinnedRootVersion,
    SignedEnvelope ActiveRootEnvelope,
    Dictionary<string, ChannelWatermark> ChannelWatermarks,
    SignedEnvelope[]? RootChain = null);

public sealed record ReleaseVerificationRequest(
    string Channel,
    string Revision,
    string Runtime,
    string ArtifactName,
    string MinimumVersionLabel);

public sealed record VerifiedUpdateOutcome(
    SignedReleaseManifest Manifest,
    long RootVersion,
    int ValidReleaseSignatures,
    bool AuthenticodeStillRequiredOnWindows,
    bool UnattendedUnsignedInstallAllowed);

/// <summary>
/// TUF-aligned production update trust engine providing:
/// - Versioned M-of-N ECDSA P-256 trust roots with key-ID binding (SHA-256 of SPKI)
/// - Chained dual-quorum root rotation (old root threshold AND new root threshold)
/// - Monotonic key revocation
/// - Persistent cross-restart rollback and freeze protection per release channel
/// - Exact revision, publisher, runtime, SemVer channel, and constant-time SHA-256 artifact checks.
/// Always preserves Windows Authenticode verification and refuses unattended unsigned installation.
/// </summary>
public sealed class ProductionUpdateTrustEngine
{
    private const int MaxPayloadBytes = 65536;
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions StrictReadOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string _statePath;
    private PersistentTrustState _state;
    private TrustRootMetadata _activeRoot;

    private ProductionUpdateTrustEngine(string statePath, PersistentTrustState state, TrustRootMetadata activeRoot)
    {
        _statePath = statePath;
        _state = state;
        _activeRoot = activeRoot;
    }

    public TrustRootMetadata ActiveRoot => _activeRoot;
    public PersistentTrustState State => _state;

    public static string DescribeRuntimeTrustPolicy(bool isWindows) =>
        isWindows
            ? "Update trust: TUF-aligned ECDSA P-256 root/quorum verification engine ready (offline root key ceremony pending before live signed feed activation); Windows Authenticode checks remain mandatory and unattended unsigned installs are blocked."
            : "Update trust: TUF-aligned ECDSA P-256 root/quorum verification engine ready (offline root key ceremony pending before live signed feed activation); releases require manual verification and unattended unsigned installs are blocked.";

    public static string ComputeKeyId(string publicKeyPem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicKeyPem);
        var spki = ecdsa.ExportSubjectPublicKeyInfo();
        return Convert.ToHexString(SHA256.HashData(spki))[..16].ToLowerInvariant();
    }

    public static SignedEnvelope SignPayload(byte[] payloadBytes, params (string KeyId, ECDsa Key)[] signers)
    {
        ArgumentNullException.ThrowIfNull(payloadBytes);
        if (signers is null || signers.Length == 0)
            throw new ArgumentException("At least one signer is required.", nameof(signers));

        var sigs = signers.Select(s =>
            new KeySignature(s.KeyId, Convert.ToBase64String(s.Key.SignData(payloadBytes, HashAlgorithmName.SHA256)))).ToArray();
        return new SignedEnvelope(Convert.ToBase64String(payloadBytes), sigs);
    }

    /// <summary>
    /// Bootstraps trust state from a bundled initial root envelope (or reloads previously persisted
    /// state if already initialized on disk, replaying the cryptographic dual-quorum root chain from
    /// the bundled trust anchor and refusing forged roots or downgrades).
    /// </summary>
    public static ProductionUpdateTrustEngine Initialize(
        string statePath,
        SignedEnvelope initialRootEnvelope,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(initialRootEnvelope);
        var resolvedStatePath = ResolveSafeStatePath(statePath);

        var (initialMeta, initialPayload) = ParseRootEnvelope(initialRootEnvelope);
        ValidateRootStructure(initialMeta);
        if (VerifyThreshold(initialPayload, initialRootEnvelope.Signatures, initialMeta.Keys,
                initialMeta.RootKeyIds, initialMeta.RevokedKeyIds, initialMeta.RootThreshold) < initialMeta.RootThreshold)
        {
            throw new InvalidDataException("Initial trust root failed self-signature threshold.");
        }

        if (File.Exists(resolvedStatePath))
        {
            var saved = JsonSerializer.Deserialize<PersistentTrustState>(File.ReadAllText(resolvedStatePath), StrictReadOptions)
                ?? throw new InvalidDataException("Persisted trust state is unreadable.");
            var (savedMeta, savedPayload) = ParseRootEnvelope(saved.ActiveRootEnvelope);
            ValidateRootStructure(savedMeta);
            if (saved.Schema != 1 || saved.PinnedRootVersion != savedMeta.RootVersion ||
                savedMeta.RootVersion < initialMeta.RootVersion ||
                !string.Equals(savedMeta.Publisher, initialMeta.Publisher, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Persisted trust state failed consistency or rollback check.");
            }

            // Re-verify cryptographic chain anchored at the trusted bundled initialRootEnvelope so a
            // locally tampered state file cannot substitute an arbitrary self-signed root.
            var activeMeta = initialMeta;
            if (savedMeta.RootVersion == initialMeta.RootVersion)
            {
                if (!CryptographicOperations.FixedTimeEquals(initialPayload, savedPayload))
                {
                    throw new InvalidDataException("Persisted trust root payload does not match the trusted bundled root.");
                }
            }
            else
            {
                var chain = saved.RootChain ?? Array.Empty<SignedEnvelope>();
                var expectedSteps = savedMeta.RootVersion - initialMeta.RootVersion;
                if (chain.Length != expectedSteps)
                {
                    throw new InvalidDataException("Persisted trust state is missing its signed dual-quorum root rotation chain.");
                }

                byte[] lastPayload = initialPayload;
                foreach (var stepEnvelope in chain)
                {
                    var (stepMeta, stepPayload) = ParseRootEnvelope(stepEnvelope);
                    ValidateRootStructure(stepMeta);
                    ValidateRootTransition(activeMeta, stepMeta, stepPayload, stepEnvelope.Signatures, checkTimeWindow: false, now);
                    activeMeta = stepMeta;
                    lastPayload = stepPayload;
                }

                if (activeMeta.RootVersion != savedMeta.RootVersion ||
                    !CryptographicOperations.FixedTimeEquals(lastPayload, savedPayload))
                {
                    throw new InvalidDataException("Persisted active trust root does not match the verified rotation chain.");
                }
            }

            if (VerifyThreshold(savedPayload, saved.ActiveRootEnvelope.Signatures, savedMeta.Keys,
                    savedMeta.RootKeyIds, savedMeta.RevokedKeyIds, savedMeta.RootThreshold) < savedMeta.RootThreshold)
            {
                throw new InvalidDataException("Persisted trust root signature is invalid.");
            }

            return new ProductionUpdateTrustEngine(resolvedStatePath, saved, savedMeta);
        }

        if (initialMeta.Issued > now || initialMeta.Expires <= now)
            throw new InvalidDataException("Initial trust root is not valid at current time.");

        var state = new PersistentTrustState(
            Schema: 1,
            PinnedRootVersion: initialMeta.RootVersion,
            ActiveRootEnvelope: initialRootEnvelope,
            ChannelWatermarks: new Dictionary<string, ChannelWatermark>(StringComparer.Ordinal),
            RootChain: Array.Empty<SignedEnvelope>());
        Persist(resolvedStatePath, state);
        return new ProductionUpdateTrustEngine(resolvedStatePath, state, initialMeta);
    }

    /// <summary>
    /// Rotates trust root from version N to N+1 using TUF dual-quorum rules:
    /// signed by both old root threshold AND new root threshold, preserving all prior revocations.
    /// </summary>
    public TrustRootMetadata RotateRoot(SignedEnvelope nextRootEnvelope, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(nextRootEnvelope);
        var (nextMeta, nextPayload) = ParseRootEnvelope(nextRootEnvelope);
        ValidateRootStructure(nextMeta);
        ValidateRootTransition(_activeRoot, nextMeta, nextPayload, nextRootEnvelope.Signatures, checkTimeWindow: true, now);

        var nextChain = (_state.RootChain ?? Array.Empty<SignedEnvelope>()).Append(nextRootEnvelope).ToArray();
        var nextState = _state with
        {
            PinnedRootVersion = nextMeta.RootVersion,
            ActiveRootEnvelope = nextRootEnvelope,
            RootChain = nextChain
        };
        Persist(_statePath, nextState);
        _state = nextState;
        _activeRoot = nextMeta;
        return _activeRoot;
    }

    private static void ValidateRootTransition(
        TrustRootMetadata currentRoot,
        TrustRootMetadata nextMeta,
        byte[] nextPayload,
        KeySignature[]? nextSignatures,
        bool checkTimeWindow,
        DateTimeOffset now)
    {
        if (nextMeta.RootVersion != currentRoot.RootVersion + 1)
            throw new InvalidDataException($"Root rotation must advance sequentially from v{currentRoot.RootVersion} to v{currentRoot.RootVersion + 1}.");
        if (!string.Equals(nextMeta.Publisher, currentRoot.Publisher, StringComparison.Ordinal))
            throw new InvalidDataException("Root rotation cannot change publisher identity.");
        if (nextMeta.Issued >= nextMeta.Expires)
            throw new InvalidDataException("Next trust root failed expiration window validation.");
        if (checkTimeWindow && (nextMeta.Issued > now || nextMeta.Expires <= now))
            throw new InvalidDataException("Next trust root failed freshness/expiration validation.");

        // Monotonic revocation: previously revoked keys may never be un-revoked.
        var nextRevoked = new HashSet<string>(nextMeta.RevokedKeyIds, StringComparer.Ordinal);
        if (currentRoot.RevokedKeyIds.Any(id => !nextRevoked.Contains(id)))
            throw new InvalidDataException("Root rotation cannot un-revoke previously revoked keys.");

        // Dual quorum: must satisfy BOTH current active root threshold AND new root threshold.
        var oldValid = VerifyThreshold(nextPayload, nextSignatures, currentRoot.Keys,
            currentRoot.RootKeyIds, currentRoot.RevokedKeyIds, currentRoot.RootThreshold);
        if (oldValid < currentRoot.RootThreshold)
            throw new InvalidDataException($"Root rotation lacks required signatures from active root v{currentRoot.RootVersion}.");

        var newValid = VerifyThreshold(nextPayload, nextSignatures, nextMeta.Keys,
            nextMeta.RootKeyIds, nextMeta.RevokedKeyIds, nextMeta.RootThreshold);
        if (newValid < nextMeta.RootThreshold)
            throw new InvalidDataException($"Root rotation lacks required signatures from new root v{nextMeta.RootVersion}.");
    }

    private static string ResolveSafeStatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("Trust state path is empty.");
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        var file = Path.GetFileName(full);
        var err = string.Empty;
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file) ||
            !ForgerEMS.Core.Toolkit.ToolkitPaths.TryResolve(dir, file, out var resolved, out err))
        {
            throw new IOException(string.IsNullOrWhiteSpace(err) ? "Unsafe trust state path." : err);
        }

        return resolved;
    }

    /// <summary>
    /// Verifies a signed release envelope against the active trust root, persistent rollback watermarks,
    /// SemVer channel discipline, exact commit revision, and artifact SHA-256, then persists the updated watermark.
    /// </summary>
    public VerifiedUpdateOutcome VerifyAndAcceptRelease(
        SignedEnvelope releaseEnvelope,
        ReleaseVerificationRequest request,
        Stream artifactStream,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(releaseEnvelope);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(artifactStream);

        if (_activeRoot.Issued > now || _activeRoot.Expires <= now)
            throw new InvalidDataException("Active trust root is expired; obtain a rotated root before trusting releases.");

        var payloadBytes = DecodePayload(releaseEnvelope.PayloadBase64);
        var verifiedSignatures = CollectVerifiedSignatures(
            payloadBytes,
            releaseEnvelope.Signatures,
            _activeRoot.Keys,
            _activeRoot.ReleaseKeyIds,
            _activeRoot.RevokedKeyIds);
        if (verifiedSignatures.Count < _activeRoot.ReleaseThreshold)
            throw new InvalidDataException("Release metadata does not meet the active release signing threshold or used a revoked key.");

        var manifest = JsonSerializer.Deserialize<SignedReleaseManifest>(payloadBytes, StrictReadOptions)
            ?? throw new InvalidDataException("Release metadata payload is empty.");

        // Enforce persistent rollback protection across restarts.
        long effectiveLastSequence = 0;
        var effectiveMinLabel = request.MinimumVersionLabel;
        if (_state.ChannelWatermarks.TryGetValue(request.Channel, out var watermark))
        {
            effectiveLastSequence = watermark.LastSequence;
            if (AppSemanticVersion.TryParse(watermark.HighestVersion, out var wmVer) &&
                AppSemanticVersion.TryParse(effectiveMinLabel, out var reqVer) &&
                wmVer > reqVer)
            {
                effectiveMinLabel = watermark.HighestVersion;
            }
        }

        // Reuse core SignedReleaseManifest identity/SemVer/freshness/hash verifier using a cryptographically verified key.
        var (verifyingKeyId, verifyingSig) = verifiedSignatures[0];

        using var key = ECDsa.Create();
        key.ImportFromPem(_activeRoot.Keys[verifyingKeyId]);

        var policy = new ReleasePolicy(
            Publisher: _activeRoot.Publisher,
            Channel: request.Channel,
            Revision: request.Revision,
            Runtime: request.Runtime,
            ArtifactName: request.ArtifactName,
            MinimumVersion: new Version(0, 0, 0),
            LastSequence: effectiveLastSequence,
            MinimumVersionLabel: effectiveMinLabel);

        var verified = SignedReleaseManifest.Verify(payloadBytes, verifyingSig, key, policy, artifactStream, now);

        // Advance persistent channel watermark atomically.
        var nextWatermarks = new Dictionary<string, ChannelWatermark>(_state.ChannelWatermarks, StringComparer.Ordinal)
        {
            [request.Channel] = new(verified.Sequence, verified.Version, now)
        };
        var nextState = _state with { ChannelWatermarks = nextWatermarks };
        Persist(_statePath, nextState);
        _state = nextState;

        return new VerifiedUpdateOutcome(
            Manifest: verified,
            RootVersion: _activeRoot.RootVersion,
            ValidReleaseSignatures: verifiedSignatures.Count,
            AuthenticodeStillRequiredOnWindows: true,
            UnattendedUnsignedInstallAllowed: false);
    }

    private static (TrustRootMetadata Meta, byte[] Payload) ParseRootEnvelope(SignedEnvelope envelope)
    {
        var payload = DecodePayload(envelope.PayloadBase64);
        var meta = JsonSerializer.Deserialize<TrustRootMetadata>(payload, StrictReadOptions)
            ?? throw new InvalidDataException("Trust root payload is missing.");
        return (meta, payload);
    }

    private static byte[] DecodePayload(string base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw new InvalidDataException("Signed payload is empty.");
        var bytes = Convert.FromBase64String(base64);
        if (bytes.Length is 0 or > MaxPayloadBytes)
            throw new InvalidDataException($"Signed payload size ({bytes.Length}) is out of bounds.");
        return bytes;
    }

    private static void ValidateRootStructure(TrustRootMetadata meta)
    {
        if (meta.Schema != 1 || meta.RootVersion < 1 || string.IsNullOrWhiteSpace(meta.Publisher) ||
            meta.Issued >= meta.Expires || meta.RootThreshold < 1 || meta.ReleaseThreshold < 1 ||
            meta.Keys is null || meta.RootKeyIds is null || meta.ReleaseKeyIds is null || meta.RevokedKeyIds is null)
        {
            throw new InvalidDataException("Trust root metadata failed schema validation.");
        }

        var revoked = new HashSet<string>(meta.RevokedKeyIds, StringComparer.Ordinal);
        foreach (var (keyId, pem) in meta.Keys)
        {
            if (!string.Equals(ComputeKeyId(pem), keyId, StringComparison.Ordinal))
                throw new InvalidDataException($"Trust root key ID '{keyId}' does not match public key digest.");
        }

        var activeRoots = meta.RootKeyIds.Distinct(StringComparer.Ordinal).Where(id => !revoked.Contains(id) && meta.Keys.ContainsKey(id)).ToArray();
        var activeReleases = meta.ReleaseKeyIds.Distinct(StringComparer.Ordinal).Where(id => !revoked.Contains(id) && meta.Keys.ContainsKey(id)).ToArray();

        if (activeRoots.Length < meta.RootThreshold)
            throw new InvalidDataException("Trust root has fewer active unrevoked root keys than RootThreshold.");
        if (activeReleases.Length < meta.ReleaseThreshold)
            throw new InvalidDataException("Trust root has fewer active unrevoked release keys than ReleaseThreshold.");
    }

    private static int VerifyThreshold(
        byte[] payload,
        KeySignature[]? signatures,
        Dictionary<string, string> keys,
        string[] authorizedKeyIds,
        string[] revokedKeyIds,
        int threshold) =>
        CollectVerifiedSignatures(payload, signatures, keys, authorizedKeyIds, revokedKeyIds).Count;

    private static List<(string KeyId, byte[] SignatureBytes)> CollectVerifiedSignatures(
        byte[] payload,
        KeySignature[]? signatures,
        Dictionary<string, string> keys,
        string[] authorizedKeyIds,
        string[] revokedKeyIds)
    {
        var results = new List<(string KeyId, byte[] SignatureBytes)>();
        if (signatures is null || signatures.Length == 0) return results;
        var authorized = new HashSet<string>(authorizedKeyIds, StringComparer.Ordinal);
        var revoked = new HashSet<string>(revokedKeyIds, StringComparer.Ordinal);
        var verifiedDistinctKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sig in signatures)
        {
            if (sig is null || string.IsNullOrWhiteSpace(sig.KeyId) || string.IsNullOrWhiteSpace(sig.SignatureBase64))
                continue;
            if (!authorized.Contains(sig.KeyId) || revoked.Contains(sig.KeyId))
                continue;
            if (!keys.TryGetValue(sig.KeyId, out var pem))
                continue;
            if (verifiedDistinctKeys.Contains(sig.KeyId))
                continue;

            try
            {
                var sigBytes = Convert.FromBase64String(sig.SignatureBase64);
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportFromPem(pem);
                if (ecdsa.VerifyData(payload, sigBytes, HashAlgorithmName.SHA256))
                {
                    verifiedDistinctKeys.Add(sig.KeyId);
                    results.Add((sig.KeyId, sigBytes));
                }
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
            {
            }
        }

        return results;
    }

    private static void Persist(string path, PersistentTrustState state) =>
        StorageTelemetryHistoryStore.SaveAtomic(path, JsonSerializer.Serialize(state, WriteOptions), overwrite: true);
}
