#requires -Version 5.1
<#
.SYNOPSIS
Installs, runs, photographs and removes a built ForgerEMS Windows package on a disposable CI runner.

.DESCRIPTION
Checks CHECKSUMS.sha256, self-tests the portable ZIP, installs the setup program
silently, self-tests the installed app, drives the real window through UI
Automation (terms, every page, keyboard order), saves screenshots, then
uninstalls. Screenshots are also printed to the log as base64 so they can be
reviewed where artifact download is not possible.

Never run this on a workstation you care about: it installs and uninstalls ForgerEMS.
#>
param(
    [string]$ReleaseRoot = 'release\current',
    [string]$OutputDir = 'ci-evidence',
    # The published previous installer, to prove that installing over it works.
    [string]$PreviousInstaller = '',
    # Delete this account's ForgerEMS data first, so a second run on the same runner
    # starts like a new user (the first run leaves accepted terms behind).
    [switch]$FreshProfile
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$version = (Get-Content (Join-Path $repo 'VERSION') -Raw).Trim()
$release = (Resolve-Path (Join-Path $repo $ReleaseRoot)).Path
$out = Join-Path $repo $OutputDir
New-Item -ItemType Directory -Force $out | Out-Null
$installer = Join-Path $release "ForgerEMS-Setup-v$version.exe"
$zip = Join-Path $release "ForgerEMS-v$version.zip"
$report = Join-Path $env:LOCALAPPDATA 'ForgerEMS\Runtime\diagnostics\published-self-test.txt'
$script:failures = New-Object System.Collections.Generic.List[string]
# The exact version this build should report, preview label included.
$expectedVersion = (Get-Content (Join-Path $release 'release.json') -Raw | ConvertFrom-Json).version
$userData = Join-Path $env:LOCALAPPDATA 'ForgerEMS'
if ($FreshProfile -and (Test-Path $userData)) { Remove-Item $userData -Recurse -Force }

function Step($text) { Write-Host "== $text" }
function Check([bool]$ok, [string]$text) {
    if ($ok) { Write-Host "PASS  $text" } else { Write-Host "FAIL  $text"; $script:failures.Add($text) }
}

Step "Checksums"
foreach ($line in Get-Content (Join-Path $release 'CHECKSUMS.sha256')) {
    if ($line -notmatch '^([0-9a-fA-F]{64})\s+\*?(.+)$') { continue }
    $expected = $Matches[1]; $file = Join-Path $release $Matches[2].Trim()
    $actual = (Get-FileHash $file -Algorithm SHA256).Hash
    Check ($actual -eq $expected) "checksum $($Matches[2])"
}

function Invoke-SelfTest([string]$exe, [string]$label) {
    if (Test-Path $report) { Remove-Item $report -Force }
    $p = Start-Process $exe -ArgumentList '--self-test' -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill(); Check $false "$label self-test finished within 3 minutes"; return }
    Check ($p.ExitCode -eq 0) "$label self-test exit code $($p.ExitCode)"
    Check (Test-Path $report) "$label self-test wrote its report"
    if (Test-Path $report) {
        Get-Content $report | Select-String 'BackendDiagnostic|PowerShellSucceeded|AppSemanticVersionLabel' | ForEach-Object { Write-Host "      $_" }
        Check ([bool](Select-String -Path $report -Pattern 'PowerShellSucceeded: True' -Quiet)) "$label ran the bundled backend with Windows PowerShell"
    }
}

