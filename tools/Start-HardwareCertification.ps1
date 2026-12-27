#requires -Version 5.1
<#
.SYNOPSIS
Guided owner-assisted hardware certification collector for ForgerEMS v1.4.x on Windows.

.DESCRIPTION
STRICTLY READ-ONLY WITH RESPECT TO ALL STORAGE DEVICES.
Never writes to, formats, partitions, or erases any disk. Guides the owner through
identifying a disposable USB drive, verifying stable device identity across a
physical reconnect, and recording all 12 physical certification workflows into a
sanitized local evidence pack (JSON + Markdown + SHA-256 manifest, with raw serial
numbers redacted via SHA-256 hashing).

.PARAMETER OutputDirectory
Directory where certification-evidence.json, certification-checklist.md, and
evidence-checksums.sha256 will be written. Defaults to a timestamped folder under
$env:LOCALAPPDATA\ForgerEMS\HardwareCertification.

.PARAMETER NonInteractiveInventoryOnly
Collects the read-only device inventory and writes an uncompleted checklist skeleton
without interactive prompts (useful for automation or initial bench snapshot).
#>
[CmdletBinding()]
param(
    [string]$OutputDirectory = '',
    [switch]$NonInteractiveInventoryOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$versionPath = Join-Path $repoRoot 'VERSION'
$appVersion = if (Test-Path -LiteralPath $versionPath) { (Get-Content -LiteralPath $versionPath -Raw).Trim() } else { '1.4.0' }
$timestamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $base = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'ForgerEMS\HardwareCertification' } else { Join-Path ([IO.Path]::GetTempPath()) 'ForgerEMS-HardwareCertification' }
    $OutputDirectory = Join-Path $base "cert-win-$timestamp"
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$outRoot = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath

function Get-RedactedHash([string]$Raw) {
    if ([string]::IsNullOrWhiteSpace($Raw)) { return 'none' }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($Raw.Trim())
        $hex = -join ($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') })
        return "sha256:$($hex.Substring(0, 16))"
    } finally { $sha.Dispose() }
}

function Get-ReadOnlyDiskInventory {
    $items = New-Object System.Collections.Generic.List[object]
    $disks = @(Get-Disk | Sort-Object Number)
    foreach ($d in $disks) {
        $parts = @()
        $unreadable = $false
        if ($d.PartitionStyle -ne 'RAW' -and $d.NumberOfPartitions -ne 0) {
            try { $parts = @(Get-Partition -DiskNumber $d.Number -ErrorAction Stop) }
            catch { $unreadable = $true }
        }
        $protected = $d.IsSystem -or $d.IsBoot -or $unreadable -or (
            @($parts | Where-Object { $_.IsSystem -or $_.IsBoot -or $_.Type -in 'System','Recovery' }).Count -gt 0
        )
        $letters = @($parts | Where-Object { $_.DriveLetter } | ForEach-Object { "$($_.DriveLetter):" }) -join ', '
        $identityMaterial = "$($d.UniqueId)|$($d.SerialNumber)|$($d.FriendlyName)|$($d.Size)"
        $eligibleUsb = (-not $protected) -and ($d.BusType -eq 'USB') -and (-not $d.IsReadOnly) -and ($d.Size -gt 0)

        $items.Add([ordered]@{
            diskNumber           = [int]$d.Number
            friendlyName         = [string]$d.FriendlyName
            busType              = [string]$d.BusType
            sizeBytes            = [long]$d.Size
            sizeGiB              = [math]::Round($d.Size / 1GB, 2)
            partitionStyle       = [string]$d.PartitionStyle
            driveLetters         = $letters
            protected            = [bool]$protected
            eligibleDisposableUsb = [bool]$eligibleUsb
            stableIdentityToken  = Get-RedactedHash $identityMaterial
            serialRedacted       = if ([string]::IsNullOrWhiteSpace([string]$d.SerialNumber)) { 'not-reported' } else { 'present-redacted' }
        })
    }
    return $items
}

Write-Host '====================================================================' -ForegroundColor Cyan
Write-Host " ForgerEMS v$appVersion — Guided Hardware Certification (Windows)" -ForegroundColor Cyan
Write-Host ' STRICTLY READ-ONLY COLLECTOR: Zero disk writes or erases performed.' -ForegroundColor Green
Write-Host '====================================================================' -ForegroundColor Cyan

$inventoryBefore = Get-ReadOnlyDiskInventory
Write-Host "`nDetected physical disks (read-only):"
foreach ($disk in $inventoryBefore) {
    $tag = if ($disk.protected) { '[PROTECTED - DO NOT USE]' } elseif ($disk.eligibleDisposableUsb) { '[ELIGIBLE USB]' } else { '[NON-USB / SKIP]' }
    Write-Host ("  Disk {0}: {1} | Bus={2} | {3} GiB | Letters=[{4}] | Token={5} | {6}" -f $disk.diskNumber, $disk.friendlyName, $disk.busType, $disk.sizeGiB, $disk.driveLetters, $disk.stableIdentityToken, $tag)
}

