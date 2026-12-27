# Phase II verification record

## Scope

Continues draft [PR 23](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/23) (`codex/phase-ii-140` at `5f8a1dd`) on isolated branch `antigravity/phase-ii-continuation`. Public distribution (`v1.3.1-preview.2`), `main`, stable draft PR 20, and integration draft PR 21 remain unchanged. No physical disk was written, no release or website deployment was triggered, and additional spending was $0.

## Continuation changes

- **P0 · Release provenance enforcement (`SignedReleaseManifest.cs`)**: Replaced `System.Version` parsing with `AppSemanticVersion` so both `stable` and `preview` SemVer labels (including numeric prerelease precedence such as `1.4.0-preview.10` > `1.4.0-preview.2`) are verified, rejected `v`-prefixed versions and channel/prerelease mismatches, validated strict 64-character hex SHA-256 digests, and compared artifact digests in constant time (`CryptographicOperations.FixedTimeEquals`).
- **P0 · Device identity (`UsbTargetSafety.cs`, `MainViewModel.cs`)**: Extracted normalized duplicate volume-serial detection into `UsbTargetSafety.GetDuplicateVolumeIdentityReason` so hyphen/case/whitespace variants (for example `1234-ABCD` vs `1234abcd`) are consistently caught across platforms while sibling partitions on one physical USB device remain distinct.
- **P0 · Crash-safe atomic exports and symlink guards (`ToolkitProfile.cs`, `StorageReport.cs`, `ToolkitPage.cs`)**: Upgraded `ToolkitProfile.Save` and `StorageReport.Export` to validate output paths via `ToolkitPaths.TryResolve`, refuse overwriting existing files or directories, write to a sibling GUID `.tmp` file with `Flush(flushToDisk: true)`, and atomically `File.Move(..., overwrite: false)` with guaranteed temp cleanup. Hardened `ToolkitProfile.Read` against symlinks, unmapped JSON properties, and duplicate verified destinations. Guarded `App.Dialogs` against null dereference in `ToolkitPage.ImportProfileCommand`.
- **P0 · Package and license inventory reconciliation (`nuget-inventory.py`, `nuget-inventory-linux.json`, `verify-notices.py`, `THIRD-PARTY-NOTICES.txt`)**: Extended `nuget-inventory.py` to support `--output` and multi-input runs, captured the resolved Linux NuGet inventory (`nuget-inventory-linux.json`), reconciled pinned versions in `src/ForgerEMS.Linux/packaging/THIRD-PARTY-NOTICES.txt`, added the missing transitive `System.IO.FileSystem.AccessControl 5.0.0` disclosure and `.NET 10` target note to `providers/sensors/THIRD-PARTY-NOTICES.txt`, and added automated Python and xUnit reconciliation checks covering both platforms.
- **P1 · Target clarity (`ToolkitView.axaml`, `FullRebuildViewModel.cs`)**: Displayed the active target folder directly under Linux toolkit write actions, added accessible names to profile buttons, added a compact empty-state explanation to `FullRebuildViewModel.SelectedDetails` without altering the 14 Tab stops in `FullRebuildWindow`, and included connection bus type alongside model, capacity, and serial number in `UsbDiskRow.Describe`.
- **Cross-platform test parity (`PhaseTwoTests.cs`, `PhaseTwoCoreTests.cs`)**: Added unit coverage for all continuation invariants on both Linux and Windows test suites.

## Local verification (Linux x64)

| Check | Status | Evidence |
| --- | --- | --- |
| `dotnet build ForgerEMS.Linux.sln -c Release` | PASS | 0 errors, 0 new warnings |
| `dotnet test ForgerEMS.Linux.sln -c Release` (excluding `ABuild_ReportsItsPreviewLabel` due to VM SDK 10.0.115 vs `global.json` 10.0.400) | PASS | 223 passed, 0 failed, 5 hardware-dependent skips |
| `python3 docs/audits/next-generation/verify-notices.py` | PASS | Windows 10/10 runtime packages reconciled; Linux 17/17 runtime packages reconciled; 0 missing |
| Linux self-contained publish (`linux-x64`) + `./forgerems --self-test` | PASS | OpenSSL, version 1.4.0, 206 catalog items, download policy, drive listing, system info |
| Full Windows build, WPF suite, packaging & hosted install tests | PENDING CI | Exercised via Draft PR GitHub Actions (`build`, `linux`, `package`) |

## Remaining owner-gated items

Physical USB certification, native Linux hardware/boot verification, desktop Windows SmartScreen/UAC/installer lifecycle, screen-reader and scaling verification, code signing decision, and any merge/publication/deployment remain owner-gated per `07_CURRENT_HANDOFF.md`.
