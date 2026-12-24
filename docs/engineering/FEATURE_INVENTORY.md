# Feature inventory

Where each feature lives and its condition. Platform parity is in the
[cross-platform matrix](../CROSS_PLATFORM_FEATURE_MATRIX.md).

## Windows application

| Area | Entry point | Main code | Tests | Condition |
| --- | --- | --- | --- | --- |
| Terms gate, Welcome | First run | `TermsConsentStore` (Core), `MainViewModel` | Yes | Working |
| Overview | Nav 1 | `MainWindow.xaml` | XAML load | New |
| USB Builder: detect, verify, set up, update, managed downloads, profiles, packs, rename | Nav 2 | `UsbDetectionService`, `UsbBuilder*`, `backend/*.ps1` | Extensive | Working |
| Ventoy install/update | USB Builder | `VentoyIntegrationService` | Yes | Not exercised: needs Windows and a drive |
| Drive Validator | USB Builder | Core `DriveValidation`, `DriveValidatorWizardWindow` | Yes | Cache defect fixed |
| Benchmark and port mapping | Nav 3, mapping wizard | `UsbBenchmarkService`, Core `UsbFileBenchmarkEngine` | Yes | Working in tests; port map shown as raw text |
| System Intelligence, Hardware X-Ray | Nav 3 | `HardwareIntelligenceEngine`, sensor providers, scan script | Yes | Needs Windows hardware |
| Toolkit Manager: health, verify, readiness | Nav 4 | `Get-ForgerEMSToolkitHealth.ps1`, `MainViewModel` | Yes | 8 health-cache tests fail under Wine (PowerShell 7 vs 5.1) |
| Dr. Forge intake | Nav 4 (collapsed section) | `DrForgeCliBridge` | Yes | Needs the separate CLI |
| Driver Hub, Windows maintenance card | Nav 5 | Core `DriverHubCatalog`, `WindowsMaintenance` | Yes | Working |
| Settings, legal, updates, support bundle | Nav 6 | `SupportBundleExporter`, Core update check | Yes | Working |
| Activity log | Drawer | `MainViewModel` | Yes | Working |
| Wine compatibility mode | Automatic | `RuntimeCompatibilityService` | Yes | Experimental |

### Present in code, not reachable from the UI

Unchanged from the starting commit. 71 view-model commands have no bound control,
in these groups:

- toolkit download plan and saved profiles (add, remove, reorder, import, export);
- system report actions (standard and elevated scan triggers, open report files);
- diagnostics helpers (WSL checks and runner, backend and identity checks);
- link and file safety analysis and quarantine;
- port mapping capture steps and some validator commands, whose windows use their
  own handlers.

Treat them as dormant, not as features.

## Linux application

| Area | Page | Main code | Tests |
| --- | --- | --- | --- |
| Terms gate | First run | `MainViewModel`, `TermsConsentStore` | Documents |
| Overview | 1 | `OtherPages.cs` | - |
| Drives: list, mount, open, speed, validate | 2 | `DrivesPage.cs`, `LsblkParser`, `DriveService` | Detection, media |
| Toolkit: folder, categories, build, check, verify, download | 3 | `ToolkitPage.cs`, Core `Toolkit/` | Build, inspect, download |
| Driver Hub: search, open, copy, shortcut | 4 | `DriverHubPage.cs`, Core catalog | Shortcut |
| System facts, copy | 5 | `SystemInfoReader` | Fake sysfs |
| Settings: updates, data folders, documents | 6 | `OtherPages.cs` | Preferences, paths |
| Command line | `--version`, `--self-test` | `Program.cs` | Package checks |

View models themselves have no unit tests; they were exercised by running the app.