$workflows = @(
    @{ id = '01-device-inventory'; title = 'Device inventory (read-only)'; prompt = 'Confirm system disks are marked PROTECTED and your disposable USB drive appears accurately.' },
    @{ id = '02-stable-identity'; title = 'Stable identity confirmation'; prompt = 'Verify the disposable USB drive has a non-empty stable identity token and accurate capacity.' },
    @{ id = '03-physical-reconnect'; title = 'Physical USB reconnect'; prompt = 'Unplug the disposable USB drive, wait 5 seconds, plug it back in (same or another port), then press Enter to re-verify its stable identity token.' },
    @{ id = '04-real-telemetry'; title = 'Real storage telemetry (SMART/NVMe/thermal/USB speed)'; prompt = 'In ForgerEMS, open Storage Intelligence / USB Intelligence and verify genuine readings (or honest UNAVAILABLE/UNSUPPORTED reasons).' },
    @{ id = '05-capacity-validation'; title = 'Capacity validation'; prompt = 'In ForgerEMS Capacity Validator, run a Quick or Full capacity check on the disposable USB and confirm honest verdict + temp file cleanup.' },
    @{ id = '06-physical-benchmark'; title = 'Physical benchmark testing'; prompt = 'In ForgerEMS Benchmark Center, run Sequential + Random benchmarks on the disposable USB and confirm throughput, IOPS, P50/P95/P99 latency, and history chart.' },
    @{ id = '07-full-rebuild'; title = 'Full Rebuild verification (Option C1 + Option C2)'; prompt = 'On the DISPOSABLE USB ONLY: verify Option C1 preserves an unrelated user file, and Option C2 requires exact confirmation phrase, erases cleanly, and rebuilds toolkit.' },
    @{ id = '08-uefi-boot'; title = 'UEFI boot verification'; prompt = 'Boot a physical machine in UEFI mode from the rebuilt ForgerEMS/Ventoy USB and verify boot menu loads.' },
    @{ id = '09-secure-boot'; title = 'Secure Boot compatibility'; prompt = 'Observe behavior with UEFI Secure Boot enabled (e.g., Ventoy MOK enrollment prompt or expected policy behavior) and record exact outcome.' },
    @{ id = '10-linux-physical'; title = 'Linux physical hardware verification'; prompt = 'Record result from physical Linux testing (or run tools/start-hardware-certification.sh on Linux and note reference).' },
    @{ id = '11-windows-desktop-install'; title = 'Windows desktop installation & upgrade'; prompt = 'Install ForgerEMS-Setup on a real Windows 10/11 desktop, observe SmartScreen status (unsigned RC), launch, upgrade, and uninstall.' },
    @{ id = '12-accessibility'; title = 'Accessibility & keyboard verification'; prompt = 'Verify full keyboard Tab navigation, focus visibility, screen-reader labels (Narrator/NVDA), and window scaling/DPI on a real monitor.' }
)

$selectedToken = ''
$selectedDiskLabel = ''
$reconnectVerified = $false
$stepResults = New-Object System.Collections.Generic.List[object]

