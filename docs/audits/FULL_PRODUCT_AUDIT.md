# Full product audit

Audit of ForgerEMS as found at `5a71a4b`, with the state after this branch.
Visual defects with screenshots are in the [baseline audit](BASELINE_AUDIT.md).
Detail by topic: [features](../engineering/FEATURE_INVENTORY.md),
[architecture](../engineering/ARCHITECTURE_REVIEW.md),
[security](../engineering/SECURITY_REVIEW.md).

## Verdict at the start

A capable, well-tested technician backend behind an interface that undermined it:
the landing screen was a picture of tools that did not exist, controls were half
themed, and one core safety feature (drive validation) could pass a bad drive.

## Findings

| # | Severity | Area | Finding | State |
| --- | --- | --- | --- | --- |
| A1 | P0 | Function | Drive validation and read speeds came from the OS cache | Fixed |
| A2 | P1 | Visual, function | Painted backdrop with about 20 non-working buttons, visible behind every screen | Fixed |
| A3 | P1 | UX | No overview, status or next step on launch | Fixed |
| A4 | P1 | Platform | No native Linux application | Built |
| A5 | P2 | UX | Contradictory status line | Fixed |
| A6 | P2 | Visual | Glyph icons, unstyled inputs, banner covering the header | Fixed |
| A7 | P2 | UX | Blank empty states; long disclaimer above toolkit content | Fixed |
| A8 | P2 | Accessibility | Input borders below 3:1 | Fixed |
| A9 | P2 | Architecture | 14,000-line view model holds most Windows behaviour | Open |
| A10 | P3 | Architecture | 71 of 137 commands unreachable from the UI | Open, owner decision |
| A11 | P3 | UX | Port map shown as a raw diagnostic dump | Open |
| A12 | P3 | Release | Preview binaries are unsigned | Open, needs a certificate |

Found in the new Linux app during testing and fixed on this branch:

| # | Severity | Finding |
| --- | --- | --- |
| L1 | P1 | Toolkit backslash paths did not resolve for Driver Hub shortcuts on Linux (shared code) |
| L2 | P2 | Help and legal panels described Windows: `%LOCALAPPDATA%`, Dr. Forge, a sensor library not shipped |
| L3 | P2 | Tab left open dialogs; the activity log came before page content in keyboard order |
| L4 | P2 | The shell helper would open any file, including launchers |
| L5 | P3 | Muted text 4.2:1 on hover |

Found by running the packages on real CI runners, and fixed:

| # | Severity | Finding |
| --- | --- | --- |
| C1 | P1 | Screen readers could reach nothing on any Windows page (also in the published preview) |
| C2 | P1 | Built on .NET 8, which left support on 10 November 2026 |
| C3 | P2 | The Linux app crashed on Fedora 45, which has only OpenSSL 4 |
| C4 | P3 | Status colours were tied to the thread that created them |

## Accessibility (WCAG 2.2 AA)

| Criterion | Linux | Windows |
| --- | --- | --- |
| Text and non-text contrast | Computed, passes | Computed, passes |
| Keyboard operation | Terms, navigation, settings, dialogs run by keyboard only | Tab order from the navigation through page content verified on a CI runner |
| Focus visible and order | Checked in screenshots | Checked in CI screenshots; every stop is a named control |
| Exposed to assistive technology | Not checked | Page content verified through UI Automation on every page |
| Names for controls | Text labels; explicit names on navigation and log toggle | Existing names kept |
| Screen reader, high contrast, 200% scaling | **Not tested** | **Not tested** |

This is not a conformance claim.

## Performance

Measured in a 4-CPU cloud container with software rendering. Use for
before/after comparison only, not as what users will see.

| Measure | Before | After |
| --- | --- | --- |
| Windows app, launch to window under Wine, median of 5 | 1.62 s | 1.73 s (run-to-run spread is about 0.2 s: no improvement) |
| Windows app, resident memory after 10 s | 401 MB | 367 to 382 MB |
| Windows installer | 61.8 MB (published preview) | 59.9 MB (local unsigned build) |
| Windows portable ZIP | 81.7 MB (published preview) | 80.0 MB (local unsigned build) |
| Linux app, launch to window, median of 5 warm starts | - | 1.22 s |
| Linux app, resident memory | - | 193 MB |
| Linux app, idle CPU | - | about 0.8% of one core (drive polling) |
| Linux downloads | - | .deb 28.8 MB, AppImage 36.3 MB, tar.gz 38.6 MB |