Step "Portable ZIP"
$zipDir = Join-Path $env:RUNNER_TEMP 'fems-zip'
Expand-Archive $zip -DestinationPath $zipDir -Force
$portable = Get-ChildItem $zipDir -Recurse -Filter ForgerEMS.exe | Select-Object -First 1
Check ($null -ne $portable) 'ZIP contains ForgerEMS.exe'
Check ($portable.VersionInfo.ProductVersion -eq $expectedVersion) 'portable executable reports the exact version'
$guide = Join-Path $portable.DirectoryName 'VERIFY.txt'
Check ((Get-Content $guide) -contains "Version: $expectedVersion") 'portable verification guide reports the exact version'
Check ((Get-Item $installer).VersionInfo.FileDescription.Contains("ForgerEMS v$expectedVersion ")) 'installer description reports the exact version'
Invoke-SelfTest $portable.FullName 'portable'

$appDir = Join-Path $env:ProgramFiles 'ForgerEMS'
function Get-InstalledEntries {
    @(Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty |
        Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'ForgerEMS*' })
}
# Stand-ins for what a user accumulates: a setting, cached results and a report.
$markers = 'config\ci-user-setting.txt', 'cache\ci-user-cache.txt', 'reports\ci-user-report.txt' |
    ForEach-Object { Join-Path $userData "Runtime\$_" }
function Test-Markers { @($markers | Where-Object { -not (Test-Path $_) -or (Get-Content $_ -Raw).Trim() -ne 'written before the upgrade' }).Count -eq 0 }
if ($PreviousInstaller) {
    Step "Previous release, to upgrade from"
    $p = Start-Process $PreviousInstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    Check ($p.ExitCode -eq 0) "previous installer exit code $($p.ExitCode)"
    $before = (Get-Item (Join-Path $appDir 'ForgerEMS.exe')).VersionInfo.ProductVersion
    Write-Host "      installed $before"
    Check ($before -ne $expectedVersion) 'the previous release is a different version'
    # Run it once so it writes its own data, as it would have for a user. Its result is not judged here.
    $p = Start-Process (Join-Path $appDir 'ForgerEMS.exe') -ArgumentList '--self-test' -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill() }
    Write-Host "      previous release self-test exit code $($p.ExitCode)"
    $personalNotes = Join-Path $appDir 'docs\user-upgrade-notes.txt'
    New-Item -ItemType Directory -Force (Split-Path $personalNotes) | Out-Null
    Set-Content $personalNotes 'keep my notes'
    foreach ($marker in $markers) {
        New-Item -ItemType Directory -Force (Split-Path $marker) | Out-Null
        Set-Content $marker 'written before the upgrade'
    }
}

Step "Silent install"
$log = Join-Path $out 'install.log'
$p = Start-Process $installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru -Wait
Check ($p.ExitCode -eq 0) "installer exit code $($p.ExitCode)"
$exe = Join-Path $appDir 'ForgerEMS.exe'
Check (Test-Path $exe) 'installed ForgerEMS.exe exists'
$info = (Get-Item $exe).VersionInfo
Write-Host "      ProductVersion=$($info.ProductVersion) FileVersion=$($info.FileVersion)"
Check ($info.ProductVersion -eq $expectedVersion) "installed executable reports $expectedVersion"
Check ($info.ProductVersion -like "$version*") 'installed executable carries the VERSION number'
$entry = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'ForgerEMS*' }
Check ($null -ne $entry) 'appears in installed programs'
Check ($entry.DisplayVersion -eq $expectedVersion) 'installed programs reports the exact version'
if ($PreviousInstaller) {
    Check (@(Get-InstalledEntries).Count -eq 1) 'upgrade leaves one entry in installed programs, not two'
    Check ((Test-Path $personalNotes) -and (Get-Content $personalNotes -Raw).Trim() -eq 'keep my notes') 'upgrade preserves personal files in the install folder'
    Check (Test-Markers) 'upgrade keeps the user''s settings, cache and reports'
}
Invoke-SelfTest $exe 'installed'
$startMenu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'ForgerEMS.lnk'
Check (Test-Path $startMenu) 'Start Menu shortcut exists'
if (Test-Path $startMenu) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($startMenu)
    Check ($shortcut.TargetPath -eq $exe) 'Start Menu shortcut points to the installed executable'
}

