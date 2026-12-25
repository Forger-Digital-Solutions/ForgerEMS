<#
.SYNOPSIS
Shared per-user runtime path helpers for the ForgerEMS backend.

.DESCRIPTION
Resolves a writable runtime workspace under %LOCALAPPDATA%\ForgerEMS and keeps
verification artifacts, logs, temporary files, and lightweight state out of
read-only install locations such as Program Files.
#>

function Get-ForgerEMSRuntimeRoot {
    param([string]$Root = "")

    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        return [IO.Path]::GetFullPath($Root).TrimEnd('\')
    }

    $localAppData = $env:LOCALAPPDATA
    if ([string]::IsNullOrWhiteSpace($localAppData)) {
        $localAppData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    }

    if ([string]::IsNullOrWhiteSpace($localAppData)) {
        throw "Could not resolve LOCALAPPDATA for the current user."
    }

    return [IO.Path]::GetFullPath((Join-Path $localAppData "ForgerEMS")).TrimEnd('\')
}

function Get-ForgerEMSRuntimeLayout {
    param([string]$Root = "")

    $runtimeRoot = Get-ForgerEMSRuntimeRoot -Root $Root

    return [PSCustomObject]@{
        Root       = $runtimeRoot
        VerifyRoot = Join-Path $runtimeRoot ".verify"
        LogsRoot   = Join-Path $runtimeRoot "logs"
        TmpRoot    = Join-Path $runtimeRoot "tmp"
        StateRoot  = Join-Path $runtimeRoot "state"
    }
}

function Ensure-ForgerEMSRuntimeLayout {
    param([string]$Root = "")

    $layout = Get-ForgerEMSRuntimeLayout -Root $Root
    foreach ($path in @(
        $layout.Root,
        $layout.VerifyRoot,
        $layout.LogsRoot,
        $layout.TmpRoot,
        $layout.StateRoot
    ) | Select-Object -Unique) {
        if (-not (Test-Path -LiteralPath $path)) {
            New-Item -ItemType Directory -Path $path -Force | Out-Null
        }
    }

    return $layout
}

function New-ForgerEMSRuntimeTempFile {
    param(
        [string]$Prefix = "forgerems",
        [string]$Extension = ".tmp",
        [string]$Root = ""
    )

    $layout = Ensure-ForgerEMSRuntimeLayout -Root $Root
    $safePrefix = (($Prefix -replace '[^A-Za-z0-9._-]+', '_').Trim('_'))
    if ([string]::IsNullOrWhiteSpace($safePrefix)) {
        $safePrefix = "forgerems"
    }

    $safeExtension = if ([string]::IsNullOrWhiteSpace($Extension)) {
        ".tmp"
    }
    elseif ($Extension.StartsWith(".")) {
        $Extension
    }
    else {
        "." + $Extension
    }

    return Join-Path $layout.TmpRoot ($safePrefix + "_" + [Guid]::NewGuid().ToString("N") + $safeExtension)
}

function Get-ForgerSafePathForLog {
    param([string]$Path = "")

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return "(empty path)"
    }

    try {
        return [IO.Path]::GetFileName($Path)
    }
    catch {
        return "(unprintable path)"
    }
}

