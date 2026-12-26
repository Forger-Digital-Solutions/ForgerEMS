<#
.SYNOPSIS
    Non-destructive Windows physical USB certification runner for ForgerEMS (default target: J:).

.DESCRIPTION
    Executes safe, read-only hardware identification by default and optional non-destructive
    preservation/toolkit/speed checks when -RunWriteTests is explicitly specified.

    HARD SAFETY BOUNDARIES (ALWAYS ENFORCED):
    - NEVER formats, wipes, repartitions, or runs diskpart/Clear-Disk/Format-Volume.
    - NEVER installs Ventoy or executes Full Rebuild Mode C2 (Erase and Rebuild Entire USB).
    - NEVER runs whole-device destructive fake-capacity tests.
    - REFUSES system drives, boot volumes, recovery/EFI/VTOYEFI partitions, internal buses
      (NVMe, SATA, SAS, RAID, Spaces, Virtual), read-only disks, offline disks, or ambiguous targets.
    - NEVER modifies existing user files; optional write tests operate only inside a uniquely named
      disposable folder (_forgerems_qa_disposable_<id>) and verify bit-for-bit preservation via SHA-256.

.PARAMETER DriveLetter
    Single drive letter to inspect/certify (default: 'J').

.PARAMETER OutputDir
    Directory where Markdown and JSON certification reports are written (default: LocalAppData/ForgerEMS/PrivateUsbReports).

.PARAMETER RunWriteTests
    Opt-in switch to run non-destructive disposable-folder preservation, small read/write speed
    sanity check, and read-only toolkit marker inspection after re-verifying disk identity.
    Existing files outside the disposable folder are never touched.

.PARAMETER ForgerEmsInstallDir
    Optional path to an installed ForgerEMS directory (auto-detected from Program Files if omitted).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J
    Runs strictly read-only hardware identification, protection checks, and inventory on J:.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\tools\Test-PhysicalUsbSafe.ps1 -DriveLetter J -RunWriteTests
    Runs read-only identification plus safe disposable-folder write/preservation checks on J:.
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z]$')]
    [string]$DriveLetter = 'J',

    [string]$OutputDir = '',

    [switch]$RunWriteTests,

    [string]$ForgerEmsInstallDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($RunWriteTests -and -not $PSBoundParameters.ContainsKey('DriveLetter')) {
    throw 'Specify the confirmed disposable drive explicitly. No default write target.'
}
$letter = $DriveLetter.ToUpperInvariant()
$rootPath = "${letter}:\"
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $env:LOCALAPPDATA 'ForgerEMS\PrivateUsbReports'
}
$timestampUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$fileStamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd_HHmmssZ')

$results = New-Object System.Collections.Generic.List[object]

function Add-Check {
    param(
        [string]$Id,
        [string]$Name,
        [ValidateSet('PASS', 'FAIL', 'SKIP', 'WARN')]
        [string]$Status,
        [string]$Detail
    )
    $entry = [PSCustomObject]@{
        id     = $Id
        name   = $Name
        status = $Status
        detail = $Detail
    }
    $results.Add($entry) | Out-Null
    $color = switch ($Status) {
        'PASS' { 'Green' }
        'FAIL' { 'Red' }
        'WARN' { 'Yellow' }
        default { 'Cyan' }
    }
    Write-Host ("[{0}] {1} - {2}: {3}" -f $Status, $Id, $Name, $Detail) -ForegroundColor $color
}

