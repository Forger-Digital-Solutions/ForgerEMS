# Visual verification

Both applications were run and inspected screen by screen. Screenshots:
`screenshots/before/` and `screenshots/after/{windows,linux}/`.

## What the screenshots are, and are not

| Platform | How it ran | Limits |
| --- | --- | --- |
| Windows app | Wine 10 on an X virtual display, 1440x878 and 1100x700 | **Not Windows.** Fonts are open-licensed stand-ins for Segoe UI and Consolas, rendering is software, and the Wine compatibility banner is visible in every shot. |
| Linux app | The packaged build on Ubuntu, X virtual display with openbox, 1280x800 | Ubuntu only. No Wayland session, no HiDPI, no real USB drive. |

The drive in the Linux screenshots is **simulated**: a test `lsblk` on `PATH`
reports a USB stick whose data partition is a folder on a virtual disk. The
toolkit, validation and speed results are real operations on that folder. They
say nothing about any USB hardware, and the read speed is withheld because it is
faster than a USB link could be.

## Screens inspected

| Windows | Linux |
| --- | --- |
| Terms (before only), Overview, USB Builder, USB Intelligence, Toolkit Manager, Driver Hub, Settings, Drive Validator, port mapping wizard, full logs; Overview, Builder and Toolkit at minimum size | Terms, Overview, USB drives, Toolkit, Driver Hub, System, Settings, confirmation dialog, speed check, validation, document dialog, keyboard focus states |

## Refinement loop: seen on screen, then fixed

| Seen | Fix |
| --- | --- |
| Privacy dialog on Linux described Windows paths | Linux documents |
| Tab moved from navigation to the activity log, skipping the page | Layout order changed |
| Validation result printed the engine's raw metrics line | Metrics go to the log |
| Input fields barely visible against panels | 3:1 input border on both platforms |
| Earlier rounds: clipped support text in the Windows rail, duplicate banners, blank empty states, status line contradiction | Fixed during reconstruction |

## Open visual items

- USB Intelligence shows the port map as raw diagnostic text.
- Under Wine, the compatibility banner reports that its Linux helper probe failed.
  This is the existing Wine-mode behaviour in this container.