if (-not $NonInteractiveInventoryOnly) {
    $eligible = @($inventoryBefore | Where-Object { $_.eligibleDisposableUsb })
    if ($eligible.Count -gt 0) {
        $choice = Read-Host "`nEnter DiskNumber of your DISPOSABLE test USB (or press Enter to record without selecting a USB)"
        if (-not [string]::IsNullOrWhiteSpace($choice)) {
            $match = $eligible | Where-Object { "$($_.diskNumber)" -eq $choice.Trim() } | Select-Object -First 1
            if ($null -eq $match) {
                throw "Safety refusal: Disk '$choice' is not in the eligible non-protected USB list."
            }
            $selectedToken = $match.stableIdentityToken
            $selectedDiskLabel = "Disk $($match.diskNumber) ($($match.friendlyName), $($match.sizeGiB) GiB)"
            Write-Host "Selected disposable target for certification tracking: $selectedDiskLabel [$selectedToken]" -ForegroundColor Yellow
        }
    } else {
        Write-Host "`nNo eligible removable USB drives currently attached. You may still record offline/deferred checklist entries." -ForegroundColor Yellow
    }

    foreach ($wf in $workflows) {
        Write-Host "`n--- [$($wf.id)] $($wf.title) ---" -ForegroundColor Cyan
        Write-Host $wf.prompt
        $autoNote = ''
        if ($wf.id -eq '03-physical-reconnect' -and -not [string]::IsNullOrWhiteSpace($selectedToken)) {
            [void](Read-Host 'Press Enter AFTER unplugging and replugging the disposable USB drive')
            $after = Get-ReadOnlyDiskInventory
            $reMatch = $after | Where-Object { $_.stableIdentityToken -eq $selectedToken } | Select-Object -First 1
            if ($null -ne $reMatch) {
                $reconnectVerified = $true
                $autoNote = "Re-verified token $selectedToken on Disk $($reMatch.diskNumber) (Letters=$($reMatch.driveLetters))."
                Write-Host "PASS: $autoNote" -ForegroundColor Green
            } else {
                $autoNote = "Token $selectedToken was not found after reconnect."
                Write-Host "WARN: $autoNote" -ForegroundColor Yellow
            }
        }

        $status = ''
        while ($status -notin @('PASS', 'FAIL', 'SKIP', 'PENDING')) {
            $rawStatus = Read-Host 'Result [PASS / FAIL / SKIP / PENDING] (default PENDING)'
            $status = if ([string]::IsNullOrWhiteSpace($rawStatus)) { 'PENDING' } else { $rawStatus.Trim().ToUpperInvariant() }
        }
        $notes = Read-Host 'Notes / evidence filename (optional)'
        $combined = @($autoNote, $notes) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        $stepResults.Add([ordered]@{
            id     = $wf.id
            title  = $wf.title
            status = $status
            notes  = ($combined -join ' | ')
        })
    }
} else {
    foreach ($wf in $workflows) {
        $st = if ($wf.id -eq '01-device-inventory') { 'PASS' } else { 'PENDING' }
        $nt = if ($wf.id -eq '01-device-inventory') { "Captured read-only inventory of $($inventoryBefore.Count) physical disk(s)." } else { 'Awaiting owner physical execution.' }
        $stepResults.Add([ordered]@{
            id     = $wf.id
            title  = $wf.title
            status = $st
            notes  = $nt
        })
    }
}

$osInfo = [System.Environment]::OSVersion.VersionString
$evidence = [ordered]@{
    schema                = 1
    product               = 'ForgerEMS'
    version               = $appVersion
    platform              = 'Windows'
    osVersion             = $osInfo
    capturedUtc           = (Get-Date).ToUniversalTime().ToString('o')
    readOnlyCollector     = $true
    selectedDisposableUsb = [ordered]@{
        label               = $selectedDiskLabel
        stableIdentityToken = $selectedToken
        reconnectVerified   = $reconnectVerified
    }
    diskInventory         = $inventoryBefore
    workflows             = $stepResults
}

$jsonFile = Join-Path $outRoot 'certification-evidence.json'
$evidence | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $jsonFile -Encoding UTF8

$md = New-Object System.Collections.Generic.List[string]
$md.Add("# ForgerEMS v$appVersion — Physical Hardware Certification Evidence (Windows)")
$md.Add('')
$md.Add("- **Captured UTC:** $($evidence.capturedUtc)")
$md.Add("- **OS:** $osInfo")
$md.Add("- **Collector safety:** Strictly read-only (zero writes/erases performed by collector)")
$md.Add("- **Selected Disposable USB:** $(if ($selectedDiskLabel) { "$selectedDiskLabel (`$selectedToken`)" } else { 'None selected yet' })")
$md.Add("- **Reconnect Identity Re-verified:** $reconnectVerified")
$md.Add('')
$md.Add('## Sanitized Disk Inventory (Read-Only)')
$md.Add('')
$md.Add('| Disk | Name | Bus | Size (GiB) | Style | Protected | Eligible USB | Stable Identity Token |')
$md.Add('| --- | --- | --- | --- | --- | --- | --- | --- |')
foreach ($d in $inventoryBefore) {
    $md.Add("| $($d.diskNumber) | $($d.friendlyName) | $($d.busType) | $($d.sizeGiB) | $($d.partitionStyle) | $($d.protected) | $($d.eligibleDisposableUsb) | ``$($d.stableIdentityToken)`` |")
}
$md.Add('')
$md.Add('## 12-Step Physical Certification Matrix')
$md.Add('')
$md.Add('| Step | Workflow | Status | Notes / Evidence |')
$md.Add('| --- | --- | --- | --- |')
foreach ($s in $stepResults) {
    $md.Add("| $($s.id) | $($s.title) | **$($s.status)** | $($s.notes -replace '\|', '/') |")
}

$mdFile = Join-Path $outRoot 'certification-checklist.md'
$md | Set-Content -LiteralPath $mdFile -Encoding UTF8

$shaLines = foreach ($f in @($jsonFile, $mdFile)) {
    $h = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant()
    "$h  $(Split-Path -Leaf $f)"
}
$shaFile = Join-Path $outRoot 'evidence-checksums.sha256'
$shaLines | Set-Content -LiteralPath $shaFile -Encoding ASCII

Write-Host "`nEvidence saved under: $outRoot" -ForegroundColor Green
Write-Host "  - $jsonFile"
Write-Host "  - $mdFile"
Write-Host "  - $shaFile"
