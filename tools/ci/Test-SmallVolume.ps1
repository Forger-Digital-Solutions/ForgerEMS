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
$letter = [char[]](89..68) | Where-Object { $_ -ne 'K' -and -not (Test-Path "$($_):\") } | Select-Object -First 1
if (-not $letter) { throw 'No free drive letter.' }

# Runs a script in Windows PowerShell and returns its exit code and, if it threw, the message.
function Invoke-Backend([string]$name, [string]$arguments) {
    $path = Join-Path $repo "backend\$name"
    $command = "try { & '$path' $arguments } catch { Write-Output ('REFUSED: ' + `$_.Exception.Message); exit 3 }"
    $output = powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $command 2>&1 | Out-String
    [pscustomobject]@{ Code = $LASTEXITCODE; Output = $output }
}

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

    Write-Host '== An update keeps a file it did not download, and archives one it did'
    # Two fixed files of this repository stand in for a tool and its newer version.
    $base = 'https://raw.githubusercontent.com/Forger-Digital-Solutions/ForgerEMS/e401e75d737a336efc525b8c5ee67896ae1728eb'
    function Set-SampleManifest([string]$file) {
        $download = Join-Path $env:RUNNER_TEMP "sample-$file"
        $expected = @{
            LICENSE = '14487c5a19ab75126e7d5c29b1d0471ad17f96641bb3a432b9082146cfd8e472'
            'SECURITY.md' = 'f9639316ac8a28ef21aafa04826f31c9af8e49fccbed2078a527512eb7081d3d'
        }
        foreach ($attempt in 1..3) {
            try {
                Invoke-WebRequest "$base/$file" -OutFile $download -UseBasicParsing -TimeoutSec 30 -ErrorAction Stop
                break
            } catch {
                if ($attempt -eq 3 -or [int]$_.Exception.Response.StatusCode -notin 429,502,503,504) { throw }
                Start-Sleep -Seconds (3 * $attempt)
            }
        }
        if ((Get-FileHash $download -Algorithm SHA256).Hash -ne $expected[$file]) {
            throw "Fixture digest mismatch for $file."
        }
        $script:sampleText = Get-Content $download -Raw
        $item = @{ name = 'Sample Tool'; type = 'file'; dest = 'Tools\sample.txt'; url = "$base/$file"
                   sha256 = $expected[$file]; enabled = $true; archive = $true }
        @{ coreName = 'test'; coreVersion = 'test'; buildTimestampUtc = '2026-01-01T00:00:00Z'; releaseType = 'stable'
           managedChecksumPolicy = 'require-for-release'; manifestVersion = 1; items = @($item)
           settings = @{ downloadFolder = '_downloads'; archiveFolder = '_archive'; logFolder = '_logs'; timeoutSec = 60; retryCount = 2; maxArchivePerItem = 2 }
        } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $root 'sample-manifest.json') -Encoding UTF8
    }
    New-Item -ItemType Directory -Force (Join-Path $root 'Tools'), (Join-Path $root '_downloads') | Out-Null
    Set-Content (Join-Path $root 'Tools\sample.txt') 'mine'
    Set-Content (Join-Path $root '_downloads\Sample Tool.download') 'half a download'
    $logs = Join-Path $root '_logs'
    New-Item -ItemType Directory -Force $logs | Out-Null
    foreach ($n in 10..24) { Set-Content (Join-Path $logs "setup_20200101_0000$n.log") 'old run' }
    Set-Content (Join-Path $logs 'my-own.log') 'mine'
    $update = "-DriveLetter $letter -ManifestName '$(Join-Path $root 'sample-manifest.json')'"
    $kept = Join-Path $root '_forgerems\kept-files\Tools\sample.txt'
    foreach ($file in 'LICENSE', 'SECURITY.md') {
        Set-SampleManifest $file
        $run = Invoke-Backend 'Update-ForgerEMS.ps1' $update
        if ($run.Code -ne 0) { Write-Host $run.Output; throw "Update-ForgerEMS.ps1 failed (exit $($run.Code))." }
        if ((Get-Content (Join-Path $root 'Tools\sample.txt') -Raw) -ne $script:sampleText) { Write-Host $run.Output; throw "The tool was not updated to $file." }
        if ((Get-Content $kept -Raw).Trim() -ne 'mine') { throw "The user's own file was not kept." }
    }
    if (Test-Path (Join-Path $root '_downloads\Sample Tool.download')) { throw 'The unfinished download was left behind.' }
    if (@(Get-ChildItem (Split-Path $kept)).Count -ne 1) { throw 'A file ForgerEMS downloaded itself was set aside as the user''s.' }
    if (@(Get-ChildItem (Join-Path $root '_archive') -Filter 'Sample Tool_*').Count -ne 1) { throw 'The replaced version was not archived.' }
    if (Test-Path (Join-Path $logs 'setup_20200101_000010.log')) { throw 'An old ForgerEMS log was not pruned.' }
    if (-not (Test-Path (Join-Path $logs 'my-own.log'))) { throw "The user's own log was removed." }
    Write-Host 'PASS  your file kept, the older download archived, the unfinished one and old logs removed'

    Write-Host '== The drive Windows runs from is refused, however it is named'
    $system = $env:SystemDrive.TrimEnd(':')
    foreach ($script in 'Setup_Toolkit.ps1', 'Update-ForgerEMS.ps1') {
        $extra = if ($script -eq 'Setup_Toolkit.ps1') { '-NonInteractive -LayoutOnly' } else { '-VerifyOnly' }
        $run = Invoke-Backend $script "-DriveLetter $system $extra"
        if ($run.Code -ne 3 -or $run.Output -notmatch 'protected Windows system drive') {
            Write-Host $run.Output
            throw "$script did not refuse -DriveLetter $system (exit $($run.Code))."
        }
        Write-Host "PASS  $script refuses -DriveLetter $system"
    }

    Write-Host '== A junction on the drive is refused, and what it points at is left alone'
    # Junctions need NTFS, so this uses a second virtual disk.
    $ntfsVhd = Join-Path $env:RUNNER_TEMP 'forgerems-ntfs.vhd'
    $ntfsLetter = [char[]](89..68) | Where-Object { $_ -ne 'K' -and -not (Test-Path "$($_):\") } | Select-Object -First 1
    if (Test-Path $ntfsVhd) { Remove-Item $ntfsVhd -Force }
    Invoke-DiskPart @(
        "create vdisk file=`"$ntfsVhd`" maximum=300 type=fixed",
        'attach vdisk',
        'create partition primary',
        'format fs=ntfs quick label=FEMSNTFS',
        "assign letter=$ntfsLetter")
    try {
        $outside = Join-Path $env:RUNNER_TEMP 'forgerems-outside'
        foreach ($link in 'Drivers', 'ForgerTools\DisplayForger', '_downloads', '_archive') {
            if (Test-Path $outside) { Remove-Item $outside -Recurse -Force }
            New-Item -ItemType Directory -Force $outside | Out-Null
            Set-Content (Join-Path $outside 'README.txt') 'on the PC'
            $linkPath = "$($ntfsLetter):\$link"
            New-Item -ItemType Directory -Force (Split-Path $linkPath) | Out-Null
            New-Item -ItemType Junction -Path $linkPath -Target $outside | Out-Null
            foreach ($script in 'Setup_Toolkit.ps1', 'Update-ForgerEMS.ps1') {
                # Neither switch set downloads anything, even if the refusal were missing.
                $extra = if ($script -eq 'Setup_Toolkit.ps1') { '-NonInteractive -LayoutOnly' } else { '-VerifyOnly' }
                $run = Invoke-Backend $script "-DriveLetter $ntfsLetter $extra"
                if ($run.Code -ne 3 -or $run.Output -notmatch 'is a link to another place') {
                    Write-Host $run.Output
                    throw "$script did not refuse the junction $link (exit $($run.Code))."
                }
                $left = @(Get-ChildItem $outside -Force)
                if ($left.Count -ne 1 -or (Get-Content $left[0].FullName -Raw).Trim() -ne 'on the PC') { throw "$script changed files outside the drive through $link." }
                Write-Host "PASS  $script refuses the junction $link"
            }
            [IO.Directory]::Delete($linkPath)
        }

        # Toolkit health must not write reports through a _reports junction either.
        if (Test-Path $outside) { Remove-Item $outside -Recurse -Force }
        New-Item -ItemType Directory -Force $outside | Out-Null
        Set-Content (Join-Path $outside 'keep.txt') 'on the PC'
        $reportsLink = "$($ntfsLetter):\_reports"
        New-Item -ItemType Junction -Path $reportsLink -Target $outside | Out-Null
        try {
            $healthPath = Join-Path $repo 'backend\ToolkitManager\Get-ForgerEMSToolkitHealth.ps1'
            $healthOut = powershell.exe -NoProfile -ExecutionPolicy Bypass -File $healthPath -TargetRoot "$($ntfsLetter):\" 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0) {
                Write-Host $healthOut
                throw "Get-ForgerEMSToolkitHealth.ps1 failed unexpectedly (exit $LASTEXITCODE)."
            }
            if ((Test-Path (Join-Path $outside 'toolkit-health.json')) -or (Test-Path (Join-Path $outside 'toolkit-health.md'))) {
                throw "Get-ForgerEMSToolkitHealth.ps1 wrote through the _reports junction."
            }
            Write-Host "PASS  Get-ForgerEMSToolkitHealth.ps1 refuses writing through _reports junction"
        }
        finally {
            [IO.Directory]::Delete($reportsLink)
        }

        # Broken/dangling junctions must also be refused (Test-Path returns $false for dangling links in PowerShell 5.1).
        $danglingTarget = Join-Path $env:RUNNER_TEMP 'forgerems-gone-target'
        New-Item -ItemType Directory -Force $danglingTarget | Out-Null
        $danglingLink = "$($ntfsLetter):\_downloads"
        New-Item -ItemType Junction -Path $danglingLink -Target $danglingTarget | Out-Null
        Remove-Item $danglingTarget -Force
        try {
            foreach ($script in 'Setup_Toolkit.ps1', 'Update-ForgerEMS.ps1') {
                $extra = if ($script -eq 'Setup_Toolkit.ps1') { '-NonInteractive -LayoutOnly' } else { '-VerifyOnly' }
                $run = Invoke-Backend $script "-DriveLetter $ntfsLetter $extra"
                if ($run.Code -ne 3 -or $run.Output -notmatch 'is a link to another place') {
                    Write-Host $run.Output
                    throw "$script did not refuse the dangling junction _downloads (exit $($run.Code))."
                }
                Write-Host "PASS  $script refuses dangling junction _downloads"
            }
        }
        finally {
            [IO.Directory]::Delete($danglingLink)
        }
    }
    finally {
        Invoke-DiskPart @("select vdisk file=`"$ntfsVhd`"", 'detach vdisk')
        Remove-Item $ntfsVhd -Force -ErrorAction SilentlyContinue
    }
}
finally {
    Invoke-DiskPart @("select vdisk file=`"$vhd`"", 'detach vdisk')
    Remove-Item $vhd -Force -ErrorAction SilentlyContinue
}
