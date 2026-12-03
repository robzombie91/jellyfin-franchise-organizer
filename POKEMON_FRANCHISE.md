# Pokémon franchise: proposed configuration and isolated validation (Phase 7.4)

Status: **validated in the isolated instance only. The production franchise has NOT been created** (approval gate).
Evidence tags: [RUN] = measured in the isolated Docker instance (synthetic fixtures built from a read-only snapshot of the real library: real names, dates, TMDb ids and S/E numbering; tiny clips; generated flat-colour posters).

## 1. Proposed structure
One franchise "Pokémon" (one BoxSet, 38 top-level members: 5 series + 33 movies/specials; 1,300 timeline entries = 1,225 main + 42 miniseries + 33 films). Season 0 of the main series (12 numbered + 4 unnumbered unresolved files) is hidden by a section override in both views, so it stays out of the timeline. Original-item hiding stays OFF.

| Member | Source (TMDb) | Continuity |
|---|---|---|
| Pokémon, Seasons 1-25 (original names/numbers kept) | 60572 | original animated continuity |
| Pokémon Chronicles (16) | 13230 | original continuity, supplementary |
| Pokémon Origins (4) | 61295 | alternate continuity (game-based) |
| Pokémon Generations (18) | 67882 | supplementary |
| Pokémon Concierge (4) | 221301 | standalone production |
| 28 original-continuity films, shorts and specials (see `pokemon_franchise.py`) | per `MOVIES` | original |
| I Choose You!, The Power of Us, Mewtwo Strikes Back Evolution, Secrets of the Jungle | 436931, 494407, 571891, 662708 | alternate continuity |
| Detective Pikachu | 447404 | standalone |

**View 1, "Release order"** (Flat, Chronological): everything by release date; films land between the episodes aired around them (First Movie and Pikachu's Vacation between S1E54 and S1E55 [RUN]).
**View 2, "Ash's story (proposed order)"** (Flat, Manual, proposal only): main series, with the 28 original-continuity films anchored directly after the last episode aired before their release (e.g. First Movie after S1E54, Movie 2000 after S2E24, Volcanion after S19E33) [RUN]; then Chronicles; group "Alternate continuity films" (4); Origins, Generations, Concierge as separate series sections; group "Standalone productions" (Detective Pikachu). Origins, Concierge and Detective Pikachu are never placed inside Ash's chronology.
Built by `tools/pokemon/franchise/build_franchise.py` (dry run by default; `--apply` creates; refuses if the franchise already exists; finds items by TMDb id so it uses the real post-migration identities).

## 2. Validation results [RUN]
- `research/phase0/phase74.py`: 27/27 API checks pass (membership, both libraries, 1,300 unique original ids in all four view/order combinations, Season 0 absent, date-monotonic chronological order, anchors, season names Season 1..25, played/resume state on the original items, Next, PlaybackInfo via original id, restricted users: Anime-only 1,267 / Movies-only 33 entries, non-admin cannot read admin detail, hiding off, restart persistence of franchise/collection/order/watch state).
- `research/phase0/phase74.mjs` (headless Firefox): all checks pass: one franchise card in the Anime library (name order) and in the Movies library; 62 season cards; chronological timeline loads all 1,300 rows; movie row sits among season 1 episodes; movie card opens the native page of the original item; navigation to Home/libraries/Search/Watchlist URL/Dashboard leaves the franchise page; Play queues the original item first; editor opens with 38 rows; hiding ON shows only the franchise card in each library, OFF restores 5 originals (+33 movies); restricted users see only their library's entries. Screenshots: `research/phase0/screenshots74/` (untracked, 2.6 MB).
- Performance (ms, median of 5): Sections 164-168; timeline page 188-191 (limit 50), 313 (limit 200); Next 188; admin detail 55; full timeline 26 pages of 50 = 4.9 s, 7 pages of 200 = 1.3 s. Browser: open from card 520, first chronological render 520, "Load more" 25 presses to all 1,300 rows 8.8 s (10,780 DOM nodes), editor 507 (845 nodes, panel 2,321 px).

## 3. Limitations found (no refactoring done)
1. **Same-name card.** Franchise "Pokémon" next to the main series "Pokémon" in the library while hiding is off (two identical-looking cards; the franchise one is subtitled "Franchise"). Hiding or a different franchise name resolves it; decision for the reviewer.
2. **Non-main series sections are all called "Season 1"** in the flat Seasons mode (Chronicles, Origins, Generations, Concierge). By series mode and Timeline label them by series. Fix without code: a section override DisplayName per section (not applied yet).
3. **Series cannot be grouped** (groups hold item nodes only, no nesting), so "supplementary" is expressed by view order and section names, not by a group.
4. **Anchors are per item and computed from dates**; episode dates inside a season are not monotonic in the source, so anchors use season blocks. Future reorderings of main seasons need anchors recomputed (rerun the builder on a new franchise).
5. **1,300-row timeline needs 25 "Load more" presses** (50 per page) in the browser; scrolling alone did not trigger loading in headless Firefox (the IntersectionObserver did not fire; manual presses work). Worth a look only if it reproduces in a real browser.
6. Watchlist (KefinTweaks) cannot be reproduced in isolation by project rule; only the URL navigation (`home?pageTab=watchlist`) was tested. Playback itself cannot be decoded headless; verified that the original item is sent to the session.
7. One uncaught `ReferenceError: e is not defined` appears in the console during the Play step together with Jellyfin's headless HLS error; attributed to Jellyfin Web's player by timing, not confirmed.

## 4. Approval gate
To create in production, the user approves: (a) the structure above, (b) the franchise name (limitation 1), (c) the section DisplayName overrides (limitation 2). Then run `build_franchise.py` against production with `--apply` (needs the user's authorization, key file). No plugin release is needed (0.3.1.1).
