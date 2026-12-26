# Architecture and safety review

## Execution paths

| Entry point | Implementation | Boundary and evidence |
| --- | --- | --- |
| Windows USB Builder → Full Rebuild | FullRebuildWindow.xaml → FullRebuildViewModel → MainViewModel.FullRebuild → shared ToolkitRebuild or Windows helper | Toolkit-only uses an ownership plan. Whole-drive erase and optional Ventoy are Windows-only and require explicit confirmation. Virtual tests do not verify physical device behavior. |
| Linux Toolkit → Add layout / Update / Rebuild | ToolkitView.axaml → ToolkitPage → ToolkitBuilder / ToolkitRebuild | Folder operations use ToolkitPaths. Selected USB identity is rechecked before writes. Manual folders have no physical identity. Linux does not offer whole-device erase. |
| Windows USB Intelligence / Drive Validator | MainViewModel.DriveValidator → DriveValidationTargetSafety → validation services | Target checks precede file-level tests. Destructive modes require a typed phrase. Physical full-capacity tests remain unverified. |
| Linux USB drives → Validate / speed check | DrivesView.axaml → DrivesPage → DriveService and shared safety and benchmark services | Mount identity is rechecked. No physical removable volume was present in the WSL test. |
| Settings → updates | GitHubReleaseUpdateCheckService → release metadata and artifact validation → platform UI | Hash, channel, version and runtime checks constrain offers. Unsigned installers require manual official download. Attestations are checked in workflows or manually. |
| Settings → support export | Windows exporter or Linux SupportBundleExporter | Local bundles redact and exclude sensitive caches. Review exported logs before sharing. |
| Website → release links / Kayla | Release sync script → site catalog and Worker knowledge | PR 29 adds metadata checks. Public site remains on the verified preview. Website and Worker need coordinated deployment after approval. |

## Findings

1. **Confirmed, fixed in this branch** — ToolkitPaths accepted Windows device names and trailing dots/spaces. Windows can normalize these names, making manifest destinations ambiguous. Reject reserved names, invalid characters and such segments on both platforms. Reject linked ancestors of the chosen root. See tests and verification. Concurrent changes between checks and file operations remain a race.
2. **Residual high risk** — Drive letters and labels can be reused. Windows checks physical storage evidence and rechecks at transitions, but serials can be absent or spoofed. A process mutex cannot lock out other applications or hot swaps. Fail closed on ambiguous devices and test same-model devices, hubs and unplug during virtual operations before physical certification.
3. **Residual high risk** — SHA-256 establishes equality with a supplied digest. An attacker controlling both artifact and metadata can replace both. Protect release workflow identities and enforce provenance against the exact revision. Plan signed, expiring metadata and rollback protection before enabling privileged unattended installation.
4. **Residual medium risk** — File-level validation tests available space. Controller aliasing, thermal faults and firmware behavior can invalidate assumptions about preserved files. Distinguish verified bytes from reported capacity and require backups before full-device tests.
5. **Residual medium risk** — A successful virtual erase provides no evidence of real firmware boot or recovery after power loss. An interrupted erase requires re-enumeration and fresh consent. No automatic rollback exists.
6. **Residual medium risk** — Redaction is heuristic and diagnostics can contain private context. Keep exports local, minimize fields, and ask users to review before sharing.

## Review boundaries

The shared artifact client disables automatic redirects, restricts hosts, caps response sizes and retries, and strips URL query strings from logs. Artifact downloads use expected hashes, temporary files and optional Authenticode checks. Inspect each descriptor's allowed hosts and checksum origin before enabling a source. Toolkits are separate from installation media licenses.

The review examined representative entry points and safety services. It did not prove all privileged subprocess paths, every catalog URL or every dependency safe. Review argument construction, effective privilege, temp ownership, extraction and process termination for each new provider. Formal penetration testing and physical certification remain open.

## Test quality

Existing unit tests cover many safety branches, but mocked disks cannot prove device identity under real hot swap. UI Automation tests establish focus order, not screen-reader speech. Virtual disk workflows exercise actual formatting and capacity handling but cannot prove controller behavior. Add deterministic fault injection at each write, rename and cancellation boundary, filesystem corruption fixtures, and randomized path and manifest tests. Keep tests on isolated temporary files or virtual disks.

