#requires -Version 5.1
<#
.SYNOPSIS
Production-ready Authenticode signing orchestrator for ForgerEMS Windows release
artifacts supporting Azure Artifact Signing (OIDC workload identity), HSM /
Certificate Store signing (via tools/sign-release-artifact.ps1), and DryRun
pre-flight verification.

.DESCRIPTION
Fails closed on any missing prerequisite, untrusted publisher, missing RFC 3161
timestamp, or signtool verification failure. Never stores or extracts private
keys and never silently produces unsigned outputs when signing is requested.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('AzureArtifactSigning', 'CertificateStore', 'DryRun')]
    [string]$Provider,

    [Parameter(Mandatory = $true)]
    [string[]]$ArtifactPaths,

    [string]$ExpectedPublisher = 'Forger Digital Solutions',

    # CertificateStore (EV/OV/HSM) parameters
    [string]$CertificateThumbprint = '',
    [ValidateSet('CurrentUser', 'LocalMachine')]
    [string]$CertificateStore = 'CurrentUser',

    # Azure Artifact Signing (Trusted Signing) parameters
    [string]$ArtifactSigningEndpoint = '',
    [string]$ArtifactSigningAccountName = '',
    [string]$ArtifactSigningProfileName = '',
    [string]$ArtifactSigningDlibPath = '',

    # RFC 3161 timestamping with ordered fallback servers
    [string[]]$TimestampUrls = @(
        'http://timestamp.acs.microsoft.com',
        'http://timestamp.digicert.com',
        'http://timestamp.sectigo.com'
    ),

    [string]$SignToolPath = '',
    [string]$AuditLogPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$coreSignScript = Join-Path $repoRoot 'tools\sign-release-artifact.ps1'

function Resolve-SignTool([string]$Explicit) {
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        if (-not (Test-Path -LiteralPath $Explicit -PathType Leaf)) {
            throw "Explicit SignToolPath not found: $Explicit"
        }
        return (Resolve-Path -LiteralPath $Explicit).ProviderPath
    }

    $kitsRoot = 'C:\Program Files (x86)\Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kitsRoot) {
        $dirs = @(Get-ChildItem -LiteralPath $kitsRoot -Directory |
            Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
            Sort-Object { [version]$_.Name } -Descending)
        foreach ($d in $dirs) {
            $candidate = Join-Path $d.FullName 'x64\signtool.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        }
    }

    $onPath = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    throw 'signtool.exe not found in Windows SDK or PATH.'
}

function Assert-ValidTimestampUrls([string[]]$Urls) {
    if ($null -eq $Urls -or $Urls.Count -eq 0) { throw 'At least one RFC 3161 TimestampUrl is required.' }
    foreach ($u in $Urls) {
        $uri = $null
        if (-not [Uri]::TryCreate($u, [UriKind]::Absolute, [ref]$uri) -or ($uri.Scheme -ne 'http' -and $uri.Scheme -ne 'https')) {
            throw "Invalid RFC 3161 timestamp URI: '$u'"
        }
        if ($uri.Host -eq 'localhost' -or $uri.Host.EndsWith('.local', [StringComparison]::OrdinalIgnoreCase)) {
            throw "Non-public timestamp host rejected: '$($uri.Host)'"
        }
    }
}

function Verify-SignedArtifact([string]$Tool, [string]$File, [string]$Publisher) {
    $out = & $Tool verify /pa /v $File 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "signtool verify /pa failed for '$File' (exit $LASTEXITCODE): $out"
    }
    $sig = Get-AuthenticodeSignature -LiteralPath $File
    if ($null -eq $sig -or $sig.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
        $status = if ($null -eq $sig) { '<none>' } else { $sig.Status.ToString() }
        throw "Authenticode signature invalid for '$File': status=$status"
    }
    $actual = if ($null -ne $sig.SignerCertificate) { $sig.SignerCertificate.GetNameInfo('SimpleName', $false) } else { '' }
    if (-not [string]::Equals($actual.Trim(), $Publisher.Trim(), [StringComparison]::OrdinalIgnoreCase)) {
        throw "Publisher mismatch on '$File': expected '$Publisher', actual '$actual'"
    }
    if ($null -eq $sig.TimeStamperCertificate) {
        throw "Missing RFC 3161 timestamp certificate on '$File'."
    }
    return [ordered]@{
        subject              = $actual
        thumbprint           = $sig.SignerCertificate.Thumbprint
        timestamperSubject   = $sig.TimeStamperCertificate.Subject
        status               = $sig.Status.ToString()
    }
}

Assert-ValidTimestampUrls $TimestampUrls

$resolvedArtifacts = New-Object System.Collections.Generic.List[string]
foreach ($p in $ArtifactPaths) {
    if (-not (Test-Path -LiteralPath $p -PathType Leaf)) {
        throw "Artifact file not found: $p"
    }
    $resolvedArtifacts.Add((Resolve-Path -LiteralPath $p).ProviderPath)
}

$signtool = Resolve-SignTool $SignToolPath
$auditEntries = New-Object System.Collections.Generic.List[object]

