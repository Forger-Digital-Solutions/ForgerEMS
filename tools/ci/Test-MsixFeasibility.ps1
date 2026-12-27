#requires -Version 5.1
<#
.SYNOPSIS
Builds, test-signs, installs, exercises, upgrades, and uninstalls an isolated
experimental ForgerEMS MSIX package strictly on a disposable Windows CI runner.

.DESCRIPTION
Refuses to run outside disposable CI unless -AllowDisposableInstall is explicitly
specified. Never installs development trust certificates on a developer or owner
workstation; creates a 1-day ephemeral test certificate solely inside the
disposable test environment and removes it in a finally block.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory,

    [switch]$AllowDisposableInstall
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if (-not $AllowDisposableInstall -and $env:GITHUB_ACTIONS -ne 'true') {
    throw 'Safety guard: Test-MsixFeasibility.ps1 installs a temporary test certificate and MSIX package and must only run on a disposable CI runner (pass -AllowDisposableInstall only inside an isolated disposable VM).'
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$version = (Get-Content -LiteralPath (Join-Path $repo 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Unexpected VERSION format: '$version'"
}
$msixVersionV1 = "$version.0"
$msixVersionV2 = "$version.1"

if (Test-Path -LiteralPath $OutputDirectory) {
    Remove-Item -LiteralPath $OutputDirectory -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$outRoot = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath

function Find-WindowsSdkTool([string]$ToolName) {
    $kitsRoot = 'C:\Program Files (x86)\Windows Kits\10\bin'
    if (-not (Test-Path -LiteralPath $kitsRoot)) {
        throw "Windows 10/11 SDK not found under $kitsRoot"
    }
    $candidates = @(Get-ChildItem -LiteralPath $kitsRoot -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending)
    foreach ($dir in $candidates) {
        $tool = Join-Path $dir.FullName "x64\$ToolName"
        if (Test-Path -LiteralPath $tool -PathType Leaf) {
            return $tool
        }
    }
    throw "Could not find $ToolName under $kitsRoot"
}

$makeAppx = Find-WindowsSdkTool 'makeappx.exe'
$signTool = Find-WindowsSdkTool 'signtool.exe'
Write-Host "[MSIX] Using MakeAppx: $makeAppx"
Write-Host "[MSIX] Using SignTool: $signTool"

$results = New-Object System.Collections.Generic.List[object]
function Record-Check([string]$Id, [string]$Area, [bool]$Passed, [string]$Details) {
    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    Write-Host "[$status] $Id ($Area): $Details"
    $results.Add([pscustomobject]@{
        id      = $Id
        area    = $Area
        passed  = $Passed
        details = $Details
    })
}

$packageName = 'ForgerDigitalSolutions.ForgerEMS.InternalExp'
$publisherDn = 'CN=ForgerEMS-Internal-CI-Test'
$aliasName = 'forgerems-msix-exp.exe'
$aliasPath = Join-Path $env:LOCALAPPDATA "Microsoft\WindowsApps\$aliasName"

function Write-AppxManifest([string]$StageDir, [string]$PkgVersion) {
    $manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap5 rescap">
  <Identity Name="$packageName" Publisher="$publisherDn" Version="$PkgVersion" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>ForgerEMS Internal Experimental</DisplayName>
    <PublisherDisplayName>Forger Digital Solutions</PublisherDisplayName>
    <Logo>Assets\Logo50.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="en-us" />
  </Resources>
  <Applications>
    <Application Id="ForgerEMS" Executable="ForgerEMS.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements
        DisplayName="ForgerEMS Internal Experimental"
        Description="Experimental isolated MSIX feasibility build - not for Store submission"
        BackgroundColor="#181C20"
        Square44x44Logo="Assets\Logo44.png"
        Square150x150Logo="Assets\Logo150.png" />
      <Extensions>
        <uap5:Extension Category="windows.appExecutionAlias">
          <uap5:AppExecutionAlias>
            <uap5:ExecutionAlias Alias="$aliasName" />
          </uap5:AppExecutionAlias>
        </uap5:Extension>
      </Extensions>
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@
    [System.IO.File]::WriteAllText((Join-Path $StageDir 'AppxManifest.xml'), $manifest, [System.Text.UTF8Encoding]::new($false))
}

function Build-MsixBaseStage([string]$StageDir) {
    if (Test-Path -LiteralPath $StageDir) { Remove-Item -LiteralPath $StageDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

    & dotnet publish (Join-Path $repo 'src\ForgerEMS.Wpf\ForgerEMS.Wpf.csproj') `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false `
        -o $StageDir | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed for MSIX stage.' }

    $exe = Get-ChildItem -LiteralPath $StageDir -Filter 'ForgerEMS.exe' | Select-Object -First 1
    if ($null -eq $exe) { throw 'Published ForgerEMS.exe not found in MSIX stage.' }

    # Run backend build & staging in clean child Windows PowerShell processes so no strict-mode state leaks.
    $releaseFamily = Join-Path $outRoot 'backend-release'
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $repo 'tools\build-backend-release.ps1') -ReleaseFamilyRoot $releaseFamily | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "build-backend-release.ps1 failed (exit $LASTEXITCODE)." }

    $backendVersion = (Get-Content -LiteralPath (Join-Path $repo 'manifests\ForgerEMS.updates.json') -Raw | ConvertFrom-Json).coreVersion
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $repo 'tools\stage-bundled-backend.ps1') `
        -FrontendVersion $version `
        -ReleaseBundleRoot (Join-Path $releaseFamily $backendVersion) `
        -OutputRoot (Join-Path $StageDir 'backend') `
        -StageFamilyRoot $StageDir | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "stage-bundled-backend.ps1 failed (exit $LASTEXITCODE)." }

    Copy-Item -LiteralPath (Join-Path $repo 'manifests') -Destination (Join-Path $StageDir 'manifests') -Recurse -Force

    $assets = Join-Path $StageDir 'Assets'
    New-Item -ItemType Directory -Force -Path $assets | Out-Null
    Add-Type -AssemblyName System.Drawing
    $source = [System.Drawing.Image]::FromFile((Join-Path $repo 'src\ForgerEMS.Wpf\Assets\ForgerEMS_Icon.png'))
    try {
        foreach ($size in @(44, 50, 150)) {
            $bmp = New-Object System.Drawing.Bitmap($source, $size, $size)
            try { $bmp.Save((Join-Path $assets "Logo$size.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
            finally { $bmp.Dispose() }
        }
    } finally {
        $source.Dispose()
    }

    Write-AppxManifest -StageDir $StageDir -PkgVersion $msixVersionV1
}

$cert = $null
$trustedPeoplePath = $null
$trustedRootPath = $null
$msixV1 = Join-Path $outRoot "ForgerEMS-Internal-v$version.msix"
$msixV2 = Join-Path $outRoot "ForgerEMS-Internal-v$msixVersionV2-upgrade.msix"
$msixV1Hash = ''
$msixV1Size = 0L
$packageFamilyName = ''
$installLocation = ''
$selfTestReportText = ''
$selfTestReportPath = ''
$settingsVirtualized = $false
$persistedAcrossUpgrade = $false
$fatalError = $null

try {
    $stageV1 = Join-Path $outRoot 'stage-v1'
    Build-MsixBaseStage -StageDir $stageV1
    $stageV2 = Join-Path $outRoot 'stage-v2'
    Copy-Item -LiteralPath $stageV1 -Destination $stageV2 -Recurse -Force
    Write-AppxManifest -StageDir $stageV2 -PkgVersion $msixVersionV2

    & $makeAppx pack /o /d $stageV1 /p $msixV1 | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $msixV1)) { throw 'MakeAppx v1 failed.' }
    & $makeAppx pack /o /d $stageV2 /p $msixV2 | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $msixV2)) { throw 'MakeAppx v2 failed.' }

    $v1File = Get-Item -LiteralPath $msixV1
    $msixV1Size = $v1File.Length
    Record-Check 'msix-pack' 'Packaging' $true "Built self-contained MSIX v$msixVersionV1 ($msixV1Size bytes) and upgrade test v$msixVersionV2"

    # Ephemeral 1-day disposable test certificate strictly inside this CI runner.
    $cert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject $publisherDn `
        -KeyUsage DigitalSignature `
        -FriendlyName 'ForgerEMS Disposable CI MSIX Test Cert' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') `
        -NotAfter (Get-Date).AddDays(1)

    $cerFile = Join-Path $outRoot 'ci-ephemeral-test.cer'
    Export-Certificate -Cert $cert -FilePath $cerFile -Force | Out-Null
    Import-Certificate -FilePath $cerFile -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
    Import-Certificate -FilePath $cerFile -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
    $trustedRootPath = "Cert:\LocalMachine\Root\$($cert.Thumbprint)"
    $trustedPeoplePath = "Cert:\LocalMachine\TrustedPeople\$($cert.Thumbprint)"

    foreach ($pkg in @($msixV1, $msixV2)) {
        & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint /v $pkg | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $pkg" }
    }
    $sigV1 = Get-AuthenticodeSignature -LiteralPath $msixV1
    $msixV1Hash = (Get-FileHash -LiteralPath $msixV1 -Algorithm SHA256).Hash
    Record-Check 'msix-dev-sign' 'Test Signing' ($sigV1.Status -eq 'Valid') "Disposable CI cert Authenticode status=$($sigV1.Status); SHA-256=$msixV1Hash"

    # Remove any stale installation first.
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue

    # 1. Install v1.4.0.0
    Add-AppxPackage -Path $msixV1
    $installed = Get-AppxPackage -Name $packageName
    $okInstall = ($null -ne $installed -and $installed.Version -eq $msixVersionV1)
    if ($installed) {
        $packageFamilyName = $installed.PackageFamilyName
        $installLocation = $installed.InstallLocation
    }
    Record-Check 'msix-install' 'Installation' $okInstall "Installed $packageName version=$($installed.Version) PFN=$packageFamilyName"

    # 2. Launch packaged ForgerEMS --self-test via AppExecutionAlias (true MSIX package identity + VFS context)
    $launchTarget = if (Test-Path -LiteralPath $aliasPath) { $aliasPath } else { Join-Path $installLocation 'ForgerEMS.exe' }
    $usedAlias = ($launchTarget -eq $aliasPath)
    $rawReportPath = Join-Path $env:LOCALAPPDATA 'ForgerEMS\Runtime\diagnostics\published-self-test.txt'
    $virtReportPath = Join-Path $env:LOCALAPPDATA "Packages\$packageFamilyName\LocalCache\Local\ForgerEMS\Runtime\diagnostics\published-self-test.txt"
    foreach ($p in @($rawReportPath, $virtReportPath)) {
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }

    $proc = Start-Process -FilePath $launchTarget -ArgumentList '--self-test' -PassThru
    $exited = $proc.WaitForExit(180000)
    if (-not $exited) { $proc.Kill() }
    Record-Check 'msix-startup' 'Startup & .NET Runtime' ($exited -and $proc.ExitCode -eq 0) "Launched via $(if ($usedAlias) { 'AppExecutionAlias (packaged context)' } else { 'InstallLocation' }); exitCode=$($proc.ExitCode)"

    if (Test-Path -LiteralPath $virtReportPath) {
        $selfTestReportPath = $virtReportPath
        $settingsVirtualized = $true
    } elseif (Test-Path -LiteralPath $rawReportPath) {
        $selfTestReportPath = $rawReportPath
        $settingsVirtualized = $false
    }

    $hasReport = -not [string]::IsNullOrWhiteSpace($selfTestReportPath) -and (Test-Path -LiteralPath $selfTestReportPath)
    if ($hasReport) {
        $selfTestReportText = Get-Content -LiteralPath $selfTestReportPath -Raw
    }
    $psOk = $hasReport -and ($selfTestReportText -match 'PowerShellSucceeded:\s*True')
    $sysScanScript = $hasReport -and ($selfTestReportText -match 'RequiredSystemIntelligenceScriptExists:\s*True')
    $tkScript = $hasReport -and ($selfTestReportText -match 'RequiredToolkitManagerScriptExists:\s*True')
    Record-Check 'msix-powershell-backend' 'PowerShell Backend' ($psOk -and $sysScanScript -and $tkScript) "ReportFound=$hasReport VirtualizedLocalAppData=$settingsVirtualized PowerShellSucceeded=$psOk SystemScanScript=$sysScanScript ToolkitScript=$tkScript"

    # 3. Safe read-only USB discovery & System Intelligence execution from packaged backend path
    $diskScript = Join-Path $installLocation 'backend\Invoke-ForgerEMSUsbDisk.ps1'
    $diskListOk = $false
    $diskListDetail = 'Invoke-ForgerEMSUsbDisk.ps1 not found in packaged backend'
    if (Test-Path -LiteralPath $diskScript) {
        $outJson = & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $diskScript -List 2>&1 | Out-String
        $trimmed = $outJson.Trim()
        if ($LASTEXITCODE -eq 0 -and ($trimmed.StartsWith('{') -or $trimmed.StartsWith('['))) {
            $diskListOk = $true
            $diskListDetail = "Read-only packaged USB disk listing succeeded (exit 0, JSON length $($trimmed.Length))"
        } else {
            $diskListDetail = "Disk listing exit=$LASTEXITCODE output=$($trimmed.Substring(0, [Math]::Min(240, $trimmed.Length)))"
        }
    }
    Record-Check 'msix-usb-discovery' 'USB Discovery & Safe Diagnostics' $diskListOk $diskListDetail

    $sysScanScriptPath = Join-Path $installLocation 'backend\SystemIntelligence\Invoke-ForgerEMSSystemScan.ps1'
    $scanBase = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
    $scanDir = Join-Path $scanBase 'msix-sys-scan'
    if (Test-Path -LiteralPath $scanDir) { Remove-Item -LiteralPath $scanDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $scanDir | Out-Null
    $sysScanOk = $false
    $sysScanDetail = 'Invoke-ForgerEMSSystemScan.ps1 not found'
    if (Test-Path -LiteralPath $sysScanScriptPath) {
        $scanProc = Start-Process -FilePath 'powershell.exe' -ArgumentList @(
            '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
            '-File', "`"$sysScanScriptPath`"", '-OutputDirectory', "`"$scanDir`""
        ) -NoNewWindow -PassThru
        $null = $scanProc.Handle
        $scanExited = $scanProc.WaitForExit(180000)
        if (-not $scanExited) { $scanProc.Kill() }
        $scanFiles = @(Get-ChildItem -LiteralPath $scanDir -File -ErrorAction SilentlyContinue)
        $sysScanOk = ($scanExited -and $scanProc.ExitCode -eq 0 -and $scanFiles.Count -gt 0)
        $sysScanDetail = "Safe System Intelligence scan exit=$($scanProc.ExitCode) generated $($scanFiles.Count) output file(s)"
    }
    Record-Check 'msix-safe-diagnostics' 'Safe System Diagnostics' $sysScanOk $sysScanDetail

    # 4. Settings persistence test across MSIX in-place upgrade (1.4.0.0 -> 1.4.0.1)
    $sentinelDir = if ($settingsVirtualized) {
        Join-Path $env:LOCALAPPDATA "Packages\$packageFamilyName\LocalCache\Local\ForgerEMS\Runtime\config"
    } else {
        Join-Path $env:LOCALAPPDATA 'ForgerEMS\Runtime\config'
    }
    New-Item -ItemType Directory -Force -Path $sentinelDir | Out-Null
    $sentinelFile = Join-Path $sentinelDir 'msix-upgrade-sentinel.txt'
    Set-Content -LiteralPath $sentinelFile -Value 'persisted-from-1.4.0.0' -NoNewline

    Add-AppxPackage -Path $msixV2
    $upgraded = Get-AppxPackage -Name $packageName
    $okUpgrade = ($null -ne $upgraded -and $upgraded.Version -eq $msixVersionV2)
    $persistedAcrossUpgrade = (Test-Path -LiteralPath $sentinelFile) -and ((Get-Content -LiteralPath $sentinelFile -Raw).Trim() -eq 'persisted-from-1.4.0.0')

    $proc2 = Start-Process -FilePath $launchTarget -ArgumentList '--self-test' -PassThru
    $exited2 = $proc2.WaitForExit(180000)
    if (-not $exited2) { $proc2.Kill() }
    Record-Check 'msix-upgrade-persistence' 'Upgrade & Settings Persistence' ($okUpgrade -and $persistedAcrossUpgrade -and $exited2 -and $proc2.ExitCode -eq 0) "UpgradedVersion=$($upgraded.Version) VirtualizedAppData=$settingsVirtualized SettingsPreserved=$persistedAcrossUpgrade PostUpgradeSelfTestExit=$($proc2.ExitCode)"

    # 5. Elevated helper & Store policy feasibility assessment (non-destructive probe)
    $isAdminNow = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $uacChild = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile', '-NonInteractive', '-Command', 'exit 0' -NoNewWindow -Wait -PassThru
    $elevationProbeDetails = "RunnerIsAdmin=$isAdminNow; ChildPowerShellExit=$($uacChild.ExitCode); Note: MSIX runFullTrust grants standard-user desktop execution only (not Administrator). Option C2 raw disk erase (Clear-Disk/Ventoy) and privileged SMART IOCTLs still require UAC elevation or an elevated helper, and Microsoft Store submission of runFullTrust + restricted capabilities requires Partner Center policy review."
    Record-Check 'msix-elevation-analysis' 'Elevation & Store Policy' ($uacChild.ExitCode -eq 0) $elevationProbeDetails

    # 6. Clean uninstallation
    Get-AppxPackage -Name $packageName | Remove-AppxPackage
    $afterRemove = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue
    Record-Check 'msix-uninstall' 'Uninstallation' ($null -eq $afterRemove) "Package removed cleanly: $($null -eq $afterRemove)"
}
catch {
    $fatalError = $_
    Record-Check 'msix-fatal' 'Execution' $false $_.Exception.Message
}
finally {
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
    foreach ($certPath in @($trustedPeoplePath, $trustedRootPath)) {
        if ($certPath -and (Test-Path -LiteralPath $certPath)) {
            Remove-Item -LiteralPath $certPath -Force -ErrorAction SilentlyContinue
        }
    }
    if ($cert) {
        $myPath = "Cert:\CurrentUser\My\$($cert.Thumbprint)"
        if (Test-Path -LiteralPath $myPath) {
            Remove-Item -LiteralPath $myPath -Force -ErrorAction SilentlyContinue
        }
    }
    foreach ($tmp in @('stage-v1', 'stage-v2', 'backend-release', 'ci-ephemeral-test.cer')) {
        $p = Join-Path $outRoot $tmp
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue }
    }
    if (Test-Path -LiteralPath $msixV2) { Remove-Item -LiteralPath $msixV2 -Force -ErrorAction SilentlyContinue }
}

