# Phase 9.2.1 report: browsing layouts and visual polish (target 0.6.1.0)

Branch `phase-9.2.1-browsing-layouts` (from master `1811117`). Development build only: **not merged, no version bump, no artifact, not pushed, production untouched.** Production runs 0.6.0.0, accepted by the user.
Tags: [SRC] source, [RUN] observed at runtime in the isolated instance.

## 1. What changed
| Area | Change |
|---|---|
| By series | Now has the inline episode browser: a **series selector**, then the **season controls of that series only**, then the episodes; the series cards stay below. One extra Sections request (flat presentation) feeds it. Same `createEpisodeBrowser` as Seasons (`mode: 'grouped'`), no second renderer. Overlapping season numbers, year-numbered and unnumbered seasons are told apart by the existing entry key (`<node>:<season>`); films, specials and groups are entries of the series selector; movie-only franchises show their shelves (no browser). Episode cards name their series when the franchise has several. |
| Layouts | `List` / `Grid` control (two Material icon buttons `view_list`, `grid_view`, `aria-label` "List layout" / "Grid layout", `aria-pressed`, filled when selected) on the inline browsers (Seasons, By series) and on Timeline and Chronological. Applied at once with **no request**: the same items are re-arranged (inline: card row <-> vertical list; timelines: row list <-> wrapping grid). Timelines keep their continuous sequence and every page already loaded; the entry at the top stays at the top. Defaults keep 0.6.0.0's look: Seasons and By series Grid, Timeline and Chronological List. |
| Saved choices | Optional `Layouts` and `Entries` maps (key = viewing mode) in the existing per-user, per-franchise preference. **Entries** is the inline browser's shown season or series entry per mode, so a new session reopens where the user last was (a remembered entry wins over Next Up on a fresh visit; the "Next up" button still jumps; a stale key is ignored). Saved only on a user action. Reset saved view clears them with the order and mode. |
| Play control | One look everywhere (list rows, grid cards, inline cards): a 44 x 44 px target holding a 32 px chip in the theme's own colours (`--fo-bg` 84 % mixed, `--fo-fg` outline and icon; hover, pressed and keyboard-focus states) and a centred 22 px `play_arrow`. On cards it sits at the **bottom-right** of the artwork, clear of the watched mark and count (top-right), the kind tag (top-left) and the progress bar; always visible (no hover needed). The black circle is gone. Behaviour (queues, resume, Next Up, ids) is untouched. |
| Timeline grid | `timelineCard`: artwork (lazy), `S:E · title`, series and date, kind tag (Movie, Special, OVA...), watched mark, progress, Play. List rows now also show a kind pill for non-episodes. Timeline artwork loads lazily (one observer, disposed with the page). |

## 2. Preference storage, concurrency and compatibility
- `ViewingPreference` gained `Layouts` and `Entries` (`Dictionary<string,string>?`, JSON-ignored while null). **Schema version stays 1**, no migration. A file without them is byte-for-byte what 0.6.0.0 writes [RUN: file contains neither key until one is chosen].
- Same revision protocol: PUT needs `ifRev` (428), stale writes get 409 with the authoritative state (now including the maps), a reset leaves a tombstone, an unchanged write keeps the revision. Layout and entry changes merge into the page's single write queue (newest value per mode wins, one write in flight), so rapid switching sends at most a few writes and the last choice is what is saved [RUN: 9 clicks -> last value saved, no false conflict].
- Validation: mode must be one of the four, layout `list`/`grid`, entry 1-80 printable characters. Refused writes change nothing.
- Preferences stay outside franchise documents: a layout write does not change the document, its revision or ETag [RUN: hash and ETag equal].
- Isolation per user and per franchise [RUN, xUnit]. Restricted users keep the existing 404 for franchises they cannot see.
- Persistence across restart [RUN: server restart, same state and revision; a delayed older write still gets 409].
- **0.6.0.0 files load unchanged** [RUN: a file stripped of the new fields loads, a layout is then added on top].

### Upgrade and rollback
- Upgrade 0.6.0.0 -> 0.6.1.0 needs nothing from the data: no schema change, no new files. (Release procedures, pins and the rehearsal are for the release phase; not done here by instruction.)
- Rollback to 0.6.0.0: **the old plugin reads the file and ignores the new fields; it offers none of them** [RUN with the real 0.6.0.0 artifact, mounted as a copy]. **When 0.6.0.0 next saves anything for that user, it rewrites that user's whole preference file from its own record and the layout and entry fields of ALL that user's franchises are discarded** [RUN: raw file has no `layouts` or `entries` afterwards]. Order, mode and revisions survive. When 0.6.1.0 is installed again those choices must be made again. Nothing else is affected. 0.5.0.0 ignores the whole folder, as before.