function Get-ForgerSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$LiteralPath,
        [switch]$ForceDotNetFallback
    )

    if (-not (Test-Path -LiteralPath $LiteralPath -PathType Leaf)) {
        throw "Cannot calculate SHA256 for missing file: $(Get-ForgerSafePathForLog -Path $LiteralPath)"
    }

    $forceFallbackFromEnvironment =
        [string]::Equals($env:FORGEREMS_FORCE_DOTNET_HASH, "1", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($env:FORGEREMS_FORCE_DOTNET_HASH, "true", [System.StringComparison]::OrdinalIgnoreCase)

    if (-not ($ForceDotNetFallback -or $forceFallbackFromEnvironment)) {
        $getFileHashCommand = Get-Command -Name Get-FileHash -CommandType Cmdlet -ErrorAction SilentlyContinue
        if (-not $getFileHashCommand) {
            try {
                Import-Module Microsoft.PowerShell.Utility -ErrorAction Stop
            }
            catch {
                $getFileHashCommand = $null
            }

            $getFileHashCommand = Get-Command -Name Get-FileHash -CommandType Cmdlet -ErrorAction SilentlyContinue
        }

        if ($getFileHashCommand) {
            try {
                $fileHash = & $getFileHashCommand -LiteralPath $LiteralPath -Algorithm SHA256 -ErrorAction Stop
                if ($fileHash -and $fileHash.Hash) {
                    $script:ForgerLastHashProvider = "Get-FileHash"
                    return ([string]$fileHash.Hash).ToLowerInvariant()
                }
            }
            catch {
                $script:ForgerLastHashProvider = "Get-FileHashFailed"
            }
        }
    }

    $stream = $null
    $sha256 = $null
    try {
        $stream = [IO.File]::Open($LiteralPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        $sha256 = [Security.Cryptography.SHA256]::Create()
        $hashBytes = $sha256.ComputeHash($stream)
        $script:ForgerLastHashProvider = "DotNetFallback"
        return (([BitConverter]::ToString($hashBytes)) -replace '-', '').ToLowerInvariant()
    }
    finally {
        if ($sha256 -ne $null) {
            $sha256.Dispose()
        }

        if ($stream -ne $null) {
            $stream.Dispose()
        }
    }
}

function Get-ForgerSha512 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$LiteralPath,
        [switch]$ForceDotNetFallback
    )

    if (-not (Test-Path -LiteralPath $LiteralPath -PathType Leaf)) {
        throw "Cannot calculate SHA512 for missing file: $(Get-ForgerSafePathForLog -Path $LiteralPath)"
    }

    $forceFallbackFromEnvironment =
        [string]::Equals($env:FORGEREMS_FORCE_DOTNET_HASH, "1", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($env:FORGEREMS_FORCE_DOTNET_HASH, "true", [System.StringComparison]::OrdinalIgnoreCase)

    if (-not ($ForceDotNetFallback -or $forceFallbackFromEnvironment)) {
        $getFileHashCommand = Get-Command -Name Get-FileHash -CommandType Cmdlet -ErrorAction SilentlyContinue
        if (-not $getFileHashCommand) {
            try {
                Import-Module Microsoft.PowerShell.Utility -ErrorAction Stop
            }
            catch {
                $getFileHashCommand = $null
            }

            $getFileHashCommand = Get-Command -Name Get-FileHash -CommandType Cmdlet -ErrorAction SilentlyContinue
        }

        if ($getFileHashCommand) {
            try {
                $fileHash = & $getFileHashCommand -LiteralPath $LiteralPath -Algorithm SHA512 -ErrorAction Stop
                if ($fileHash -and $fileHash.Hash) {
                    $script:ForgerLastHashProvider = "Get-FileHash"
                    return ([string]$fileHash.Hash).ToLowerInvariant()
                }
            }
            catch {
                $script:ForgerLastHashProvider = "Get-FileHashFailed"
            }
        }
    }

    $stream = $null
    $sha512 = $null
    try {
        $stream = [IO.File]::Open($LiteralPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        $sha512 = [Security.Cryptography.SHA512]::Create()
        $hashBytes = $sha512.ComputeHash($stream)
        $script:ForgerLastHashProvider = "DotNetFallback"
        return (([BitConverter]::ToString($hashBytes)) -replace '-', '').ToLowerInvariant()
    }
    finally {
        if ($sha512 -ne $null) {
            $sha512.Dispose()
        }

        if ($stream -ne $null) {
            $stream.Dispose()
        }
    }
}

function Get-ForgerLastHashProvider {
    if ([string]::IsNullOrWhiteSpace($script:ForgerLastHashProvider)) {
        return "Unknown"
    }

    return $script:ForgerLastHashProvider
}

function Get-ForgerEMSUsbInternalLayout {
    param([Parameter(Mandatory)][string]$Root)

    $normalizedRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    return [PSCustomObject]@{
        Root           = $normalizedRoot
        InternalRoot   = Join-Path $normalizedRoot "_forgerems"
        MetadataRoot   = Join-Path $normalizedRoot "_forgerems\metadata"
        RawLogsRoot    = Join-Path $normalizedRoot "_forgerems\logs"
        RawReportsRoot = Join-Path $normalizedRoot "_forgerems\reports"
        SupportRoot    = Join-Path $normalizedRoot "_forgerems\support"
        CacheRoot      = Join-Path $normalizedRoot "_forgerems\cache"
    }
}

function Ensure-ForgerEMSUsbInternalLayout {
    param([Parameter(Mandatory)][string]$Root)

    $layout = Get-ForgerEMSUsbInternalLayout -Root $Root
    foreach ($path in @(
        $layout.InternalRoot,
        $layout.MetadataRoot,
        $layout.RawLogsRoot,
        $layout.RawReportsRoot,
        $layout.SupportRoot,
        $layout.CacheRoot
    ) | Select-Object -Unique) {
        if (-not (Test-Path -LiteralPath $path)) {
            New-Item -ItemType Directory -Path $path -Force | Out-Null
        }
    }

    return $layout
}

function Resolve-ForgerEMSUsbMetadataPath {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$FileName
    )

    $layout = Ensure-ForgerEMSUsbInternalLayout -Root $Root
    return Join-Path $layout.MetadataRoot $FileName
}

