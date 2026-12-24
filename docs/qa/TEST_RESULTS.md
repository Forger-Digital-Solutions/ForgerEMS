# Test results

Run on 2026-12-24 from commit `1355076`. No native Windows machine and no
physical USB drive were available.

## Automated tests

| Suite | Environment | Passed | Failed | Total |
| --- | --- | ---: | ---: | ---: |
| `ForgerEMS.Wpf.Tests` before this work (`5a71a4b`) | Wine 10, PowerShell 7.4 standing in | 1762 | 18 | 1780 |
| `ForgerEMS.Wpf.Tests` now | same | 1766 | 18 | 1784 |
| `ForgerEMS.Linux.Tests` | Ubuntu, .NET 8.0.419 | 50 | 0 | 50 |

The Windows failures are the same 18 named tests before and after: 8 toolkit
health-cache tests (PowerShell 7 differs from 5.1), 5 release-certification
tests (certificate APIs under Wine), 3 Wine-detection tests (they really are
under Wine) and 2 release-tooling tests. **They have never been seen to pass in
this environment**; CI on Windows is the place to confirm them.

Flakes seen during this work, each passing on the next run:

- `SystemIntelligenceReports_LocalPathCopyAndSanitizedSummaryStaySeparate` failed once in a full run;
- `ManifestExtras_DeclaresExpectedDropDirectory` once read a NUL byte from an intact file;
- one run aborted with a test-runner communication error after 1460 tests.

One regression was caught by the final run and fixed before these results: a
new link in a packaged document pointed at a file the Windows package does not
ship (`PackagedMarkdownLinks_AllRelativeTargetsResolve`).

## Build and static checks

| Check | Result |
| --- | --- |
| `ForgerEMS.sln` Release build | 0 errors. 122 warning lines against 89 before; WPF's temporary markup project now repeats the app's warnings, and unique new warnings were fixed |
| `ForgerEMS.Linux.sln` Release build | 0 errors |
| Vulnerable packages | none |
| Secret scan | one false positive, also present before |
| `dotnet format whitespace` (Linux solution) | one moved file, not changed |

## Package tests

| Package | Test | Result |
| --- | --- | --- |
| `.deb` | Clean Ubuntu 24.04 root: install, `--version`, `--self-test`, window stays open 15 s, remove | Pass, nothing left |
| `.tar.gz` | Self-test, `install.sh`, run, `uninstall.sh --purge` | Pass |
| AppImage | `--self-test` with extract-and-run | Pass; FUSE mounting not tested |
| Windows unsigned build | `build-release.ps1 -UnsignedCandidate` under Wine | Pass: installer 59.9 MB, ZIP 80.0 MB |
| Windows installer and ZIP | Checksums, self-test, silent install, installed self-test, silent uninstall under Wine | Pass: checksums match; ZIP and installed self-tests exit 0 with the bundled backend verified; uninstall removes the program and keeps user data |

## Not tested

Real Windows. Real USB hardware. Downloads from real vendors. Other Linux
distributions, Wayland, arm64. Screen readers, High Contrast, HiDPI. The GitHub
Actions workflows, which have never run.