function Get-UsbIdentitySnapshot {
    param([string]$TargetLetter)

    $sysDriveLetter = ($env:SystemDrive -replace '[:\\]', '').ToUpperInvariant()
    if ($TargetLetter -in 'C','K','Z' -or $TargetLetter -eq $sysDriveLetter) {
        throw "SAFETY BLOCK: ${TargetLetter}: is reserved or the Windows SystemDrive ($env:SystemDrive). Refusing immediately."
    }

    $volume = Get-Volume -DriveLetter $TargetLetter -ErrorAction Stop
    $partitions = @(Get-Partition -DriveLetter $TargetLetter -ErrorAction Stop)
    if ($partitions.Count -ne 1) {
        throw "SAFETY BLOCK: Expected exactly 1 partition for ${TargetLetter}:, found $($partitions.Count). Ambiguous target refused."
    }

    $partition = $partitions[0]
    $disk = Get-Disk -Number $partition.DiskNumber -ErrorAction Stop
    $allPartitionsOnDisk = @(Get-Partition -DiskNumber $disk.Number -ErrorAction Stop | Sort-Object PartitionNumber)

    $hasSystemOrBootPartition = $false
    $partitionSummary = @()
    foreach ($p in $allPartitionsOnDisk) {
        $pVol = $null
        try {
            $pVol = $p | Get-Volume -ErrorAction SilentlyContinue
        } catch {
            $pVol = $null
        }
        $pType = [string]$p.Type
        $isSpecial = ($p.IsSystem -or $p.IsBoot -or $p.IsActive -or $pType -match 'System|Recovery|Reserved')
        if ($p.IsSystem -or $p.IsBoot) {
            $hasSystemOrBootPartition = $true
        }
        $partitionSummary += [PSCustomObject]@{
            partitionNumber = $p.PartitionNumber
            driveLetter     = if ($p.DriveLetter) { [string]$p.DriveLetter } else { '' }
            label           = if ($pVol) { [string]$pVol.FileSystemLabel } else { '' }
            fileSystem      = if ($pVol) { [string]$pVol.FileSystem } else { '' }
            sizeBytes       = [int64]$p.Size
            type            = $pType
            gptType         = [string]$p.GptType
            isSystem        = [bool]$p.IsSystem
            isBoot          = [bool]$p.IsBoot
            isSpecial       = [bool]$isSpecial
            accessPaths     = @($p.AccessPaths)
        }
    }

    $wmiLogical = Get-CimInstance -ClassName Win32_LogicalDisk -Filter "DeviceID='${TargetLetter}:'" -ErrorAction SilentlyContinue
    $volumeLabel = [string]$volume.FileSystemLabel

    $blockReasons = New-Object System.Collections.Generic.List[string]
    $id = ([string]$disk.UniqueId).Trim()
    if (-not $id -or @(Get-Disk -ErrorAction Stop | Where-Object { ([string]$_.UniqueId).Trim() -eq $id }).Count -ne 1) {
        $blockReasons.Add('Missing or duplicated physical disk identity')
    }
    if (@($allPartitionsOnDisk | Where-Object {
        $_.DriveLetter -in 'C','K','Z' -or $_.MbrType -in 39,239 -or $_.Type -match 'Recovery|System' -or
        ([string]$_.GptType).Trim('{}') -in 'de94bba4-06d1-4d40-a16a-bfd50179d6ac','c12a7328-f81f-11d2-ba4b-00a0c93ec93b'
    }).Count -gt 0) { $blockReasons.Add('Protected sibling partition') }
    if ($disk.IsSystem) { $blockReasons.Add('Physical disk is marked IsSystem') }
    if ($disk.IsBoot) { $blockReasons.Add('Physical disk is marked IsBoot') }
    if ($hasSystemOrBootPartition) { $blockReasons.Add('Physical disk contains a System or Boot partition') }
    if ($disk.IsOffline) { $blockReasons.Add('Physical disk is offline') }
    if ($disk.IsReadOnly) { $blockReasons.Add('Physical disk is read-only') }
    if ($disk.BusType -ne 'USB') { $blockReasons.Add("BusType is '$($disk.BusType)' (only 'USB' is authorized)") }
    if ($volumeLabel -eq 'VTOYEFI') { $blockReasons.Add('Volume label is VTOYEFI (Ventoy EFI boot partition)') }
    if ([string]$partition.Type -match 'System|Recovery|Reserved') {
        $blockReasons.Add("Partition type '$($partition.Type)' is a protected system/recovery partition")
    }

    return [PSCustomObject]@{
        driveLetter        = $TargetLetter
        rootPath           = "${TargetLetter}:\"
        volumeLabel        = $volumeLabel
        fileSystem         = [string]$volume.FileSystem
        driveType          = [string]$volume.DriveType
        volumeUniqueId     = [string]$volume.UniqueId
        volumeSerial       = if ($wmiLogical) { [string]$wmiLogical.VolumeSerialNumber } else { '' }
        sizeBytes          = [int64]$volume.Size
        freeBytes          = [int64]$volume.SizeRemaining
        diskNumber         = [int]$disk.Number
        friendlyName       = [string]$disk.FriendlyName
        manufacturer       = [string]$disk.Manufacturer
        model              = [string]$disk.Model
        serialNumber       = ([string]$disk.SerialNumber).Trim()
        diskUniqueId       = ([string]$disk.UniqueId).Trim()
        busType            = [string]$disk.BusType
        partitionStyle     = [string]$disk.PartitionStyle
        diskSizeBytes      = [int64]$disk.Size
        isSystem           = [bool]$disk.IsSystem
        isBoot             = [bool]$disk.IsBoot
        isOffline          = [bool]$disk.IsOffline
        isReadOnly         = [bool]$disk.IsReadOnly
        accessPaths        = @($partition.AccessPaths)
        partitions         = $partitionSummary
        isSafeUsbTarget    = ($blockReasons.Count -eq 0)
        blockReasons       = $blockReasons.ToArray()
    }
}