function Resolve-ForgerEMSUsbManagedDownloadResultPath {
    param([Parameter(Mandatory)][string]$Root)

    $primary = Resolve-ForgerEMSUsbMetadataPath -Root $Root -FileName "ForgerEMS-managed-download-result.json"
    if (Test-Path -LiteralPath $primary) {
        return $primary
    }

    $legacy = Join-Path ([IO.Path]::GetFullPath($Root).TrimEnd('\')) "ForgerEMS-managed-download-result.json"
    if (Test-Path -LiteralPath $legacy) {
        return $legacy
    }

    return $primary
}

function Resolve-ForgerEMSUsbManifestSeedPath {
    param(
        [Parameter(Mandatory)][string]$Root,
        [string]$ManifestName = "ForgerEMS.updates.json"
    )

    $primary = Resolve-ForgerEMSUsbMetadataPath -Root $Root -FileName $ManifestName
    if (Test-Path -LiteralPath $primary) {
        return $primary
    }

    $legacy = Join-Path ([IO.Path]::GetFullPath($Root).TrimEnd('\')) $ManifestName
    if (Test-Path -LiteralPath $legacy) {
        return $legacy
    }

    return $primary
}

function Resolve-ForgerEMSUsbRawLogDirectory {
    param([Parameter(Mandatory)][string]$Root)

    $layout = Ensure-ForgerEMSUsbInternalLayout -Root $Root
    return $layout.RawLogsRoot
}

# --- Whose file is it? ---------------------------------------------------------------------------
# The drive belongs to its owner. ForgerEMS records what it downloads, and replaces a file without
# keeping it only when the record shows ForgerEMS put that exact content there.

function Get-ForgerOwnedFileListPath {
    param([Parameter(Mandatory)][string]$Root)

    Join-Path (Join-Path (Join-Path $Root "_forgerems") "metadata") "owned-files.json"
}

function Read-ForgerOwnedFiles {
    param([Parameter(Mandatory)][string]$Root)

    $files = @{}
    $path = Get-ForgerOwnedFileListPath -Root $Root
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        try {
            $document = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            foreach ($property in $document.files.PSObject.Properties) {
                $files[$property.Name] = $property.Value
            }
        }
        catch {
            # Unreadable means nothing is claimed, so every existing file is kept.
            $files = @{}
        }
    }

    return $files
}

function Test-ForgerOwnedFile {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$RelativePath,
        [Parameter(Mandatory)][string]$Path
    )

    $entry = (Read-ForgerOwnedFiles -Root $Root)[($RelativePath -replace '\\', '/')]
    if (-not $entry -or (Get-Item -LiteralPath $Path -Force).Length -ne [long]$entry.size) {
        return $false
    }

    return (Get-ForgerSha256 -LiteralPath $Path) -eq [string]$entry.sha256
}

function Add-ForgerOwnedFile {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$RelativePath,
        [Parameter(Mandatory)][string]$Path
    )

    $files = Read-ForgerOwnedFiles -Root $Root
    $files[($RelativePath -replace '\\', '/')] = [pscustomobject]@{
        sha256 = ([string](Get-ForgerSha256 -LiteralPath $Path)).ToLowerInvariant()
        size   = [long](Get-Item -LiteralPath $Path -Force).Length
    }

    $list = Get-ForgerOwnedFileListPath -Root $Root
    New-Item -ItemType Directory -Path (Split-Path -Parent $list) -Force | Out-Null
    $temporary = "$list.tmp"
    [IO.File]::WriteAllText($temporary, (ConvertTo-Json -InputObject @{ version = 1; files = $files } -Depth 5))
    Move-Item -LiteralPath $temporary -Destination $list -Force
}

# Moves a file aside, under _forgerems\kept-files. Nothing there is ever pruned.
function Move-ForgerFileAside {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$RelativePath,
        [Parameter(Mandatory)][string]$Path
    )

    $kept = Join-Path (Join-Path (Join-Path $Root "_forgerems") "kept-files") $RelativePath
    $folder = Split-Path -Parent $kept
    $number = 1
    while (Test-Path -LiteralPath $kept) {
        $kept = Join-Path $folder ("{0} ({1}){2}" -f [IO.Path]::GetFileNameWithoutExtension($RelativePath), $number, [IO.Path]::GetExtension($RelativePath))
        $number++
    }

    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Move-Item -LiteralPath $Path -Destination $kept
    return $kept
}

# True when there is nothing there, or only the two-line shortcut ForgerEMS writes.
function Test-ForgerMayWriteShortcut {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return $true
    }

    $lines = @(Get-Content -LiteralPath $Path -TotalCount 3 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    return $lines.Count -eq 2 -and $lines[0] -eq "[InternetShortcut]" -and $lines[1].StartsWith("URL=")
}
