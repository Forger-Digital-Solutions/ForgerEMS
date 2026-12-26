# Implementation and verification

## Scope

Base revision 9d7f2e68df071a563e5fd0547a9f54608f1e7ce1, draft [PR 21](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/21). Work is on codex/independent-audit-140. The stable branch [PR 20](https://github.com/Forger-Digital-Solutions/ForgerEMS/pull/20) and website [PR 29](https://github.com/Forger-Digital-Solutions/forger-digital-solutions.github.io/pull/29) were left unchanged. The public preview was left unchanged.

## Changes

- src/ForgerEMS.Core/Toolkit/ToolkitPaths.cs rejects Windows reserved device names, invalid characters, trailing dots and spaces across platforms. It also checks root ancestors for links.
- tests/ForgerEMS.Linux.Tests/ToolkitTests.cs adds path and linked-ancestor regressions. The link test requires Linux and is skipped on Windows.
- tests/ForgerEMS.Wpf.Tests/ToolkitHealthScriptRegressionTests.cs drains both redirected process pipes while waiting and terminates its own timed-out child. A local full run timed out in this harness. The focused suite passed after the fix.
- docs/audits/next-generation contains the independent reports, source evidence, screenshots and reproducible inventory and MSIX scripts. No new runtime dependency or third-party binary was added.

## Results

| Check | Status | Evidence |
| --- | --- | --- |
| Windows full suite | PASS | 1,845 passed, 2 hardware-dependent skips after the harness fix |
| Toolkit path tests | PASS | 28 passed, one Linux-only skip on Windows before the additional ancestor test |
| Health script regression tests | PASS | 7 passed after pipe handling correction |
| Linux suite on Windows | FAIL, unsupported host | 183 passed, 12 skipped, 22 failed. Failures included missing python3 and Windows path semantics. Native Linux CI is required. |
| Linux self-contained build | PASS | Published x64 and ran under WSL Ubuntu |
| Linux self-test | PASS | OpenSSL, version, catalog, policy, drive listing and system information |
| Linux GUI | PASS | WSLg first-run screen captured without accepting terms |
| Windows UI | PASS for prior baseline evidence | Hosted installed-app screenshot and keyboard automation from PR 21 |
| MSIX packaging | PASS | MakeAppx created an unsigned x64 package with staged backend, 98 entries and 12 scripts |
| MSIX install, elevation and Store review | NOT TESTED | Requires isolated Windows installation and approved signing identity |
| Physical USB, firmware boot and native accessibility | BLOCKED | Requires dedicated media and owner-assisted hardware testing |
| Full security or legal certification | NOT TESTED | This is a focused engineering review |

## Reproduction

Run dotnet test ForgerEMS.sln -c Release. Run the Linux tests on Linux to exercise the skipped link test. Generate upstream snapshots with collect.py and verify-licenses.py using an authenticated GitHub CLI. They query public metadata and do not install tools. Generate the NuGet inventory from dotnet list package --include-transitive --format json. Run build-msix-poc.ps1 with a new output directory on Windows with the .NET SDK and Windows SDK. It creates a package without signing or installing it.

## Resource observations

Five WSL Ubuntu self-test processes took 7.638, 6.891, 6.869, 3.928 and 2.969 seconds. Maximum child RSS was 55,288 KiB. These runs overlapped local test activity. They include startup and self-test work, and cannot establish GUI startup latency or idle CPU. The unsigned MSIX prototype was 14,733,867 bytes. These figures describe the framework-dependent package and this environment.

## Website and Kayla

PR 29 remains a draft on main. The current public site describes the verified preview. Keep the new research features out of download and compatibility claims. After a release is approved, sync the exact verified release metadata, review architecture and signing labels, test download links and checksum copy, and update Kayla knowledge from the same reviewed content. Publish the website and Worker through the existing approved release process. Add capability labels for available, in development, experimental and planned content.

## Decision

Continue controlled internal testing. The path fix and harness repair are suitable for review. The MSIX experiment proves packaging only. No physical disk was written, no release was published, no agreement was accepted and additional spending was $0.