if ($Provider -eq 'DryRun') {
    Write-Host "[Sign] DryRun pre-flight check using $signtool"
    foreach ($file in $resolvedArtifacts) {
        $sha = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        $sig = Get-AuthenticodeSignature -LiteralPath $file
        $auditEntries.Add([ordered]@{
            artifact      = $file
            sha256Before  = $sha
            sha256After   = $sha
            provider      = 'DryRun'
            currentStatus = $sig.Status.ToString()
            signed        = $false
        })
        Write-Host "[Sign] DryRun OK: $file (status=$($sig.Status), sha256=$sha)"
    }
}
elseif ($Provider -eq 'CertificateStore') {
    if ($CertificateThumbprint -notmatch '^[0-9A-Fa-f]{40}$') {
        throw 'CertificateStore provider requires a valid 40-hex-character -CertificateThumbprint.'
    }
    if (-not (Test-Path -LiteralPath $coreSignScript -PathType Leaf)) {
        throw "Core signing helper missing: $coreSignScript"
    }

    foreach ($file in $resolvedArtifacts) {
        $shaBefore = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        $signedResult = $null
        $lastError = $null
        foreach ($tsa in $TimestampUrls) {
            try {
                $signedResult = & $coreSignScript `
                    -Path $file `
                    -CertificateThumbprint $CertificateThumbprint `
                    -CertificateStore $CertificateStore `
                    -SignToolPath $signtool `
                    -TimestampUrl $tsa `
                    -ExpectedPublisher $ExpectedPublisher
                break
            } catch {
                $lastError = $_
                Write-Warning "[Sign] TSA '$tsa' attempt failed for '$file': $($_.Exception.Message)"
            }
        }
        if ($null -eq $signedResult) {
            throw "All RFC 3161 TSA servers failed for '$file'. Last error: $($lastError.Exception.Message)"
        }
        $shaAfter = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        $auditEntries.Add([ordered]@{
            artifact     = $file
            sha256Before = $shaBefore
            sha256After  = $shaAfter
            provider     = 'CertificateStore'
            subject      = $signedResult.Subject
            thumbprint   = $signedResult.Thumbprint
            timestamped  = $signedResult.Timestamped
            signed       = $true
        })
    }
}
elseif ($Provider -eq 'AzureArtifactSigning') {
    if ([string]::IsNullOrWhiteSpace($ArtifactSigningEndpoint) -or
        [string]::IsNullOrWhiteSpace($ArtifactSigningAccountName) -or
        [string]::IsNullOrWhiteSpace($ArtifactSigningProfileName)) {
        throw 'AzureArtifactSigning requires -ArtifactSigningEndpoint, -ArtifactSigningAccountName, and -ArtifactSigningProfileName.'
    }
    if ([string]::IsNullOrWhiteSpace($ArtifactSigningDlibPath) -or -not (Test-Path -LiteralPath $ArtifactSigningDlibPath -PathType Leaf)) {
        throw "Azure Artifact Signing dlib (Azure.CodeSigning.Dlib.dll) not found at '$ArtifactSigningDlibPath'."
    }

    $metadataFile = Join-Path ([IO.Path]::GetTempPath()) ("forgerems-acs-metadata-{0}.json" -f [Guid]::NewGuid().ToString('N'))
    try {
        @{
            Endpoint               = $ArtifactSigningEndpoint
            CodeSigningAccountName = $ArtifactSigningAccountName
            CertificateProfileName = $ArtifactSigningProfileName
        } | ConvertTo-Json | Set-Content -LiteralPath $metadataFile -Encoding UTF8

        foreach ($file in $resolvedArtifacts) {
            $shaBefore = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
            $signedOk = $false
            $lastErr = ''
            foreach ($tsa in $TimestampUrls) {
                $out = & $signtool sign /v /fd SHA256 /tr $tsa /td SHA256 /dlib $ArtifactSigningDlibPath /dmdf $metadataFile $file 2>&1 | Out-String
                if ($LASTEXITCODE -eq 0) {
                    $signedOk = $true
                    break
                }
                $lastErr = $out
                Write-Warning "[Sign] Azure Artifact Signing with TSA '$tsa' failed (exit $LASTEXITCODE); trying next TSA."
            }
            if (-not $signedOk) {
                throw "Azure Artifact Signing failed for '$file': $lastErr"
            }

            $verified = Verify-SignedArtifact -Tool $signtool -File $file -Publisher $ExpectedPublisher
            $shaAfter = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
            $auditEntries.Add([ordered]@{
                artifact     = $file
                sha256Before = $shaBefore
                sha256After  = $shaAfter
                provider     = 'AzureArtifactSigning'
                subject      = $verified.subject
                thumbprint   = $verified.thumbprint
                timestamped  = $true
                signed       = $true
            })
        }
    }
    finally {
        if (Test-Path -LiteralPath $metadataFile) {
            Remove-Item -LiteralPath $metadataFile -Force -ErrorAction SilentlyContinue
        }
    }
}

$summary = [ordered]@{
    schema            = 1
    generatedUtc      = (Get-Date).ToUniversalTime().ToString('o')
    provider          = $Provider
    expectedPublisher = $ExpectedPublisher
    entries           = $auditEntries
}

if (-not [string]::IsNullOrWhiteSpace($AuditLogPath)) {
    $parent = Split-Path -Parent $AuditLogPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $AuditLogPath -Encoding UTF8
}

return $summary
