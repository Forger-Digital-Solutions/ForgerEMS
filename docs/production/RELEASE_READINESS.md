# Release readiness

Assessed 2026-12-24 for version 1.3.0. Nothing has been published, merged or
released. Steps, approvals and rollback are in the
[final release report](../../FORGEREMS_FINAL_RELEASE_REPORT.md).

## Verdict

**Ready to publish as a public preview. Not ready to be called stable.**
A stable release needs a code-signing certificate under the repository's own
rules, and neither app has been used with a physical USB drive.

## Quality gates

| Gate | Result | Basis |
| --- | --- | --- |
| A. Functional integrity | **Not verified** | No known P0. Install, launch and navigation are verified on real runners; drive operations only against simulated or virtual drives. |
| B. Visual quality | **Pass** | One design system; every main screen photographed on Windows and Linux. The Windows port map is still raw text. |
| C. Engineering quality | **Partly met** | All tests pass on real Windows and Linux runners. The Windows view model is still about 14,000 lines. |
| D. Usability | **Pass by inspection** | No user testing. |
| E. Accessibility | **Partly met** | Keyboard order and UI Automation exposure verified on Windows; keyboard on Linux; contrast computed. No screen-reader program has been run. |
| F. Performance | **Not verified** | No targets were defined; see the [product audit](../audits/FULL_PRODUCT_AUDIT.md). |
| G. Security | **Pass** | No known vulnerable packages; supported runtime. Binaries are unsigned. |
| H. Production readiness | **Partly met** | Build and package workflows run on GitHub. `preview-release.yml` cannot run until it is on `main`. |

## Acceptance criteria

| Criterion | State |
| --- | --- |
| Windows builds and retains functionality | Met on a Windows Server runner; every command bound before is still bound |
| Linux launches natively and implements its documented workflows | Launch met on Ubuntu 22.04 and 24.04, Debian 12, Fedora 45; workflows against a simulated drive |
| Shared logic reused; platform code isolated | Met |
| Both interfaces substantially improved; major screens inspected | Met |
| Critical tests pass | Met |
| Linux packaging verified | Met |
| Windows packaging verified on Windows | Met on a Windows Server runner, not Windows 10 or 11 |
| Parity documented; limitations disclosed | Met |
| No unauthorized release | Met |
