#requires -Version 5.1
<#
.SYNOPSIS
Exercises "erase and rebuild" against virtual disks on a disposable CI runner.

.DESCRIPTION
Creates one virtual disk file, puts files on it, and runs backend\Invoke-ForgerEMSUsbDisk.ps1
against that disk only: every refusal first, then the real erase, then the toolkit layout.
The script under test is allowed to touch virtual disks only through an environment variable
set here; physical disks on the runner stay refused. Needs administrator rights.
#>
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $repo 'backend\Invoke-ForgerEMSUsbDisk.ps1'
$vhd = Join-Path $env:RUNNER_TEMP 'forgerems-erase.vhd'
$result = Join-Path $env:RUNNER_TEMP 'forgerems-disk.json'

function Invoke-DiskPart([string[]]$commands) {
    $file = Join-Path $env:RUNNER_TEMP 'forgerems-erase-diskpart.txt'
    Set-Content -Path $file -Value $commands -Encoding ASCII
    diskpart.exe /s $file | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "diskpart failed with exit code $LASTEXITCODE" }
}

# The app runs the script with Windows PowerShell, so the test does too.
function Invoke-DiskScript([string[]]$arguments) {
    if (Test-Path $result) { Remove-Item $result -Force }
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script @arguments -ResultPath $result | Out-Host
    [pscustomobject]@{
        Code = $LASTEXITCODE
        Json = if (Test-Path $result) { Get-Content $result -Raw | ConvertFrom-Json } else { $null }
    }
}

function Check([bool]$condition, [string]$what) {
    if (-not $condition) { throw "FAIL  $what" }
    Write-Host "PASS  $what"
}

if (Test-Path $vhd) { Remove-Item $vhd -Force }
Invoke-DiskPart @(
    "create vdisk file=`"$vhd`" maximum=2048 type=expandable",
    'attach vdisk',
    'convert mbr',
    'create partition primary size=600',
    'format fs=ntfs quick label=OLDDATA',
    'assign',
    'create partition primary',
    'format fs=fat32 quick label=OLDMORE',
    'assign')

try {
    $env:FORGEREMS_ERASE_ALLOW_VIRTUAL_DISK = '1'
    $number = (Get-DiskImage -ImagePath $vhd | Get-Disk).Number
    $listed = (Invoke-DiskScript @('-List')).Json
    $disk = $listed | Where-Object { $_.number -eq $number }
    Check ($null -ne $disk -and $disk.volumes.Count -eq 2) "the virtual disk is listed with its two volumes"
    Check (@($listed | Where-Object { $_.isSystem -or $_.isBoot }).Count -ge 1) 'the runner''s own system disk is listed as such'

    $letters = @($disk.volumes.letter)
    foreach ($letter in $letters) { Set-Content "$($letter):\mine.txt" 'mine' }

    $good = @('-Erase', '-DiskNumber', "$number", '-UniqueId', $disk.uniqueId, '-SizeBytes', "$($disk.sizeBytes)", '-Confirmation', "ERASE DISK $number")
    function With([int]$index, [string]$value) { $copy = $good.Clone(); $copy[$index] = $value; $copy }
    function Refused($arguments, [string]$expected, [string]$what) {
        $run = Invoke-DiskScript $arguments
        Check ($run.Code -ne 0 -and -not $run.Json.ok -and $run.Json.message -match $expected) "refused: $what ($($run.Json.message))"
        foreach ($letter in $letters) { Check (Test-Path "$($letter):\mine.txt") "  and $($letter):\mine.txt is still there" }
    }

    Refused (With 4 'WRONG-IDENTITY') 'not the one that was confirmed' 'another disk identity'
    Refused (With 6 '12345') 'not the one that was confirmed' 'another size'
    Refused ($good + @('-CheckSerial', '-SerialNumber', 'WRONG-SERIAL')) 'not the one that was confirmed' 'another disk serial number'
    Refused ($good + @('-ApplicationDrive', $letters[0])) 'running from this disk' 'the drive ForgerEMS runs from'
    Refused (With 8 'ERASE DISK 999') 'phrase does not match' 'the phrase for another disk'
    Refused (With 8 "erase disk $number") 'phrase does not match' 'the phrase in the wrong case'

    $system = $listed | Where-Object { $_.isSystem -or $_.isBoot } | Select-Object -First 1
    Refused @('-Erase', '-DiskNumber', "$($system.number)", '-UniqueId', $system.uniqueId, '-SizeBytes', "$($system.sizeBytes)",
        '-Confirmation', "ERASE DISK $($system.number)") 'starts or runs from' 'the system disk'

    $env:FORGEREMS_ERASE_ALLOW_VIRTUAL_DISK = ''
    Refused $good 'Only USB drives' 'a disk that is not USB'
    $env:FORGEREMS_ERASE_ALLOW_VIRTUAL_DISK = '1'

    $run = Invoke-DiskScript $good
    Check ($run.Code -eq 0 -and $run.Json.ok) "the confirmed disk is erased ($($run.Json.message))"
    $new = $run.Json.driveLetter
    Check ([bool]$new) 'the new volume has a letter'
    $after = (Invoke-DiskScript @('-List')).Json | Where-Object { $_.number -eq $number }
    Check ($after.volumes.Count -eq 1 -and $after.volumes[0].fileSystem -eq 'exFAT' -and $after.volumes[0].label -eq 'FORGEREMS') 'one exFAT volume named FORGEREMS'
    Check (-not (Test-Path "$($new):\mine.txt")) 'the old files are gone'

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'backend\Setup_Toolkit.ps1') -DriveLetter $new -NonInteractive -LayoutOnly | Out-Host
    Check ($LASTEXITCODE -eq 0 -and (Test-Path "$($new):\_docs\ForgerEMS")) 'the toolkit is built on the erased drive'
}
finally {
    $env:FORGEREMS_ERASE_ALLOW_VIRTUAL_DISK = ''
    Invoke-DiskPart @("select vdisk file=`"$vhd`"", 'detach vdisk')
    Remove-Item $vhd -Force -ErrorAction SilentlyContinue
}