function Assert-SamePhysicalUsb {
    param(
        [object]$Baseline,
        [object]$Current
    )
    if (-not $Current.isSafeUsbTarget) {
        throw "SAFETY BLOCK on revalidation: $($Current.blockReasons -join '; ')"
    }
    if ([string]::IsNullOrWhiteSpace($Baseline.serialNumber) -and [string]::IsNullOrWhiteSpace($Baseline.diskUniqueId)) {
        throw 'No stable physical identifier. Refusing writes.'
    }
    if ($Baseline.volumeUniqueId -ne $Current.volumeUniqueId -or
        $Baseline.volumeSerial -ne $Current.volumeSerial -or
        $Baseline.fileSystem -ne $Current.fileSystem -or
        $Baseline.sizeBytes -ne $Current.sizeBytes -or
        $Baseline.diskNumber -ne $Current.diskNumber -or
        $Baseline.diskUniqueId -ne $Current.diskUniqueId -or
        $Baseline.serialNumber -ne $Current.serialNumber -or
        $Baseline.diskSizeBytes -ne $Current.diskSizeBytes -or
        $Baseline.volumeLabel -ne $Current.volumeLabel) {
        throw "DRIVE SWAP DETECTED on $($Baseline.driveLetter):! Expected Disk #$($Baseline.diskNumber) ($($Baseline.friendlyName), original identity) but found Disk #$($Current.diskNumber) ($($Current.friendlyName), changed identity). Aborting immediately."
    }
}

Write-Host "=== ForgerEMS Non-Destructive Physical USB Certification (${letter}:) ===" -ForegroundColor White
Write-Host "Timestamp (UTC): $timestampUtc"
Write-Host "Mode: $(if ($RunWriteTests) { 'READ-ONLY INSPECTION + SAFE DISPOSABLE-FOLDER WRITE TESTS' } else { 'STRICTLY READ-ONLY INSPECTION' })"
Write-Host ""

# 1. Host Workstation Identity
$osInfo = Get-CimInstance -ClassName Win32_OperatingSystem
$csInfo = Get-CimInstance -ClassName Win32_ComputerSystem
$cpuInfo = Get-CimInstance -ClassName Win32_Processor | Select-Object -First 1
$hostSnapshot = [PSCustomObject]@{
    osCaption     = [string]$osInfo.Caption
    osVersion     = [string]$osInfo.Version
    osBuild       = [string]$osInfo.BuildNumber
    osArch        = [string]$osInfo.OSArchitecture
    psVersion     = $PSVersionTable.PSVersion.ToString()
    manufacturer  = [string]$csInfo.Manufacturer
    model         = [string]$csInfo.Model
    cpu           = if ($cpuInfo) { [string]$cpuInfo.Name } else { '' }
    totalRamBytes = [int64]$csInfo.TotalPhysicalMemory
}
Add-Check -Id 'HOST-01' -Name 'Windows Workstation Identity' -Status 'PASS' -Detail "$($hostSnapshot.osCaption) Build $($hostSnapshot.osBuild) ($($hostSnapshot.osArch)) | $($hostSnapshot.manufacturer) $($hostSnapshot.model) | PowerShell $($hostSnapshot.psVersion)"