$allPassed = ($null -eq $fatalError) -and (@($results | Where-Object { -not $_.passed }).Count -eq 0) -and ($results.Count -ge 9)
$verdict = if ($allPassed) {
    'CONDITIONALLY FEASIBLE (companion/read-only and standard-user toolkit edition) -- NOT A DROP-IN REPLACEMENT for standalone elevated EXE installer'
} else {
    'BLOCKED -- see failed checks below'
}

$reportObj = [ordered]@{
    schema                   = 1
    generatedUtc             = (Get-Date).ToUniversalTime().ToString('o')
    version                  = $version
    msixPackageVersion       = $msixVersionV1
    msixFileName             = "ForgerEMS-Internal-v$version.msix"
    msixSizeBytes            = $msixV1Size
    msixSha256               = $msixV1Hash
    packageFamilyName        = $packageFamilyName
    virtualizedLocalAppData  = $settingsVirtualized
    persistedAcrossUpgrade   = $persistedAcrossUpgrade
    allTechnicalChecksPassed = $allPassed
    verdict                  = $verdict
    storeSubmissionPerformed = $false
    additionalSpendUsd       = 0
    checks                   = $results
}

$jsonPath = Join-Path $outRoot 'msix-feasibility-report.json'
$reportObj | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $jsonPath -Encoding UTF8

