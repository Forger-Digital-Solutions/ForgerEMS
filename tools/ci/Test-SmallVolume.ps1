#requires -Version 5.1
<#
.SYNOPSIS
Runs the drive-full and toolkit-layout tests on a small FAT32 virtual disk, on a CI runner.

.DESCRIPTION
Creates a 300 MB virtual disk file, formats it with diskpart, runs SmallVolumeTests against it
and removes it. diskpart only ever touches the virtual disk this script creates. Needs
administrator rights and a prior `dotnet build -c Release`.
#>
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$vhd = Join-Path $env:RUNNER_TEMP 'forgerems-small.vhd'
$letter = [char[]](90..68) | Where-Object { -not (Test-Path "$($_):\") } | Select-Object -First 1
if (-not $letter) { throw 'No free drive letter.' }

function Invoke-DiskPart([string[]]$commands) {
    $script = Join-Path $env:RUNNER_TEMP 'forgerems-diskpart.txt'
    Set-Content -Path $script -Value $commands -Encoding ASCII
    diskpart.exe /s $script | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "diskpart failed with exit code $LASTEXITCODE" }
}

if (Test-Path $vhd) { Remove-Item $vhd -Force }
Invoke-DiskPart @(
    "create vdisk file=`"$vhd`" maximum=300 type=fixed",
    'attach vdisk',
    'create partition primary',
    'format fs=fat32 quick label=FEMSSMALL',
    "assign letter=$letter")
try {
    if (-not (Test-Path "$($letter):\")) { throw "The virtual disk did not mount as $($letter):" }
    $env:FORGEREMS_SMALL_VOLUME = "$($letter):\"
    dotnet test (Join-Path $repo 'tests\ForgerEMS.Wpf.Tests') -c Release --no-build --filter FullyQualifiedName~SmallVolumeTests --logger 'console;verbosity=normal'
    if ($LASTEXITCODE -ne 0) { throw "The drive-full tests failed (exit $LASTEXITCODE)." }

    Write-Host '== Laying out a toolkit keeps the files already on the drive'
    $root = "$($letter):\"
    $notes = 'My own notes. Not written by ForgerEMS.'
    Set-Content (Join-Path $root 'README.txt') $notes
    New-Item -ItemType Directory -Force (Join-Path $root 'photos') | Out-Null
    Set-Content (Join-Path $root 'photos\holiday.txt') 'mine'
    New-Item -ItemType Directory -Force (Join-Path $root 'Docs') | Out-Null
    Set-Content (Join-Path $root 'Docs\tax-return.txt') 'mine'
    New-Item -ItemType Directory -Force (Join-Path $root 'Drivers\Audio') | Out-Null
    Set-Content (Join-Path $root 'Drivers\Audio\README.txt') 'mine'
    function Invoke-Layout {
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'backend\Setup_Toolkit.ps1') -DriveLetter $letter -NonInteractive -LayoutOnly | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Setup_Toolkit.ps1 failed (exit $LASTEXITCODE)." }
        if (-not (Test-Path (Join-Path $root '_docs\ForgerEMS'))) { throw 'The layout was not created.' }
    }
    Invoke-Layout
    if (-not (Test-Path (Join-Path $root 'README.txt'))) { throw "The toolkit layout deleted the user's README.txt." }
    if ((Get-Content (Join-Path $root 'README.txt') -Raw).Trim() -ne $notes) { throw "The toolkit layout changed the user's README.txt." }
    if ((Get-Content (Join-Path $root 'photos\holiday.txt') -Raw).Trim() -ne 'mine') { throw "The toolkit layout changed the user's files." }
    if (-not (Test-Path (Join-Path $root 'Docs\tax-return.txt'))) { throw "The toolkit layout moved the user's Docs folder." }
    if ((Get-Content (Join-Path $root 'Drivers\Audio\README.txt') -Raw).Trim() -ne 'mine') { throw "The toolkit layout overwrote the user's driver notes." }
    if (-not (Test-Path (Join-Path $root 'Drivers\Chipset\README.txt'))) { throw 'The driver guides were not written.' }
    Write-Host "PASS  the user's own files are untouched"

    # The README.txt an early ForgerEMS wrote there is still tidied away.
    Set-Content (Join-Path $root 'README.txt') @('=====================================================', '                FORGEREMS TECHBENCH USB', '=====================================================')
    Invoke-Layout
    if (Test-Path (Join-Path $root 'README.txt')) { throw 'The old generated README.txt was left behind.' }
    Write-Host 'PASS  the old generated README.txt is removed'
}
finally {
    Invoke-DiskPart @("select vdisk file=`"$vhd`"", 'detach vdisk')
    Remove-Item $vhd -Force -ErrorAction SilentlyContinue
}