Step "Real window"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "      resolution unchanged: $($_.Exception.Message)" }
Start-Sleep -Seconds 3
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Write-Host "      screen $($screen.Width)x$($screen.Height)"

$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
function Condition($property, $value) { New-Object System.Windows.Automation.PropertyCondition($property, $value) }
function Find-All($from, $type) { $from.FindAll($Scope::Descendants, (Condition $AE::ControlTypeProperty $type)) }
function Find-Id($from, $id) { $from.FindFirst($Scope::Descendants, (Condition $AE::AutomationIdProperty $id)) }
function Find-Name($from, $name) { $from.FindFirst($Scope::Descendants, (Condition $AE::NameProperty $name)) }
function Get-Label($element) {
    if ($element.Current.Name) { return $element.Current.Name }
    $texts = Find-All $element ([System.Windows.Automation.ControlType]::Text)
    return (($texts | ForEach-Object { $_.Current.Name }) -join ' ')
}
function Invoke-Element($element) { $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 800 }
function Wait-For([scriptblock]$probe, [int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) { $value = & $probe; if ($value) { return $value }; Start-Sleep -Milliseconds 500 }
    return $null
}

Add-Type -Namespace Ci -Name Win32 -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindowAsync(System.IntPtr window, int command);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);
'@
function Get-FrontProcess {
    $id = [uint32]0
    [void][Ci.Win32]::GetWindowThreadProcessId([Ci.Win32]::GetForegroundWindow(), [ref]$id)
    Get-Process -Id $id -ErrorAction SilentlyContinue
}
# A fresh Windows 11 account opens its first-sign-in privacy screen, then the Start menu, over
# everything; they would receive the key presses and fill the screenshots. Close them first.
function Clear-WindowsOverlays {
    Get-Process WWAHost, CloudExperienceHost, UserOOBEBroker, SearchHost, StartMenuExperienceHost -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Seconds 1
}
Clear-WindowsOverlays
Write-Host "      in front before launch: $((Get-FrontProcess).ProcessName)"

$app = Start-Process $exe -PassThru
$window = Wait-For { $AE::RootElement.FindFirst($Scope::Children, (Condition $AE::ProcessIdProperty $app.Id)) } 90
Check ($null -ne $window) 'main window appeared'
if ($null -eq $window) { throw 'No window; nothing more to inspect.' }
Start-Sleep -Seconds 6
try { $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized) } catch { Write-Host "      not maximized: $($_.Exception.Message)" }
Start-Sleep -Seconds 2
foreach ($attempt in 1..5) {
    [void][Ci.Win32]::SetForegroundWindow([System.IntPtr]$window.Current.NativeWindowHandle)
    Start-Sleep -Seconds 1
    $front = Get-FrontProcess
    if ($front -and $front.Id -eq $app.Id) { break }
    Write-Host "      attempt ${attempt}: $($front.ProcessName) is in front"
    Clear-WindowsOverlays
}
Check ($null -ne $front -and $front.Id -eq $app.Id) "ForgerEMS is the window in front (found: $($front.ProcessName))"

$codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$quality = New-Object System.Drawing.Imaging.EncoderParameters(1)
$quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]72)
function Save-Shot($name) {
    # Park the pointer so no tooltip or hover state is captured.
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(($screen.Width - 1), ($screen.Height - 1))
    Start-Sleep -Seconds 2
    $r = $window.Current.BoundingRectangle
    $x = [Math]::Max(0, [int]$r.X); $y = [Math]::Max(0, [int]$r.Y)
    $w = [Math]::Min([int]$r.Width, $screen.Width - $x); $h = [Math]::Min([int]$r.Height, $screen.Height - $y)
    $bitmap = New-Object System.Drawing.Bitmap($w, $h)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($x, $y, 0, 0, $bitmap.Size)
    $path = Join-Path $out "$name.jpg"
    $bitmap.Save($path, $codec, $quality)
    $graphics.Dispose(); $bitmap.Dispose()
    Write-Host "      saved $name.jpg ${w}x$h"
}

