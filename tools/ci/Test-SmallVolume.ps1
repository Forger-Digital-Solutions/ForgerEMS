#requires -Version 5.1
<#
.SYNOPSIS
Runs the drive-full tests on a small FAT32 virtual disk, on a disposable CI runner.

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
}
finally {
    Invoke-DiskPart @("select vdisk file=`"$vhd`"", 'detach vdisk')
    Remove-Item $vhd -Force -ErrorAction SilentlyContinue
}
