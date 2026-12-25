#requires -Version 5.1
<#
.SYNOPSIS
Lists physical disks, or erases one USB disk and formats it as a single exFAT volume.

.DESCRIPTION
-List writes a JSON array describing every disk.

-Erase destroys everything on one disk. It needs administrator rights, the disk's number,
identity and size exactly as listed, and the confirmation phrase "ERASE DISK <number>". The
rules below are applied to the live disk immediately before anything is changed.
#>
[CmdletBinding()]
param(
    [switch]$List,
    [switch]$Erase,
    [int]$DiskNumber = -1,
    [string]$UniqueId = "",
    [string]$SerialNumber = "",
    [switch]$CheckSerial,
    [long]$SizeBytes = 0,
    [string]$Confirmation = "",
    [string]$ApplicationDrive = "",
    [ValidatePattern('^[A-Za-z0-9_\-]{1,11}$')]
    [string]$Label = "FORGEREMS",
    [string]$ResultPath = ""
)

$ErrorActionPreference = "Stop"

function Get-UsbDiskList {
    @(Get-Disk | Sort-Object Number | ForEach-Object {
        $disk = $_
        $volumes = @(Get-Partition -DiskNumber $disk.Number -ErrorAction SilentlyContinue | ForEach-Object {
            $volume = $_ | Get-Volume -ErrorAction SilentlyContinue
            [pscustomobject]@{
                letter     = if ([int][char]$_.DriveLetter -ne 0) { [string]$_.DriveLetter } else { "" }
                label      = if ($volume) { [string]$volume.FileSystemLabel } else { "" }
                fileSystem = if ($volume) { [string]$volume.FileSystem } else { "" }
                sizeBytes  = [long]$_.Size
            }
        })
        [pscustomobject]@{
            number       = [int]$disk.Number
            uniqueId     = ([string]$disk.UniqueId).Trim()
            serialNumber = ([string]$disk.SerialNumber).Trim()
            model        = [string]$disk.FriendlyName
            sizeBytes    = [long]$disk.Size
            busType      = [string]$disk.BusType
            isSystem     = [bool]$disk.IsSystem
            isBoot       = [bool]$disk.IsBoot
            isReadOnly   = [bool]$disk.IsReadOnly
            isOffline    = [bool]$disk.IsOffline
            volumes      = $volumes
        }
    })
}

function Test-UsbBus {
    param([Parameter(Mandatory)]$Disk)

    # Automated tests can only make virtual disks. The switch unlocks those and nothing else.
    $Disk.busType -eq 'USB' -or
        ($env:FORGEREMS_ERASE_ALLOW_VIRTUAL_DISK -eq '1' -and $Disk.busType -eq 'File Backed Virtual')
}