Save-Shot '00-terms'
$boxes = @(Find-All $window ([System.Windows.Automation.ControlType]::CheckBox) | Where-Object { (Get-Label $_) -match 'agree|understand' })
Check ($boxes.Count -eq 2) "terms dialog has its two check boxes ($($boxes.Count) found)"
foreach ($box in $boxes) { $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
$accept = Find-Name $window 'Accept and continue'
Check ($null -ne $accept) 'Accept and continue button'
if ($accept) { Invoke-Element $accept }
$dismiss = Wait-For { Find-Name $window 'Close for now' } 20
if ($dismiss) { Save-Shot '01-welcome'; Invoke-Element $dismiss }
Start-Sleep -Seconds 15  # let the start-up refresh finish before photographing pages

# Navigation button, screenshot name, and a control on that page that a screen reader must be able to reach.
$pages = @(
    @('NavOverviewButton', '02-overview', 'Open USB Builder'), @('NavUsbButton', '03-usb-builder', 'Refresh USB Targets'),
    @('NavPortUsbIntelligenceButton', '04-usb-intelligence', 'Open Mapping Wizard'), @('NavToolkitButton', '05-toolkit', 'Open Toolkit Folder'),
    @('NavDriverHubButton', '06-driver-hub', 'Recommended'), @('NavSettingsButton', '07-settings', 'Copy Update Diagnostics'))
foreach ($page in $pages) {
    $button = Find-Id $window $page[0]
    Check ($null -ne $button) "navigation $($page[0])"
    if ($button) {
        Invoke-Element $button; Start-Sleep -Seconds 2
        Check ($null -ne (Find-Name $window $page[2])) "page content is exposed to assistive technology: $($page[2])"
        Save-Shot $page[1]
    }
}

Step "Full Rebuild window"
Invoke-Element (Find-Id $window 'NavUsbButton'); Start-Sleep -Seconds 2
$open = Find-Id $window 'FullRebuildButton'
Check ($null -ne $open -and $open.Current.IsEnabled) 'Full Rebuild USB can be opened'
if ($open -and $open.Current.IsEnabled) {
    Invoke-Element $open
    $isDialog = New-Object System.Windows.Automation.AndCondition(
        (Condition $AE::ControlTypeProperty ([System.Windows.Automation.ControlType]::Window)),
        (Condition $AE::NameProperty 'Full Rebuild USB'))
    $dialog = Wait-For { $window.FindFirst($Scope::Descendants, $isDialog) } 30
    Check ($null -ne $dialog) 'the Full Rebuild window opens'
    if ($dialog) {
        Save-Shot '07a-full-rebuild'
        (Find-Id $dialog 'EraseModeButton').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Seconds 1
        $find = Find-Id $dialog 'FindDrivesButton'
        Check ($null -ne $find) 'erase mode offers to find drives'
        # Listing only reads. A CI runner has no USB drive, so nothing can be chosen or erased.
        Invoke-Element $find
        $none = Wait-For { Find-Name $dialog 'No USB drive was found.' } 60
        Check ($null -ne $none) 'the installed disk script lists the drives, and offers none that is not USB'
        Check (-not (Find-Id $dialog 'EraseButton').Current.IsEnabled) 'nothing can be erased'
        Check (-not (Find-Id $dialog 'ConfirmationBox').Current.IsEnabled) 'no disk means no confirmation entry'
        Save-Shot '07b-full-rebuild-erase'
        $dialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        Start-Sleep -Seconds 3
    }
}

Step "Keyboard order from the Overview button"
$overview = Find-Id $window 'NavOverviewButton'
Invoke-Element $overview
# The previous page may have opened a modal or Windows may have taken focus.
# Wait for both foreground ownership and the intended UIA element before sending keys.
function Set-OverviewFocus {
    $ready = Wait-For {
        if ([Ci.Win32]::GetForegroundWindow() -ne [System.IntPtr]$window.Current.NativeWindowHandle) {
            [void][Ci.Win32]::SetForegroundWindow([System.IntPtr]$window.Current.NativeWindowHandle)
            return $false
        }
        if (-not $overview.Current.IsEnabled -or $overview.Current.IsOffscreen) { return $false }
        $overview.SetFocus()
        $focused = $AE::FocusedElement
        return $focused.Current.ProcessId -eq $app.Id -and $focused.Current.AutomationId -eq 'NavOverviewButton'
    } 20
    if (-not $ready) { throw 'Overview did not acquire keyboard focus in the foreground.' }
}

foreach ($pass in 1..2) {
    Set-OverviewFocus
    $order = @()
    $interruption = $null
    foreach ($i in 1..14) {
        $previousFocus = $AE::FocusedElement
        if ([Ci.Win32]::GetForegroundWindow() -ne [System.IntPtr]$window.Current.NativeWindowHandle -or $previousFocus.Current.ProcessId -ne $app.Id) {
            $interruption = Get-FrontProcess
            break
        }
        [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
        $changed = Wait-For {
            $current = $AE::FocusedElement
            if ($current.Current.ProcessId -ne $app.Id -or !$current.Equals($previousFocus)) { return $current }
            return $null
        } 4
        if (!$changed) { throw "Tab $i did not advance keyboard focus." }
        if ($changed.Current.ProcessId -ne $app.Id -or [Ci.Win32]::GetForegroundWindow() -ne [System.IntPtr]$window.Current.NativeWindowHandle) {
            $interruption = Get-FrontProcess
            break
        }
        $order += "$($changed.Current.ControlType.ProgrammaticName -replace 'ControlType.','') '$(Get-Label $changed)'"
    }
    if ($order.Count -eq 14) { break }
    if (!$interruption) { throw "Tab $i lost focus without a foreground process." }
    Write-Host "      Tab $i interrupted by $($interruption.ProcessName) after $($order.Count) stops."
    # A hosted Arm runner can show its own WSL installation prompt during the tour.
    # Only recover from that specific external window. Never send a key to it.
    $handle = [Ci.Win32]::GetForegroundWindow()
    $prompt = $AE::FromHandle($handle)
    if ($pass -ne 1 -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_ARCH -ne 'ARM64' -or
        $interruption.ProcessName -ne 'WindowsTerminal' -or $prompt.Current.ProcessId -ne $interruption.Id -or
        $prompt.Current.Name -notmatch '(?i)wsl\.exe') {
        throw "Unexpected foreground change at Tab $i."
    }
    Save-Shot '08-external-wsl-prompt'
    if ([Ci.Win32]::GetForegroundWindow() -ne $handle) { throw 'WSL prompt changed before minimization.' }
    [void][Ci.Win32]::ShowWindowAsync($handle, 6)
    Write-Host '      Hosted WSL prompt minimized. Restarting the entire keyboard sequence once.'
}
$order | ForEach-Object { Write-Host "      Tab -> $_" }
Check ($order.Count -eq 14) 'all 14 Tab stops stayed inside ForgerEMS'
Check (($order | Select-Object -Unique).Count -ge 6) 'Tab moves through distinct controls'
Check (@($order | Where-Object { $_ -like 'Window *' -or $_ -match " ''$" }).Count -eq 0) 'every Tab stop is a control with a name'
Save-Shot '08-keyboard-focus'

Step "Smallest window"
try {
    $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
    $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize(1100, 700)
    Invoke-Element (Find-Id $window 'NavToolkitButton')
    Save-Shot '09-toolkit-minimum'
} catch { Write-Host "      resize not available: $($_.Exception.Message)" }

Check (-not $app.HasExited) 'app still running after the tour'
if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(30000)) { $app.Kill(); Check $false 'app closed when asked' } }
$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; Level = 2; StartTime = (Get-Date).AddMinutes(-30) } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'ForgerEMS' })
Check ($crashes.Count -eq 0) 'no .NET crash events for ForgerEMS'

