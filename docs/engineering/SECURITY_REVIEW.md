# Security and reliability review

Scope: the changes on this branch and the paths they touch. It is a source
review plus automated checks, not a penetration test.

## Automated checks (2026-12-24)

| Check | Result |
| --- | --- |
| `dotnet list package --vulnerable --include-transitive` on both solutions | No known vulnerable packages |
| `tools/check-secrets.ps1` | One hit, a false positive: line 57 of `FORGEREMS-V1.2.4-FINAL-REPORT.md` matches an API-key pattern inside an ordinary hyphenated word. The same hit exists on the starting commit. |

## Runtime support

.NET 8 stopped receiving security fixes on 10 November 2026, and both apps ship
their runtime, so they moved to .NET 10 LTS (supported to November 2028).
Linux builds use the system's OpenSSL 3; the app says so if there is none.

## Defect found and fixed

**Drive validation trusted the OS file cache (P0).** The validator wrote test
files and read them straight back. The operating system served those reads from
memory, so a counterfeit or failing drive could pass, and benchmark read speeds
could be far too high. Fixed by reading past the cache
(`FILE_FLAG_NO_BUFFERING` on Windows, `posix_fadvise(DONTNEED)` after a flush on
Linux) in `Services/Storage/MediaReader.cs`. Results record whether the cache was
bypassed; when it was not, no read speed is claimed. Measured on Linux: a synced
file was 100% resident in the page cache before the advice and 0% after. Not yet
verified on a physical USB drive or on real Windows.

## Linux application

| Area | Design | Evidence |
| --- | --- | --- |
| Privileges | Runs as the user; never asks for root | No `sudo`/`pkexec` in code |
| Destructive actions | None: no format, partition or erase | Code review |
| System disk | Disks holding `/`, `/boot`, `/home`, swap and similar are never listed; protected mount points are refused by the shared safety check | `DriveDetectionTests` |
| Process launch | Argument lists, no shell; 20 s limit; process tree killed on timeout | `ProcessRunner.cs` |
| Opening things | `xdg-open` only for `https` URLs and existing folders, never files (a `.desktop` file would execute) | `PlatformTests` |
| Writing to a drive | Manifest paths resolved under the chosen root; `..`, drive letters, control characters and symbolic links are refused | `ToolkitTests` |
| Downloads | Published SHA-256 required; allow-listed hosts; staged, verified, then moved into place; existing files never overwritten | `ToolkitTests` with a local server |
| Confirmation | Validation and downloads ask first; focus starts on Cancel and stays in the dialog | Keyboard run |
| Stored data | Preferences, consent, verification records and logs under the user's XDG folders; verification records are not stored on the drive, so a drive cannot vouch for itself | `PlatformTests` |
| Install scripts | Per-user; remove only ForgerEMS's own paths; `--purge` is opt-in | Install and uninstall run on Ubuntu 24.04 |

The path guard checks for links before writing. Someone able to change the drive
during the write could race it; that needs local access to the same session.

## Windows application

The redesign did not change the backend scripts, elevation flow, update
verification, download verification, redaction or support-bundle code.

Observations for the owner, not changed here:

- 71 of 137 view-model commands have no control bound to them, including a WSL
  command runner and link/file safety tools. They are unreachable from the UI but
  still compiled. Removing them would reduce attack surface; confirm they are not
  planned features first.
- Release binaries are unsigned in preview builds. `release.yml` already fails
  closed without a certificate.

## Supply chain

- GitHub Actions stay pinned to commit SHAs; the new workflows reuse the same pins
  and have `contents: read` only.
- AppImage tooling is downloaded by the build script and checked against pinned
  SHA-256 values.
- New runtime dependencies are Linux-only: Avalonia 11.3.24 and its packages
  (MIT), listed in `src/ForgerEMS.Linux/packaging/THIRD-PARTY-NOTICES.txt`.
