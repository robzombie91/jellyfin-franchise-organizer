# Phase 9.3 review remediation (from commit 6979059)

Status: **implemented on `phase-9.3-franchise-page`, waiting at the remediation acceptance gate** (2026-12-05). No merge, version bump, artifact, push or deploy. No schema change, no media or metadata writes, no direct playback-record writes (tests only mark synthetic items watched through the public API on the isolated instance).

Backend changes are additive only: `SectionDto.EpisodeCount`, `TimelineEntryDto.SectionNodeId` and `SectionIndex`. Old clients ignore them.

## Finding by finding

| ID | Resolution | Evidence |
|---|---|---|
| H1 hidden episodes | `ViewBrowser.Curated()` uses the engine path when a season is anchored **or** has a hidden entry override; visibility is filtered before paging; group entries are also filtered. Cards, queues, the Timeline and counts agree. | xUnit `Phase93RemediationTests` (3 of them fail on the pre-fix logic, verified by reverting; pass now); `phase93c.mjs` Trim Franchise (1x4 hidden in an anchored season, 2x2 in an unanchored one, queue contains neither) [RUN] |
| M1 refresh on return | `visibilitychange` forces a fresh Next Up; `episodes.refresh(next)` re-reads the visible season's watched marks and progress without touching selection or scroll. | `phase93c.mjs` M1 (hero moves, card marks, 50 % progress, scrollLeft kept) [RUN] |
| M2 vertical scroll | Position is applied after the first cards render (`onReady`), not before the page grows. Found while testing: restoring early landed at 668 instead of 520. | `phase93c.mjs` (phone width, 520 -> 520; fresh visit starts at 0) [RUN] |
| M3 touch overlap | Play button moved to the bottom-right of the image (cqw based); the watched badge stays top-right. | `phase93c.mjs` with Firefox `ui.primaryPointerCapabilities`: `(hover: none)` and `(pointer: coarse)` true, no overlap, button visible and 44 px [RUN]; screenshot 93r-03 |
| M4 anchored Next Up | `SectionNodeId` (host node id) is the primary key for choosing the section; falls back to season only for plain seasons. Selects the host, centres and marks the card; the hero chip returns to it. Works for a group entry and for repeated season numbers (Alpha/Beta). | xUnit + `phase93c.mjs` (anchored film, group entry, Beta season 2) [RUN] |
| L1 600 ceiling | Removed. The client reads `SectionIndex` and loads only the bounded pages that reach the card (<= 200 each). | `phase93c.mjs` 720-episode season, Next Up 651: 4 requests, no repeats, 700 cards loaded, all 720 reachable [RUN] |
| L2 restricted paging | Permission filtering happens before pagination and total in curated sections. | xUnit; `phase93c.mjs` as user `limited` (BlockedTags), pages of 1, 2, 3, 50, no dups or skips [RUN] |
| L4 fresh vs Back | Navigation API `navigationType`: `traverse` restores, anything else is a fresh visit (selected season, scroll top). | `phase93c.mjs` hash write, link click, Back [RUN] |
| L5 deep playback | The queue is built from the clicked card forward (<= 300), loading more pages when needed; original ids, season order. | `phase93c.mjs` from cards 100, 601, 701: 300, 120, 20 ids [RUN] |
| L6 undefined id | Failure shows a toast "Could not start playback" and keeps the page; retry works. | `phase93c.mjs` with the Timeline request failing [RUN] |
| L7 counts | `EpisodeCount` from the server; hero totals use it. | `phase93c.mjs` (Alpha Beta 17, Trim 9, limited user 7); `phase93.mjs` replaces the old largest-season test [RUN] |
| L8 semantics/targets | tab/tabpanel/aria-controls/aria-labelledby, list contains only list items (notices outside), 44 px targets on coarse pointers. | `phase93c.mjs` [RUN] |
| Visual: mobile hero | Backdrop fades into the page when falling back to source artwork. | 93r-04, 93r-05 |
| Visual: scroll controls | Moved beside the season selector, covering no card; hidden on touch. | `phase93c.mjs` rect test; 93r-02 |
| Visual: light theme at phone width, from a fresh load | New block in `light93.mjs`: no overflow outside the row, contrast >= 4.5 for key text. | `light93.mjs` ALL PASSED; 93r-05 |
| **N1 (new, found here)** | Groups had been dropped from the default flat page in 9.3. Now shown as entries in the browser selector and a Groups shelf. | `phase93c.mjs` |
| **Hero "Watch again" (found here)** | `Timeline/Next` returns 204 when all is watched; the client parsed it as JSON and left the hero empty. Now read as text. | `phase93c.mjs` L6 setup |
| L3 artwork blob cache | **Deferred to Phase 9.4** by decision; see Remaining limitations. | ROADMAP |

## Test runs on the final build
xUnit 328/328; `node --test tests/web` 28/28; `phase93b.mjs`, `phase93.mjs`, `phase93c.mjs`, `light93.mjs` ALL PASSED (isolated Docker instance). Unrelated artwork/admin/rehearsal suites were not repeated.

## Performance (Pokémon, 1,297 entries, isolated)
Page ready 1,027 ms in `phase93.mjs` this run (0.4.x baseline 528 ms; the 9.3 run before remediation: ~520 ms), 59 requests. Server medians: Sections flat 308 ms (the engine now runs to produce `EpisodeCount`), grouped 163 ms, Timeline/Next 186 ms. [RUN] The ready time is a single noisy sample, not a pinned regression; the flat Sections cost is the likely contributor and a candidate for caching in 9.4.

## Remaining limitations
- **L3 (deferred to 9.4):** artwork blob URLs are cached per page for its lifetime rather than evicted; memory grows with long browsing sessions on image-heavy franchises.
- Flat Sections now costs more on very large franchises (see above).
- Touch emulation uses a Firefox pointer pref; real devices/the mobile app were not exercised. Real playback is stubbed (the play command is captured to check original ids).
- By-series mode still has no inline browser (by design).

Screenshots: `docs/phase9/screenshots-9.3-remediation/`.
