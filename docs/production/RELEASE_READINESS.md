# Release readiness

Assessed 2026-12-24 on branch `claude/charming-heisenberg-pvt4dl`.
Nothing has been published, merged or released.

## Verdict

**Not ready for production release. Ready for hands-on testing on real hardware.**
Neither app has touched a physical USB drive, the Windows app has not run on
Windows since the redesign, and the new CI workflows have never run.

## Quality gates

| Gate | Result | Basis |
| --- | --- | --- |
| A. Functional integrity | **Not verified** | No known P0 remains. Linux workflows ran against a simulated drive; Windows workflows only in tests and Wine. |
| B. Visual quality | **Pass** | One design system on both; major screens inspected. Exception: the Windows port map is still raw text. |
| C. Engineering quality | **Not met** | Builds have 0 errors; Linux tests pass; no new Windows test failures. 18 Windows tests have never passed in this environment, and the Windows view model is still about 14,000 lines. |
| D. Usability | **Pass by inspection** | Clear navigation, confirmations, empty states, actionable errors. No user testing. |
| E. Accessibility | **Not met** | Contrast computed and fixed; Linux run by keyboard. Windows keyboard order not re-tested; screen readers and 200% scaling untested on both. |
| F. Performance | **Not verified** | No targets were defined. Measurements in the [product audit](../audits/FULL_PRODUCT_AUDIT.md) show no severe regression. |
| G. Security | **Pass** | No known vulnerable packages; secret scan clean apart from a documented false positive. See the [security review](../engineering/SECURITY_REVIEW.md). |
| H. Production readiness | **Not met** | Workflows not run on GitHub; binaries unsigned; Windows packaging only verified under Wine. |

## Acceptance criteria from the cross-platform directive

| Criterion | State |
| --- | --- |
| Windows builds and retains functionality | Builds; all bound commands still bound; no new test failures. Not confirmed on Windows. |
| Linux launches natively and implements its documented workflows | Met on Ubuntu 24.04, simulated drive |
| Shared logic reused; platform code isolated | Met |
| Both interfaces substantially improved | Met |
| Major screens visually inspected | Met (Windows under Wine) |
| Critical tests pass | Met relative to the baseline; see gate C |
| Linux packaging verified | .deb and tar.gz installed and removed on Ubuntu; AppImage run with extract-and-run only |
| Windows packaging verified on a Windows environment | **Not met.** Blocked: no Windows machine. |
| Parity documented; limitations disclosed | Met |
| No unauthorized release | Met |

## To reach a release

See "Before any release" in [REMAINING_WORK](REMAINING_WORK.md).