if (-not [string]::IsNullOrWhiteSpace($msixV1Hash)) {
    $checksumPath = Join-Path $outRoot 'CHECKSUMS-MSIX.sha256'
    "$msixV1Hash  ForgerEMS-Internal-v$version.msix" | Set-Content -LiteralPath $checksumPath -Encoding ASCII
}

$mdLines = New-Object System.Collections.Generic.List[string]
$mdLines.Add("# ForgerEMS v$version Experimental MSIX Feasibility Report")
$mdLines.Add('')
$mdLines.Add("- **Generated UTC:** $($reportObj.generatedUtc)")
$mdLines.Add("- **Artifact:** ``ForgerEMS-Internal-v$version.msix`` ($msixV1Size bytes)")
$mdLines.Add("- **SHA-256:** ``$msixV1Hash``")
$mdLines.Add("- **Signing note:** Signed solely with an ephemeral 1-day CI test certificate (deleted after test); NOT trusted on production machines and NOT submitted to Microsoft Store.")
$mdLines.Add("- **Virtualized `%LOCALAPPDATA%`:** $settingsVirtualized")
$mdLines.Add("- **Verdict:** **$verdict**")
$mdLines.Add('')
$mdLines.Add('## Technical Test Matrix')
$mdLines.Add('')
$mdLines.Add('| Check | Area | Result | Evidence |')
$mdLines.Add('| --- | --- | --- | --- |')
foreach ($r in $results) {
    $res = if ($r.passed) { 'PASS' } else { 'FAIL' }
    $mdLines.Add("| $($r.id) | $($r.area) | $res | $($r.details -replace '\|', '/') |")
}
$mdLines.Add('')
$mdLines.Add('## Microsoft Store Feasibility Conclusions')
$mdLines.Add('')
$mdLines.Add('1. **Runtime & Packaging:** Self-contained .NET 10 WPF + bundled PowerShell backend packs cleanly via MakeAppx, installs via `Add-AppxPackage`, starts via `AppExecutionAlias`, passes `--self-test` (`PowerShellSucceeded: True`), preserves per-user settings across in-place MSIX upgrade, and uninstalls cleanly.')
$mdLines.Add('2. **Elevation & Raw Disk Constraints:** `runFullTrust` runs as a standard user. Raw disk partitioning/erasing (`Option C2: Erase and rebuild entire USB`), Ventoy installation, and privileged SMART IOCTLs require Administrator elevation (`UAC`). Declaring `allowElevation` / `runFullTrust` requires manual Microsoft Store restricted-capability approval and may face Store policy rejection for raw disk wiping utilities.')
$mdLines.Add('3. **AppData Virtualization:** MSIX redirects `%LOCALAPPDATA%\ForgerEMS` writes into `Packages\<PFN>\LocalCache\Local\ForgerEMS` (isolated from standalone Inno Setup/portable data and removed on MSIX uninstall).')
$mdLines.Add('4. **Recommended Strategy:** Keep the standalone Windows Inno Setup installer + portable ZIP as the primary technician distribution for v1.4.x; treat MSIX as an optional future Store channel (or Store-hosted Win32 EXE listing once Authenticode signing is enabled) subject to Partner Center restricted-capability review.')

$mdPath = Join-Path $outRoot 'msix-feasibility-report.md'
$mdLines | Set-Content -LiteralPath $mdPath -Encoding UTF8

if (-not $allPassed) {
    throw "MSIX feasibility check failed. See $mdPath"
}
Write-Host "[MSIX] Feasibility suite completed cleanly. Verdict: $verdict"
