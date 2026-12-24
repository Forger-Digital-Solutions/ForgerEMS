# Remaining work

## Before a stable release (needs the owner's equipment or accounts)

1. **Test with real USB drives on both platforms.** Detection, hot-plug, mounting,
   speed, validation (including a known-bad drive if one is available), toolkit
   build and downloads against real vendors.
2. **Try the Windows app on a Windows 10 and 11 desktop.** CI covers a Windows
   Server runner; SmartScreen, the administrator prompt and Ventoy are unchecked.
3. **Sign the Windows binaries** through the existing `release.yml` path.
4. Run a screen-reader program (Narrator, NVDA, Orca) over both apps.
5. Try the Linux packages on a Wayland desktop.
6. Have the Linux terms wording reviewed. It differs from Windows only in the
   product description and in omitting the sensor-provider section.

Publishing steps for the preview are in the
[final release report](../../FORGEREMS_FINAL_RELEASE_REPORT.md).

## Product

| Priority | Item |
| --- | --- |
| P1 | 200% scaling checks on both apps |
| P2 | Linux support-bundle export with the existing redaction rules |
| P2 | Readable port map on the Windows Intelligence page |
| P2 | Parity test between `ToolkitCategories.cs` and `Update-ForgerEMS.ps1` |
| P2 | Split `MainViewModel` by page |
| P2 | Unit tests for the Linux view models |
| P3 | Decide the fate of the 71 unreachable commands |
| P3 | Validation tile map, per-item selection and port mapping on Linux |
| P3 | Show unlocked volumes of encrypted (LUKS) USB drives on Linux; today only the locked partition is listed, unmounted |
| P3 | Linux arm64 build |
| P3 | `dotnet format` issue in `ForgerEmsEnvironmentConfiguration.cs` |

## Continuation checkpoint

State on 2026-12-24, branch `claude/charming-heisenberg-pvt4dl`, started from `5a71a4b`, version 1.3.0.

- Done: reconstruction, .NET 10, draft pull requests for the app (#6) and website
  (#18), CI on real runners, packaging tests, release preparation.
- Not done: merge, publish, deploy (owner approval); everything under "Before a
  stable release".
- Next step: the approvals listed in the final release report, in order.
- Verify locally: `dotnet test ForgerEMS.sln -c Release` on Windows;
  `dotnet test ForgerEMS.Linux.sln -c Release` and
  `tools/linux/build-linux-release.sh` on Linux.
