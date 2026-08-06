# Changelog

All three versions are tagged in git and retrievable as complete source with
`git checkout v1.1.0` (or `v2.0.0`, `v2.5.0`).

---

## 2.5.0 — 6 August 2026 (`v2.5.0`, commit `e7a3836`)

A polish release. Everything worked in 2.0.0; this made it look and feel like one app rather than
seven pages built at different times.

### Process control — behaviour change

**Stop, Start and Restart now always force-kill.** The graceful `-shutdown` ladder was removed
outright, not bypassed, so it cannot creep back in. The point is that it is instant and never shows
Steam's "closing game" dialog.

Kill order is children-first — `steamwebhelper`, `GameOverlayUI`, `steamerrorreporter[64]`,
`steamservice`, `steam` — and Restart polls for real process exit (50 ms interval, 5 s cap) before
relaunching. Automatic config backup before risky actions defaults to **on** because of this.

### Design system

- **Type scale collapsed from 14 sizes to 7**, whole pixels only.
- **Button dimensions unified.** One base style owns height, padding and font; skins differ by colour
  alone. `HeroButtonStyle` (40 px) is now only valid for a button alone in its container — mixing it
  with standard 34 px buttons is what made "Restart Steam" sit visibly off-centre next to Start, Stop
  and Open Library.
- **Focus rings are now visible.** `BorderFocusColor` had been identical to `AccentColor`, so the
  focus ring was invisible against an accent-coloured control.
- **Motion across the app** — hover, press, selection, page transitions, indeterminate progress.
  All animation targets `Opacity` on dedicated overlay layers or named transforms, because palette
  brushes are frozen and frozen Freezables cannot be animated.
- **Chips redesigned.** The old "CAUTION" chip rendered as a low-resolution oval; it is now a proper
  small-radius chip with five semantic variants.
- Selection, hover and focus paint on **separate layers** — previously two triggers wrote the same
  property and the later one silently won, so a selected nav item lost its highlight on hover.

### Games Library

- Filters: **library folder, drive, install status, played activity, size band**, plus search.
- Sort by size, name or last played. Live filtered count and total size.
- CSV export covers the filtered rows, not the whole library.
- Fixed: installed games were labelled "Incomplete". `BytesToDownload` is non-zero on installed
  titles — it holds the last download's size, not remaining work.

### Other

- Activity log panel is resizable and fully hideable.
- Setup window: Win11 rounded corners via `DwmSetWindowAttribute`, working scroll, Enter/Esc handling.
- Single-instance mutex is scoped by a hash of the data directory, so a portable copy and an
  installed copy no longer block each other.
- Light-mode palette given a real elevation ramp — 2.0.0 used `#F5F7FA` against `#FFFFFF`, which was
  indistinguishable.

### Fixed after release

**A `Binding` inside a `Storyboard` crashed every `ProgressBar` in the app**, which broke the setup
wizard entirely:

```xml
To="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"
```

A binding anywhere inside a storyboard makes the timeline non-freezable, and WPF freezes storyboards
when sealing a `ControlTemplate` — so the control threw on construction. Replaced with a literal
travel distance; the host clips. A structural guard test now fails if any storyboard contains a
binding, verified by reinstating the fault.

---

## 2.0.0 — 5 August 2026 (`v2.0.0`, commit `c574005`)

Full rewrite of the UI and service layer.

### Light mode actually works

The headline bug of 1.1.0. `Controls.xaml` merged the dark palette as a nested dictionary, and
**WPF merged dictionaries resolve in reverse — last merged wins** — so the theme service's swap at
index 0 was a no-op. Theme dictionaries are now flat: only `App.xaml` may merge a palette, and the
theme service locates it by `Source` URI. A guard test enforces this.

### New shell and UI

- Custom title bar via `WindowChrome`, navigation rail, seven pages.
- Steam-styled dark and light palettes built on shared design tokens.
- Dashboard with live stats, drive usage and quick actions.

### Service layer rewritten

25 catalogued correctness bugs fixed, including a handle leak, a lazy-enumeration `catch` that could
never fire, silent-success logging, and Full Repair killing its own verification step. New VDF
parser and writer supporting surgical byte-range splicing so Steam config files are edited rather
than regenerated.

### New features

Disk reclamation suite, config backup and restore, account switcher, per-game launch options,
global hotkey, tray icon, single-file self-contained installer and portable edition.

### Packaging

One publish produces one binary serving four roles. 1.1.0 embedded a complete copy of the app inside
a second self-contained app, shipping the .NET runtime twice for a 143 MB installer; this roughly
halves that.

---

## 1.1.0 (`v1.1.0`, commit `b53b2bb`)

Original release. Steam process control, games library listing, cache cleaning, config backup.

Known issues, all addressed in 2.0.0: light mode had no effect, various service-layer correctness
bugs, and the installer shipped the .NET runtime twice.