## 3. Tests (risk-based; unrelated full suites and rehearsals not repeated)
| Suite | Result |
|---|---|
| `./build.sh` (xUnit) | **376 pass**, incl. `Phase921Tests` (14 cases: per-mode/user/franchise merge, entries, stale revision, unchanged write, reset and tombstone, invalid input, 0.6.0.0 file in and out, restart, isolation) |
| `node --test tests/web` | **88 pass** (3 new in `prefs.test.mjs`: map merge into one write, conflict adopts maps, only-layout state counts as saved) |
| `phase921_api.py` (isolated, real server, real 0.6.0.0 artifact) | **38/38** |
| `phase921.mjs` (Firefox, real input) | **90/90**: By series (series selector, overlapping seasons, origin series, Play queue), List/Grid in Seasons, By series, Timeline, Chronological (same ids, same order, 0 requests), saved per mode and across fresh loads, entry restore, Next up from a remembered season, rapid switching, Reset, movie-only, year-numbered, Pokémon bounded drawing (first page, Load more, switch keeps loaded), Play control geometry (44 x 44, icon centred within 1 px, centred on thumbnail, no black circle, label), no overlap of watched mark/tag and Play, tablet 820 and phone 390 **fresh loads** in 7 mode/layout pairs each (no horizontal overflow, touch targets >= 44), no plugin page errors |
| `light921.mjs` (real light and dark themes) | **25/25**: contrast of Play icon on its chip, unselected and selected layout buttons, selects and titles; chip distinguishable; no overflow on phone |
| `phase93.mjs` (9.3 playback and inline browser) | **85 pass, ALL PASSED** (it needed two edits that are test order changes, not behaviour changes: it now resets saved preferences before each scenario, because 0.6.1.0 remembers the shown season and 0.6.0.0 already remembered the mode) |
| `phase92.mjs` (9.2 editor, drafts, saved views) | **96 pass, ALL PASSED** |

Defects found and fixed by these tests: mobile season select hidden by a more specific rule of mine; selected layout button contrast 2.9 (now a darker fill, >= 3 and also marked by `aria-pressed`); tablet-width touch targets (44 px up to 1024 px width and on coarse pointers); focus ring specificity under Jellyfin's `emby-button`.

## 4. Performance (`docs/phase9/perf-9.2.1.json`, median of 3, same data on each build)
| Page | 0.5.0.0 | 0.6.0.0 | 0.6.1.0 |
|---|---|---|---|
| Pokémon Seasons: ready / DOM / plugin requests | 551 ms / 1,116 / 6 | 535 / 1,116 / 7 | 535 / 1,124 / 7 |
| Pokémon Timeline: ready / DOM / plugin requests | 384 / 483 / 5 | 401 / 483 / 6 | 400 / 489 / 6 |
| Pokémon By series: ready / DOM / plugin requests | n/a | 384 / 359 / 6 | **545 / 948 / 8** |
| Alpha Beta Seasons | 186 / 162 / 6 | 185 / 162 / 7 | 184 / 169 / 7 |
| Layout switch (Pokémon timeline, 50 drawn) | n/a | n/a | **9 ms median, 14 ms max, 0 requests** |
| Leak check (4 visits, layout switched each time): body elements | | | 1,393 x 4 (flat) |
No regression on Seasons and Timeline. **By series costs more by design** (the inline browser, one more Sections request, the first season's cards): about +160 ms and +590 DOM nodes on Pokémon. Pokémon's 1,297 entries are never all rendered: Timeline draws 50 per page in both layouts (Load more extends the loaded list; a switch redraws what is already loaded). Browser memory could not be measured (Firefox exposes no heap API); the DOM count and observer disposal are the leak evidence.

## 5. Visual evidence
`docs/phase9/screenshots-9.2.1/` (38 images, README): every mode in List and Grid, dark and light, Pokémon, movie-only, year-numbered, tablet, phone (fresh load), and the Play button before (0.6.0.0) and after.

## 6. Focused review (before 0.6.1.0) and remediation
No Critical or High findings. Fixed: **M1** (new) switching layout scrolled the first entry to the top of the page, taking the controls out of view; now the first visible entry keeps its screen position, so switching at the top moves nothing [RUN]. **M2** (new, a consequence of saving the shown season) a layout choice in one tab was refused with a "changed elsewhere" message after another tab only remembered a season; a refused write of per-mode maps only is now retried once when the server's values for exactly those modes are unchanged, otherwise reported as before (D-041 guarantee kept; 4 unit tests). **L1** layout switch during a season load showed "Nothing in this entry" (or threw after a failed load). **L2** a timeline's observers stayed connected when re-rendering into another mode. **L3** timeline and grid Play buttons are now named after their entry ("Play S1:E3 · Title"). **L4** Up/Down keys move between rows in the inline List layout. Details: `RELEASE_0.6.1.md`.

## 7. Remaining limitations
- In the inline browsers **Grid is the existing card row** (sideways scrolling, arrows) and List is a vertical list; the **wrapping grid exists in the timelines**. A wrapped inline grid would need height-based position restore and was left for 9.4.
- Movie-only franchises (and ones whose only entries are films or groups) have no inline browser, so no layout control appears in Seasons and By series; their cards use the existing shelves.
- A remembered entry is kept per mode, not per viewing order; a key that no longer exists is ignored (Next Up decides).
- Keyboard focus rings were verified from the stylesheet (rule exists, matches the control, specificity above Jellyfin's button rules) and Tab order was observed; headless Firefox does not report `:focus-visible` for synthetic key events, so the visual ring was not photographed [HYP for the exact look].
- Not verified on a real touch device or in the Jellyfin mobile app (the 0.6.0.0 icon problem report is unchanged and not reproduced here); layout was tested at 390 and 820 px with a fresh load, which cannot emulate pointer type.
- `TypeError: w.find is not a function` (React Router, from Jellyfin Web) appears in the console after a **full reload** of a franchise page; it also appears on 0.6.0.0 [RUN], the page renders normally. One earlier 0.6.0.0 run of `phase92.mjs` reported no such error (cause not determined).
- Timeline virtualization, the artwork blob cache and episode-count caching remain Phase 9.4.