# Check ForgerEMS installation presence (read-only)
$candidateDirs = @()
if (-not [string]::IsNullOrWhiteSpace($ForgerEmsInstallDir)) { $candidateDirs += $ForgerEmsInstallDir }
$candidateDirs += @(
    (Join-Path $env:ProgramFiles 'ForgerEMS'),
    (Join-Path $env:LOCALAPPDATA 'Programs\ForgerEMS')
)
$foundInstall = $null
foreach ($dir in $candidateDirs) {
    $exe = Join-Path $dir 'ForgerEMS.exe'
    if (Test-Path -LiteralPath $exe) {
        $vi = (Get-Item -LiteralPath $exe).VersionInfo
        $foundInstall = [PSCustomObject]@{
            path        = $exe
            fileVersion = $vi.FileVersion
            productVer  = $vi.ProductVersion
        }
        break
    }
}
if ($foundInstall) {
    Add-Check -Id 'HOST-02' -Name 'Installed ForgerEMS Binary' -Status 'PASS' -Detail "$($foundInstall.path) (Version: $($foundInstall.productVer))"
} else {
    Add-Check -Id 'HOST-02' -Name 'Installed ForgerEMS Binary' -Status 'WARN' -Detail 'ForgerEMS.exe not found in standard Program Files / LocalAppData paths (pass -ForgerEmsInstallDir if portable).'
}

# 2. Target Drive Mandatory Identification & Hardware Protection
$baseline = $null
try {
    $baseline = Get-UsbIdentitySnapshot -TargetLetter $letter
} catch {
    Add-Check -Id 'USB-ID' -Name "Target ${letter}: Identification" -Status 'FAIL' -Detail $_.Exception.Message
    throw
}

if (-not $baseline.isSafeUsbTarget) {
    $reasonText = $baseline.blockReasons -join '; '
    Add-Check -Id 'USB-SAFE' -Name "Hardware Protection Gate (${letter}:)" -Status 'FAIL' -Detail "REFUSED: $reasonText"
    throw "Target ${letter}: failed hardware protection gate: $reasonText"
}

$capGiB = [math]::Round($baseline.sizeBytes / 1GB, 2)
$freeGiB = [math]::Round($baseline.freeBytes / 1GB, 2)
Add-Check -Id 'USB-ID' -Name "Physical USB Identity (${letter}:)" -Status 'PASS' -Detail "Disk #$($baseline.diskNumber) | $($baseline.friendlyName) | Bus=$($baseline.busType) | FS=$($baseline.fileSystem) | Label='$($baseline.volumeLabel)' | Capacity=${capGiB} GiB | Free=${freeGiB} GiB | Serial='$($baseline.serialNumber)' | Style=$($baseline.partitionStyle)"
Add-Check -Id 'USB-SAFE' -Name "Hardware Protection Gate (${letter}:)" -Status 'PASS' -Detail "Verified removable USB disk; IsSystem=False, IsBoot=False, IsReadOnly=False, not SystemDrive, not VTOYEFI."

# 3. Read-only Inventory of Existing Content on J:
$topEntries = @(Get-ChildItem -LiteralPath $rootPath -Force -ErrorAction Stop)
$existingInventory = @($topEntries | ForEach-Object {
    [PSCustomObject]@{
        name        = $_.Name
        isDirectory = $_.PSIsContainer
        lengthBytes = if ($_.PSIsContainer) { 0 } else { [int64]$_.Length }
        lastWrite   = $_.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
})
$hasExistingData = ($existingInventory.Count -gt 0)
$existingNames = ($existingInventory | Select-Object -First 15 | ForEach-Object { $_.name }) -join ', '
if ($existingInventory.Count -gt 15) { $existingNames += " (+$($existingInventory.Count - 15) more)" }
Add-Check -Id 'USB-INV' -Name "Read-Only Content Inventory (${letter}:)" -Status 'PASS' -Detail $(if ($hasExistingData) { "Found $($existingInventory.Count) top-level item(s): $existingNames. Existing data MUST be preserved." } else { "Volume is currently empty (0 top-level items)." })

# Verify ForgerEMS toolkit markers if already present (read-only)
# The full health tool creates reports on the target. Reuse the inventory instead.
$marker = @($topEntries | Where-Object {
    $_.Name -eq '_forgerems' -and $_.PSIsContainer -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
})
Add-Check -Id 'TEST-C-RO' -Name 'Toolkit directory marker only' -Status $(if ($marker.Count) { 'PASS' } else { 'SKIP' }) -Detail "Ordinary _forgerems directories found: $($marker.Count). Toolkit health was not tested."

function Assert-ProbeDirectory([string]$Path) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    if ($Path -ne $disposableDir -and $parent -ne $disposableDir) { throw "Unexpected probe directory: $Path" }
    foreach ($candidate in @($disposableDir, $Path)) {
        $attr = [IO.File]::GetAttributes($candidate)
        if (($attr -band [IO.FileAttributes]::ReparsePoint) -or -not ($attr -band [IO.FileAttributes]::Directory)) {
            throw "Unsafe probe directory: $candidate"
        }
    }
}

