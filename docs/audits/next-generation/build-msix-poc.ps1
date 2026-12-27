param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string]$MakeAppx = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\makeappx.exe'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!(Test-Path -LiteralPath $MakeAppx)) { throw 'Windows SDK MakeAppx is required.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new empty output location.' }
$stage = Join-Path $OutputDirectory 'stage'
New-Item -ItemType Directory -Path $stage | Out-Null
& dotnet publish (Join-Path $repo 'src/ForgerEMS.Wpf') -c Release -r win-x64 --self-contained false -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$exe = Get-ChildItem -LiteralPath $stage -Filter '*.exe' | Where-Object { $_.Name -match '^ForgerEMS' } | Select-Object -First 1
if (!$exe) { throw 'Published app executable not found.' }
$releaseFamily = Join-Path $OutputDirectory 'backend-release'
& (Join-Path $repo 'tools/build-backend-release.ps1') -ReleaseFamilyRoot $releaseFamily
if ($LASTEXITCODE -ne 0) { throw 'Backend release build failed.' }
$backendVersion = (Get-Content -LiteralPath (Join-Path $repo 'manifests/ForgerEMS.updates.json') -Raw | ConvertFrom-Json).coreVersion
& (Join-Path $repo 'tools/stage-bundled-backend.ps1') -FrontendVersion '1.4.0' -ReleaseBundleRoot (Join-Path $releaseFamily $backendVersion) -OutputRoot (Join-Path $stage 'backend') -StageFamilyRoot $stage
if ($LASTEXITCODE -ne 0) { throw 'Backend staging failed.' }
Copy-Item -LiteralPath (Join-Path $repo 'manifests') -Destination (Join-Path $stage 'manifests') -Recurse
$assets = Join-Path $stage 'Assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
Add-Type -AssemblyName System.Drawing
$source = [System.Drawing.Image]::FromFile((Join-Path $repo 'src/ForgerEMS.Wpf/Assets/ForgerEMS_Icon.png'))
try {
    foreach ($size in @(44,150,50)) {
        $bitmap = [System.Drawing.Bitmap]::new($source, $size, $size)
        try { $bitmap.Save((Join-Path $assets "Logo$size.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
        finally { $bitmap.Dispose() }
    }
} finally { $source.Dispose() }
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
 xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
 IgnorableNamespaces="uap rescap">
 <Identity Name="ForgerDigitalSolutions.ForgerEMS.Internal" Publisher="CN=ForgerEMS-Internal-Test" Version="1.4.0.0" ProcessorArchitecture="x64"/>
 <Properties><DisplayName>ForgerEMS Internal</DisplayName><PublisherDisplayName>Forger Digital Solutions</PublisherDisplayName><Logo>Assets\Logo50.png</Logo></Properties>
 <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
 <Resources><Resource Language="en-us"/></Resources>
 <Applications><Application Id="ForgerEMS" Executable="$($exe.Name)" EntryPoint="Windows.FullTrustApplication">
 <uap:VisualElements DisplayName="ForgerEMS Internal" Description="Internal packaging experiment" BackgroundColor="#20252a" Square44x44Logo="Assets\Logo44.png" Square150x150Logo="Assets\Logo150.png"/>
 </Application></Applications>
 <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
"@
[System.IO.File]::WriteAllText((Join-Path $stage 'AppxManifest.xml'), $manifest, [System.Text.UTF8Encoding]::new($false))
& $MakeAppx pack /d $stage /p (Join-Path $OutputDirectory 'ForgerEMS-Internal.msix')
if ($LASTEXITCODE -ne 0) { throw 'MakeAppx failed.' }
Write-Output 'Unsigned internal package created. No signing, installation or submission was performed.'