Step "Silent uninstall"
# The install folder can be one the user chose; a file of theirs in it must survive.
$theirs = Join-Path $appDir 'docs\my-own-notes.txt'
New-Item -ItemType Directory -Force (Split-Path $theirs) | Out-Null
Set-Content $theirs 'mine'
$uninstaller = Join-Path $appDir 'unins000.exe'
$p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
Check ($p.ExitCode -eq 0) "uninstaller exit code $($p.ExitCode)"
$gone = Wait-For { -not (Test-Path $exe) } 90
Check ([bool]$gone) 'program files removed'
Check (Test-Path $userData) 'user data kept'
Check (Test-Path $theirs) 'uninstall leaves a file it did not install'
# Listed for the record: anything of ForgerEMS's own that uninstalling left in the folder.
Get-ChildItem $appDir -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -ne $theirs -and $_.Name -notlike 'unins*' } |
    ForEach-Object { Write-Host "      left behind: $($_.FullName.Substring($appDir.Length))" }
Remove-Item $theirs -ErrorAction SilentlyContinue
if ($PreviousInstaller) { Check (Test-Path $personalNotes) 'uninstall preserves personal upgrade notes' }
if ($PreviousInstaller) { Check (Test-Markers) 'uninstall keeps the user''s settings, cache and reports' }

