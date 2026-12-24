# UI reconstruction

What changed on screen, and why. Screenshots: `docs/qa/screenshots/before/`
and `docs/qa/screenshots/after/`. Tokens and components:
[DESIGN_SYSTEM.md](DESIGN_SYSTEM.md). Defect numbers (B1..B10) are from the
[baseline audit](../audits/BASELINE_AUDIT.md).

## Windows application

The application, its view model and every bound command were kept. The shell and
the visual layer were rebuilt.

| Change | Fixes |
| --- | --- |
| Removed the poster backdrop with about 20 painted, non-working tool buttons | B1, B2 |
| New Overview page as the landing view | B3 |
| Status line reads as one sentence with the current task, drive and error count | B4 |
| Line icons replace text glyphs in navigation and action tiles | B5 |
| Compatibility banner has its own row | B6 |
| Dark styles for every input, list, table, tab, scroll bar and tooltip, in the dialog windows too | B7 |
| Empty states for drive details, toolkit table and validator targets; duplicate banner hidden | B8 |
| Dr. Forge moved into a collapsed section below the toolkit | B9 |
| Removed decorative pills, "What's included" block and repeated headings | B10 |
| Keyboard focus moves to the page after mouse navigation | accessibility |

## Linux application (new)

Six pages (Overview, USB drives, Toolkit, Driver Hub, System, Settings), a
persistent activity log, first-run terms, a confirmation dialog before anything
writes to a drive, and native folder picking. Built with the same tokens, icons
and wording as the Windows app.

## Still rough

- **Port / USB Intelligence (Windows)** still ends in a raw diagnostic text dump
  of the port map. It is real data, poorly presented.
- **Windows view density.** The builder and toolkit pages remain long; splitting
  them means splitting `MainViewModel`, which was out of scope.
- **High-DPI, screen readers and Windows High Contrast** were not tested on either platform.