function Get-EraseBlockReason {
    param(
        [Parameter(Mandatory)]$Disk,
        [Parameter(Mandatory)][object[]]$AllDisks
    )

    if ($Disk.isSystem -or $Disk.isBoot) { return "This is the disk the computer starts or runs from." }
    if (-not (Test-UsbBus -Disk $Disk)) { return "Only USB drives can be erased here." }

    $letters = @($Disk.volumes | ForEach-Object { $_.letter } | Where-Object { $_ })
    $system = ([string]$env:SystemDrive).TrimEnd(':')
    if ($letters -contains 'C' -or ($system -and $letters -contains $system)) {
        return "This disk holds the drive Windows runs from."
    }

    if ($PSScriptRoot -match '^([A-Za-z]):' -and $letters -contains $Matches[1]) {
        return "ForgerEMS is running from this disk. Start it from the computer to erase this drive."
    }

    $appLetter = ([string]$ApplicationDrive).Trim().TrimEnd('\', ':')
    if ($appLetter.Length -eq 1 -and $letters -contains $appLetter) {
        return "ForgerEMS is running from this disk. Start it from the computer to erase this drive."
    }

    if ($Disk.isReadOnly) { return "This disk is write-protected." }
    if ($Disk.isOffline) { return "This disk is offline. Bring it online before erasing." }
    if ($Disk.sizeBytes -lt 1GB) { return "This disk is smaller than 1 GB." }

    $others = @($AllDisks | Where-Object { $_.number -ne $Disk.number })
    if (-not $Disk.uniqueId) {
        if (@($others | Where-Object { Test-UsbBus -Disk $_ }).Count -gt 0) {
            return "This disk reports no identity, so it cannot be told from the other USB drive. Unplug the other one."
        }
    }
    elseif (@($others | Where-Object { $_.uniqueId -eq $Disk.uniqueId }).Count -gt 0) {
        return "Two drives report the same identity. Unplug the one you do not want erased, then refresh."
    }

    return $null
}

function Write-DiskResult {
    param([Parameter(Mandatory)]$Value)

    $json = ConvertTo-Json -InputObject $Value -Depth 6 -Compress
    if ($ResultPath) {
        [IO.File]::WriteAllText($ResultPath, $json)
    }
    else {
        Write-Output $json
    }
}

if ($List -eq $Erase) {
    throw "Use exactly one of -List or -Erase."
}

if ($List) {
    Write-DiskResult -Value @(Get-UsbDiskList)
    return
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Erasing a drive needs administrator rights. Nothing was erased."
    }

    $all = @(Get-UsbDiskList)
    $disk = $all | Where-Object { $_.number -eq $DiskNumber } | Select-Object -First 1
    if (-not $disk) {
        throw "There is no disk $DiskNumber now. Nothing was erased."
    }

    $expectedUniqueId = ([string]$UniqueId).Trim()
    $expectedSerial = ([string]$SerialNumber).Trim()
    $serialMismatch = ($CheckSerial -or -not [string]::IsNullOrWhiteSpace($expectedSerial)) -and
                      (-not [string]::Equals($disk.serialNumber, $expectedSerial, [System.StringComparison]::OrdinalIgnoreCase))
    if ($disk.uniqueId -ne $expectedUniqueId -or $disk.sizeBytes -ne $SizeBytes -or $serialMismatch) {
        throw "Disk $DiskNumber is not the one that was confirmed. Nothing was erased."
    }

    $reason = Get-EraseBlockReason -Disk $disk -AllDisks $all
    if ($reason) {
        throw "$reason Nothing was erased."
    }

    if ($Confirmation -cne "ERASE DISK $DiskNumber") {
        throw "The confirmation phrase does not match. Nothing was erased."
    }

    Write-Host "Erasing disk $DiskNumber ($($disk.model))..."
    if ((Get-Disk -Number $DiskNumber).PartitionStyle -ne 'RAW') {
        Clear-Disk -Number $DiskNumber -RemoveData -RemoveOEM -Confirm:$false
    }

    # Removable media keeps its partition style through Clear-Disk; other disks need one.
    if ((Get-Disk -Number $DiskNumber).PartitionStyle -eq 'RAW') {
        $style = if ($disk.sizeBytes -gt 2TB) { 'GPT' } else { 'MBR' }
        Initialize-Disk -Number $DiskNumber -PartitionStyle $style
    }

    Write-Host "Creating the volume..."
    # Format before giving it a letter, so Windows does not offer to format it for us.
    $partition = New-Partition -DiskNumber $DiskNumber -UseMaximumSize
    $null = Format-Volume -Partition $partition -FileSystem exFAT -NewFileSystemLabel $Label -Confirm:$false -Force
    $partition | Add-PartitionAccessPath -AssignDriveLetter

    $letter = ""
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        $refreshed = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $partition.PartitionNumber -ErrorAction SilentlyContinue
        if ($refreshed -and [int][char]$refreshed.DriveLetter -ne 0) {
            $letter = [string]$refreshed.DriveLetter
            break
        }

        Start-Sleep -Milliseconds 500
    }

    if ([string]::IsNullOrWhiteSpace($letter)) {
        throw "The drive was formatted, but Windows did not assign a drive letter. Reconnect the drive or assign a letter in Disk Management, then run Setup USB."
    }

    Write-DiskResult -Value ([pscustomobject]@{ ok = $true; driveLetter = $letter; message = "" })
}
catch {
    Write-DiskResult -Value ([pscustomobject]@{ ok = $false; driveLetter = ""; message = [string]$_.Exception.Message })
    exit 1
}