if ($PreviousInstaller) {
    Step "Roll back to the previous release, on the data this one leaves behind"
    $p = Start-Process $PreviousInstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    Check ($p.ExitCode -eq 0) "rollback installer exit code $($p.ExitCode)"
    $rolled = (Get-Item $exe).VersionInfo.ProductVersion
    Check ($rolled -eq $before) "rolled back to $rolled"
    $p = Start-Process $exe -ArgumentList '--self-test' -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill() }
    Check ($p.HasExited -and $p.ExitCode -eq 0) "the previous release still runs (exit $($p.ExitCode))"
    Check (Test-Markers) 'rolling back keeps the user''s settings, cache and reports'
    $p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    Check ($p.ExitCode -eq 0) "uninstall after rollback exit code $($p.ExitCode)"
}

Step "Clean reinstall"
$p = Start-Process $installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=desktopicon' -PassThru -Wait
Check ($p.ExitCode -eq 0) 'clean reinstall succeeds'
Check ((Get-Item $exe).VersionInfo.ProductVersion -eq $expectedVersion) 'reinstalled version matches'
Check (Test-Path (Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'ForgerEMS.lnk')) 'requested desktop shortcut exists'
Invoke-SelfTest $exe 'reinstalled'
$p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
Check ($p.ExitCode -eq 0) 'reinstall uninstalls cleanly'
Check (-not (Test-Path $exe)) 'reinstalled program removed'
Check (-not (Test-Path $startMenu)) 'Start Menu shortcut removed'
if ($PreviousInstaller) { Check (Test-Markers) 'reinstall preserves user settings, cache and reports' }

Step "Screenshots as text"
foreach ($shot in Get-ChildItem $out -Filter *.jpg | Sort-Object Name) {
    Write-Host "@@SHOT $($shot.Name) BEGIN"
    $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($shot.FullName))
    for ($i = 0; $i -lt $text.Length; $i += 4000) { Write-Host "@@B64 $($text.Substring($i, [Math]::Min(4000, $text.Length - $i)))" }
    Write-Host "@@SHOT $($shot.Name) END"
}

Step "Result"
if ($script:failures.Count -gt 0) { $script:failures | ForEach-Object { Write-Host "FAILED: $_" }; exit 1 }
Write-Host 'All Windows package checks passed.'