function Write-NewProbe([string]$Path, [byte[]]$Bytes) {
    Assert-ProbeDirectory ([IO.Path]::GetDirectoryName($Path))
    $stream = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $stream.Write($Bytes, 0, $Bytes.Length) } finally { $stream.Dispose() }
}

# 4. Optional Safe Non-Destructive Write & File Preservation Tests (Disposable Subfolder ONLY)
if (-not $RunWriteTests) {
    Add-Check -Id 'TEST-D' -Name 'Disposable-Folder File Preservation & Write Check' -Status 'SKIP' -Detail 'Skipped (strictly read-only mode). Re-run with -RunWriteTests to test disposable-folder writes without touching existing user files.'
    Add-Check -Id 'TEST-E' -Name 'Non-Destructive Free-Space Read/Write Sanity Check' -Status 'SKIP' -Detail 'Skipped (strictly read-only mode). Re-run with -RunWriteTests.'
} else {
    # Revalidate physical disk identity immediately before writing
    $recheck = Get-UsbIdentitySnapshot -TargetLetter $letter
    Assert-SamePhysicalUsb -Baseline $baseline -Current $recheck

    if ($recheck.freeBytes -lt (64MB)) {
        Add-Check -Id 'TEST-D' -Name 'Disposable-Folder File Preservation & Write Check' -Status 'FAIL' -Detail "Insufficient free space ($([math]::Round($recheck.freeBytes / 1MB, 1)) MB < 64 MB minimum)."
    } else {
        $disposableDir = Join-Path $rootPath ("_forgerems_qa_disposable_" + ([guid]::NewGuid().ToString('N')))
        New-Item -ItemType Directory -Path $disposableDir -ErrorAction Stop | Out-Null
        $createdDirs = @()
        $beforeHashes = @{}
        try {

            # Create sentinel files inside the disposable directory only (never touching root user files)
            $sentinelRelPaths = @(
                'README.txt',
                'Docs\notes.txt',
                '_logs\mine.txt',
                '_reports\mine.txt'
            )
            foreach ($rel in $sentinelRelPaths) {
                $full = Join-Path $disposableDir $rel
                $parent = [IO.Path]::GetDirectoryName($full)
                Assert-ProbeDirectory $disposableDir
                if ($parent -ne $disposableDir) {
                    New-Item -ItemType Directory -Path $parent -ErrorAction Stop | Out-Null
                    $createdDirs += $parent
                }
                Write-NewProbe $full ([Text.Encoding]::UTF8.GetBytes("ForgerEMS QA Sentinel [$timestampUtc] :: $rel"))
                $beforeHashes[$rel] = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash
            }

            # Revalidate disk before 16 MiB non-destructive write/read/verify benchmark inside disposable folder
            $recheck2 = Get-UsbIdentitySnapshot -TargetLetter $letter
            Assert-SamePhysicalUsb -Baseline $baseline -Current $recheck2

            $benchFile = Join-Path $disposableDir 'forgerems-safe-io-probe.bin'
            $probeBytes = New-Object byte[] (16MB)
            $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
            try { $rng.GetBytes($probeBytes) } finally { $rng.Dispose() }
            $sha = [System.Security.Cryptography.SHA256]::Create()
            try {
                $expectedProbeHash = ([BitConverter]::ToString($sha.ComputeHash($probeBytes))) -replace '-', ''

                $swWrite = [System.Diagnostics.Stopwatch]::StartNew()
                Write-NewProbe $benchFile $probeBytes
                $beforeHashes['forgerems-safe-io-probe.bin'] = $expectedProbeHash
                $swWrite.Stop()

                $swRead = [System.Diagnostics.Stopwatch]::StartNew()
                $readBack = [System.IO.File]::ReadAllBytes($benchFile)
                $swRead.Stop()
                $actualProbeHash = ([BitConverter]::ToString($sha.ComputeHash($readBack))) -replace '-', ''
            } finally {
                $sha.Dispose()
            }


            if ($actualProbeHash -ne $expectedProbeHash) {
                Add-Check -Id 'TEST-E' -Name 'Non-Destructive 16 MiB I/O Integrity Probe' -Status 'FAIL' -Detail "SHA-256 mismatch on 16 MiB write/read probe! Expected $expectedProbeHash, got $actualProbeHash."
            } else {
                $writeMBs = [math]::Round(16.0 / [math]::Max(0.001, $swWrite.Elapsed.TotalSeconds), 1)
                $readMBs = [math]::Round(16.0 / [math]::Max(0.001, $swRead.Elapsed.TotalSeconds), 1)
                Add-Check -Id 'TEST-E' -Name 'Non-Destructive 16 MiB I/O Integrity Probe' -Status 'PASS' -Detail "16 MiB write/read SHA-256 verified clean (write ${writeMBs} MB/s, read ${readMBs} MB/s). Note: does NOT replace Full Free-Space Validation for counterfeit detection."
            }

            # Verify sentinel files untouched bit-for-bit
            $mismatches = @()
            foreach ($rel in $sentinelRelPaths) {
                $full = Join-Path $disposableDir $rel
                if (-not (Test-Path -LiteralPath $full) -or ((Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ne $beforeHashes[$rel])) {
                    $mismatches += $rel
                }
            }
            if ($mismatches.Count -eq 0) {
                Add-Check -Id 'TEST-D' -Name 'Disposable-Folder File Preservation Check' -Status 'PASS' -Detail "All $($sentinelRelPaths.Count) disposable sentinel files matched SHA-256 before and after probe; zero user files touched."
            } else {
                Add-Check -Id 'TEST-D' -Name 'Disposable-Folder File Preservation Check' -Status 'FAIL' -Detail "Modified/missing sentinel files: $($mismatches -join ', ')"
            }
        } finally {
            # Never recurse into unknown content or delete changed files, even on failure.
            Assert-SamePhysicalUsb $baseline (Get-UsbIdentitySnapshot -TargetLetter $letter)
            foreach ($rel in $beforeHashes.Keys) {
                $full = Join-Path $disposableDir $rel
                Assert-ProbeDirectory ([IO.Path]::GetDirectoryName($full))
                if (([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint) -or
                    (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ne $beforeHashes[$rel]) {
                    throw "Preserving changed probe file: $full"
                }
                [IO.File]::Delete($full)
            }
            foreach ($dir in ($createdDirs + @($disposableDir))) {
                Assert-ProbeDirectory $dir
                [IO.Directory]::Delete($dir, $false)
            }
        }
    }
}

# 5. Explicitly record blocked destructive tests requiring owner sign-off
Add-Check -Id 'TEST-G-GATE' -Name 'Destructive Operations Gate (Mode C2 / Format / Ventoy / Full Fake-Capacity Wipe)' -Status 'SKIP' -Detail 'Not executed by design. Requires explicit owner confirmation after backing up any needed data on target USB.'

# 6. Write Markdown + JSON certification evidence reports
$OutputDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
if ([IO.Path]::GetPathRoot($OutputDir) -ne ($env:SystemDrive + '\')) {
    throw 'Save private reports on the Windows system drive, outside the USB.'
}
for ($dir = [IO.DirectoryInfo]$OutputDir; $null -ne $dir; $dir = $dir.Parent) {
    if ($dir.Exists -and ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Refusing linked report path.' }
}
[IO.Directory]::CreateDirectory($OutputDir) | Out-Null
$jsonPath = Join-Path $OutputDir "physical-usb-${letter}-${fileStamp}.json"
$mdPath = Join-Path $OutputDir "physical-usb-${letter}-${fileStamp}.md"

$reportObj = [PSCustomObject]@{
    timestampUtc      = $timestampUtc
    mode              = if ($RunWriteTests) { 'safe-write-and-inspect' } else { 'read-only-inspect' }
    host              = $hostSnapshot
    forgerEmsInstall  = $foundInstall
    usbTarget         = $baseline
    existingInventory = $existingInventory
    checks            = $results.ToArray()
}
$reportObj | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $jsonPath -Encoding UTF8

$mdLines = New-Object System.Collections.Generic.List[string]
$mdLines.Add("# ForgerEMS Physical USB Hardware Certification (${letter}:)")
$mdLines.Add("")
$mdLines.Add("- **Executed (UTC):** $timestampUtc")
$mdLines.Add("- **Mode:** $($reportObj.mode)")
$mdLines.Add("- **Host:** $($hostSnapshot.osCaption) Build $($hostSnapshot.osBuild) ($($hostSnapshot.osArch)) — $($hostSnapshot.manufacturer) $($hostSnapshot.model)")
$mdLines.Add("- **ForgerEMS Installed:** $(if ($foundInstall) { "$($foundInstall.path) ($($foundInstall.productVer))" } else { 'Not detected in default install paths' })")
$mdLines.Add("")
$mdLines.Add("## Physical USB Identity (${letter}:)")
$mdLines.Add("")
$mdLines.Add("| Field | Value |")
$mdLines.Add("| --- | --- |")
$mdLines.Add("| Drive Letter | `${letter}:` |")
$mdLines.Add("| Volume Label | ``$($baseline.volumeLabel)`` |")
$mdLines.Add("| Filesystem | ``$($baseline.fileSystem)`` |")
$mdLines.Add("| Total Capacity | ${capGiB} GiB ($($baseline.sizeBytes) bytes) |")
$mdLines.Add("| Free Capacity | ${freeGiB} GiB ($($baseline.freeBytes) bytes) |")
$mdLines.Add("| Physical Disk # | $($baseline.diskNumber) |")
$mdLines.Add("| Friendly Name / Model | $($baseline.friendlyName) |")
$mdLines.Add("| Serial Number | ``$($baseline.serialNumber)`` |")
$mdLines.Add("| Disk Unique ID | ``$($baseline.diskUniqueId)`` |")
$mdLines.Add("| Bus Type | $($baseline.busType) |")
$mdLines.Add("| Partition Style | $($baseline.partitionStyle) |")
$mdLines.Add("| IsSystem / IsBoot | $($baseline.isSystem) / $($baseline.isBoot) |")
$mdLines.Add("| Existing Data Present | $(if ($hasExistingData) { "Yes ($($existingInventory.Count) top-level item(s))" } else { 'No (empty)' }) |")
$mdLines.Add("")
$mdLines.Add("## Check Results")
$mdLines.Add("")
$mdLines.Add("| ID | Check | Status | Detail |")
$mdLines.Add("| --- | --- | --- | --- |")
foreach ($c in $results) {
    $safeDetail = ($c.detail -replace '\|', '\|')
    $mdLines.Add("| $($c.id) | $($c.name) | **$($c.status)** | $safeDetail |")
}
$mdLines.Add("")
$mdLines.Add("## Remaining Manual GUI & Owner-Gated Steps")
$mdLines.Add("")
$mdLines.Add("- Complete interactive GUI walkthrough rows 1–9 and 12 in `docs/production/PHYSICAL_USB_TEST.md` on this workstation.")
$mdLines.Add("- Destructive steps (Ventoy install, Mode C2 Erase & Rebuild Entire USB, whole-drive destructive fake-capacity check) require explicit owner approval after verifying no irreplaceable data remains on `${letter}:`.")

$mdLines | Set-Content -LiteralPath $mdPath -Encoding UTF8

Write-Host ""
Write-Host "Reports saved:" -ForegroundColor Green
Write-Host "  Markdown: $mdPath"
Write-Host "  JSON:     $jsonPath"

$failedCount = @($results | Where-Object { $_.status -eq 'FAIL' }).Count
if ($failedCount -gt 0) {
    exit 1
}
exit 0
