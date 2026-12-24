# Baseline audit (before the product reconstruction)

Recorded 2026-12-24 on branch `claude/charming-heisenberg-pvt4dl`.

## Starting point

| Item | Value |
| --- | --- |
| Commit | `5a71a4b` (fix: harden credential redaction across diagnostics sinks) |
| Working tree | clean |
| Product version | `VERSION` = 1.2.4 |
| Application | ForgerEMS: Windows WPF desktop app (.NET 8), PowerShell backend |
| Linux support | none native; experimental "Wine compatibility mode" only |

## How it was measured

No Windows machine was available. Everything below ran on Linux:

| Tool | Version | Source |
| --- | --- | --- |
| .NET SDK (Linux host, matches `global.json`) | 8.0.419 | official `mcr.microsoft.com/dotnet/sdk` image |
| Windows .NET SDK (to run tests) | 8.0.419 | official Nano Server SDK image |
| Wine | 10.0 (tests), 9.0 (screenshots) | Ubuntu archives |
| Windows PowerShell stand-in | PowerShell 7.4.22 | NuGet `PowerShell` package |

Wine is not Windows. Fonts are open-licensed stand-ins (Open Sans for Segoe UI,
DejaVu for Consolas and Bahnschrift), so text metrics differ slightly from a real
Windows machine. Nothing here replaces testing on Windows.

## Build

`dotnet build ForgerEMS.sln -c Release -p:EnableWindowsTargeting=true`:
**0 errors, 89 warnings** (mostly CA analyzer suggestions).

## Tests

`vstest.console ForgerEMS.Wpf.Tests.dll` under Wine:

| Run | Passed | Failed | Total |
| --- | ---: | ---: | ---: |
| Wine's stub `powershell.exe` | 1685 | 95 | 1780 |
| With PowerShell 7.4 standing in | 1762 | 18 | 1780 |

The 18 remaining failures are tied to the emulated environment:

| Group | Count | Why |
| --- | ---: | --- |
| `ToolkitHealthCacheTests` | 8 | script behaviour differs between PowerShell 7 and Windows PowerShell 5.1 |
| `ReleaseCertificationTests` | 5 | Windows certificate APIs are incomplete under Wine |
| Wine detection tests | 3 | correct behaviour: the tests really are running under Wine |
| `ReleasePackagingClosureTests` | 2 | Windows-only release tooling |

This list of 18 names is the regression gate for the reconstruction: a failure
that is not on it counts as a regression.

## Running the app

- A loose build will not start under Wine 9 if `mscoree` is disabled; with
  compressed single-file publish it starts.
- Without fonts in the prefix, WPF terminates during the first text layout.
- The app detects Wine, forces software rendering and shows a compatibility banner.

## Screenshots

`docs/qa/screenshots/before/` holds: Terms gate, home, USB Builder, Port / USB
Intelligence, Toolkit Manager, Driver Hub, Settings and Drive Validator at
1440x900.

## Defects visible in the baseline

| # | Severity | Defect |
| --- | --- | --- |
| B1 | P1 | The backdrop is a poster painted with about 20 tool buttons (Disk Clone, Partition Grid, Network Radar, Remote Screen, Disk Health, ...) that do not exist. Clicking them does nothing. |
| B2 | P1 | The poster bleeds through every screen, behind navigation and content. |
| B3 | P1 | The landing view is only the poster: no status, no next step. |
| B4 | P2 | The status line reads `STATUS: ERROR | Backend not found | ... | 0 errors`, which contradicts itself. |
| B5 | P2 | Navigation uses text glyphs as icons; they render as empty boxes without the right font. |
| B6 | P2 | The compatibility banner is drawn over the header and hides it. |
| B7 | P2 | Inputs, combo boxes and check boxes are unstyled light controls on a dark theme. |
| B8 | P2 | Empty lists (Drive Validator targets, drive details) show blank space with no explanation. |
| B9 | P2 | Toolkit Manager leads with a long Dr. Forge disclaimer; toolkit content is below the fold. |
| B10 | P3 | Oversized buttons with heavy borders, oval "pills" used as decoration, repeated headings. |

"Backend not found" (B4) is partly an artefact of the test publish, which did not
stage the `backend/` folder next to the executable; the contradictory wording is real.
