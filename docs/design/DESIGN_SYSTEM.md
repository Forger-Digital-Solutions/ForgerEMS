# ForgerEMS design system

One visual language, implemented twice:

| Platform | Tokens | Components |
| --- | --- | --- |
| Windows (WPF) | `src/ForgerEMS.Wpf/Themes/Tokens.xaml` | `Themes/Controls.xaml`, `Themes/Icons.xaml` |
| Linux (Avalonia) | `src/ForgerEMS.Linux/Styles/Theme.axaml` | same file, `Styles/Icons.axaml` |

There is no shared resource format between the two frameworks, so token values
are duplicated. Change both together.

## Principles

1. Show only what was read from the machine. No placeholder numbers, no
   decorative controls.
2. One accent action per view. Everything else is neutral.
3. Status is always words first, colour second.
4. Empty states say why they are empty and what to do.
5. Dense enough for a repair bench, quiet enough to read at a glance.

## Colour

| Role | Value |
| --- | --- |
| App background / rail | `#111316` / `#0C0E10` |
| Surface / raised / hover | `#171A1E` / `#1E2227` / `#282D34` |
| Input fill | `#0F1114` |
| Panel border / strong border / input border | `#2A2F36` / `#3B424B` / `#68727E` |
| Text: primary / secondary / muted / disabled | `#E8EAED` / `#AEB5BE` / `#8B949F` / `#626A74` |
| Accent / hover / pressed / text on accent | `#E2823A` / `#EF944D` / `#C96E2B` / `#17100A` |
| Good / attention / problem / busy | `#5BBF8E` / `#E0B252` / `#EB6F68` / `#6AA9E0` |

### Contrast (computed from the values above)

| Pair | Ratio | WCAG 2.2 |
| --- | --- | --- |
| Primary, secondary, muted and status text on every surface, including hover | 4.5:1 or better | AA text |
| Text on accent buttons | 6.7:1 | AA text |
| Status chip text on its tint | 8.2 to 9.5:1 | AA text |
| Input and drop-down border on panels | 3.6:1 | 1.4.11 |
| Check box border | 6.2:1 | 1.4.11 |
| Focus ring | 15.4:1 | 2.4.13 |
| Disabled text | 2.5 to 3.5:1 | exempt |
| Panel borders | 1.3:1 | decorative; panels are also separated by fill and spacing |

## Type, space, shape

- Type scale: 11, 12, 13 (body), 14 (section), 16, 20 (page title).
- Fonts: Segoe UI and Consolas on Windows; Inter (bundled) and DejaVu Sans Mono on Linux.
- Spacing steps: 4, 8, 12, 16, 24.
- Radius: 4 px controls, 6 px panels and overlays.
- Icons: original single-weight line icons; identical path data on both platforms.

## Components

| Component | Windows | Linux | Notes |
| --- | --- | --- | --- |
| Primary button | default `Button` | `Button.primary` | One per view. |
| Secondary button | `SecondaryButtonStyle`, `FooterButtonStyle` | default `Button` | |
| Quiet button | `QuietButtonStyle` | `Button.quiet` | Row and toolbar actions. |
| Text field, drop-down, check box, radio | implicit styles | theme overrides | 3:1 boundary. |
| Navigation | rail buttons with `NavigationIcon.Icon` | `ListBox.nav` | Selected: soft accent fill and semibold. |
| Panel | `GroupBox` / panel borders | `Border.panel` | |
| Table | `DataGrid` | `ListBox` rows | Has an empty state. |
| Status chip | status tint brushes | converters on `StatusKind` | Carries a word. |
| Progress | `ProgressBar` | `ProgressBar` | Indeterminate when the total is unknown. |
| Dialog | owned windows | in-window overlays | Focus moves in, stays in, returns. |

## States every new screen needs

Empty, loading or busy, success, failure with a next step, disabled with the
reason visible nearby, and cancel for anything that takes more than a few seconds.
