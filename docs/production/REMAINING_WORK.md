# Remaining work

## Before any release (needs the owner's equipment or accounts)

1. **Open a pull request so CI runs.** The branch is pushed, but `build.yml` and
   `linux.yml` run only for pull requests and `main`, and `package.yml` can be
   started by hand only once it is on `main`. None has run on GitHub.
2. **Test the Windows app on real Windows 10 and 11.** Install, first run, every
   page, keyboard order, upgrade from the published preview, uninstall.
3. **Test with real USB drives on both platforms.** Detection, hot-plug, mounting,
   speed, validation (including a known-bad drive if one is available), toolkit
   build and downloads against real vendors.
4. **Sign the Windows binaries** through the existing `release.yml` path.
5. Test the Linux packages on at least one non-Ubuntu distribution, on Wayland,
   and the AppImage with FUSE.
6. Have the Linux terms wording reviewed. It differs from Windows only in the
   product description and in omitting the sensor-provider section.

## Product

| Priority | Item |
| --- | --- |
| P1 | Screen-reader and 200% scaling checks on both apps |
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

State on 2026-12-24, branch `claude/charming-heisenberg-pvt4dl`, started from `5a71a4b`.

- Done: baseline and audit, shared Core, Linux app and packages, Windows UI
  reconstruction, validation cache fix, accessibility pass, CI workflows, documents.
- Not done: everything under "Before any release".
- Next step: open a pull request, fix whatever CI reports, test its artifacts on
  real machines, and record the results in [TEST_RESULTS](../qa/TEST_RESULTS.md).
- Verify locally: `dotnet test ForgerEMS.sln -c Release` on Windows;
  `dotnet test ForgerEMS.Linux.sln -c Release` and
  `tools/linux/build-linux-release.sh` on Linux.
