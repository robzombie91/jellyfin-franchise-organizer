# Test Plan

**Environment.** All tests run against the isolated Docker instance unless a test says otherwise.

- Instance: `jellyfin/jellyfin:12.4` on an internal network, with media mounted read-only.
- Harness: `research/phase0/` (`harness.sh`, `docker-compose.yml`, `gen_media.sh`, `jf.py`, `smoke.py`, `browser.mjs`, `ft-probe/`; Phase 0 probes `tests.py`, `scale.py`).
- Build and unit tests: `./build.sh`.
- Production is used only after GATE 2 and only for read and verify steps.

## Phase 1 skeleton (run 2026-11-30, all passed)
```
./build.sh
cd research/phase0
./harness.sh reset && ./harness.sh media --no-wwe --mirror <series dir> --mirror <series dir>
./harness.sh noft && ./harness.sh up && export JF=http://$(./harness.sh ip):8096
python -I jf.py setup && python -I jf.py libs
python -B smoke.py api && python -B smoke.py web stock
./harness.sh ft && ./harness.sh restart          # FO_PROBE_MODE=inject|throw|null|empty
export JF=http://$(./harness.sh ip):8096 && python -B smoke.py web injected
node browser.mjs $JF <boxset id> <output dir>
```
- Wait for `/health` after a restart before running `smoke.py`.
- `FO_PROBE_MODE=empty` is a negative control: `web stock` is expected to **fail** (W8).
- `browser.mjs` needs an existing collection with at least four items.

| Check | Result |
|---|---|
| Unit tests (authorization attributes, Health, manifest consistency) | 10 passed |
| SG-3, skeleton part: Health returns 401 without a valid token, 200 for admin and non-admin | Passed. Write authorization and library filtering do not exist yet (Phase 2). |
| SG-6, skeleton part: File Transformation absent, corrupted, throwing, returning null | Passed with the probe plugin. Must be repeated for the real callback in Phase 6. |

## Phase 5 results (2026-12-01)
| Suite | Result |
|---|---|
| `./build.sh` | 175 unit tests passed |
| `research/phase0/run_phase5.sh <Kai dir> <Super dir>` | 59 checks passed, 0 failed |
| Phase 4 and Phase 2 runtime suites, regression | 50 and 65 passed |

Covered at runtime: manual and chronological timelines of Dragon Ball (290 episodes) with movies dated between Kai episodes; an anchored movie between two episodes with page boundaries at, before and after it; date corrections and hidden episodes; identical dates (twin series), missing dates (inherited and undated), equal positions including `0.1 + 0.2` against `0.3`; 3,120 entries paged in sizes 200, 50, 7 and 1 with no gap or repeat; parallel requests; a series with 251 seasons including an unnumbered one; a user without the Movies library and a blocked-tag episode; restart; a renamed series (candidate, approval, anchors and date corrections preserved, watch state followed); unchanged media.

Measured on the test instance (S-1, target under 300 ms): timeline of 3,120 entries, first page cold 102 ms, warm pages median 30 ms, p95 39 ms, max 42 ms; next-entry 27 ms.

| ID | Result |
|---|---|
| S-1, S-2 | Passed |
| Phase 4 follow-ups (season limit, unnumbered seasons, ordering determinism and position precision) | Passed |

## Phase 4 results (2026-12-01)
| Suite | Result |
|---|---|
| `./build.sh` | 148 unit tests passed |
| `research/phase0/run_phase4.sh <Kai dir> <Super dir>` | 50 checks passed (51 as run; one was a placeholder, since removed), 0 failed |
| Phase 2 and Phase 3 suites, regression | 65 and 105 passed |

Covered: both series as flat season entries in Jellyfin's own order, grouped listing, paging, position, name, number and hidden overrides without changing Jellyfin's data, a movie, a special episode, an OVA, a group and a single season of another series, collection membership (series and movies only), reorder and move, copying and deleting views, 400 and 428 and 412 handling, parallel edits, anonymous and non-admin refusal, a user without the Movies library, persistence across restart, a renamed series and a renamed movie (candidates, approval keeps the nodes and overrides, the original recovers by itself), unchanged watch state, and migration of a version 1 file written by the installed build.

| ID | Result |
|---|---|
| F-0, F-1, F-2, F-3 | Passed |
| F-4 | Passed with approval (D-028): overrides survive approval of a renamed series |

## N-1 results (run 2026-11-30, final build)
| Suite | Result |
|---|---|
| `./build.sh` | 132 unit tests passed |
| `phase3.py`, `phase2.py` | 105 and 65 passed |
| `admin_page.mjs`, Phase 1 checks | 10 and 18 passed |
| `run_first_collection.sh` | 106 passed, 0 failed |

`run_all.sh` exits 0. `kill:library` kills the server as the Collections library definition appears and retries with small offsets until the interrupted state occurs.

| ID | Phase | Acceptance criterion | Result |
|---|---|---|---|
| FC-2 | 3 | After a kill during first-collection creation, the status is InSync only if the collection is listed | Passed |
| FC-3 | 3 | A hidden collection is reported as Library scan required with dashboard instructions; ownership, membership and configuration are unchanged; no scan is started; no duplicate is made; the status clears after a scan | Passed for both variants (the second in a separate trial set on the same build) |
| FC-4 | 3 | A server with an existing Collections library never shows the diagnostic | Passed |

The results below are the earlier state, before the N-1 correction.

## Review remediation results (run 2026-11-30)
| Suite | Result |
|---|---|
| `./build.sh` | 127 unit tests passed |
| `phase3.py`, `phase2.py` | 105 and 65 passed |
| `admin_page.mjs`, Phase 1 checks | 10 and 18 passed |
| `run_first_collection.sh` (7 fresh instances) | 50 passed, **1 failed** (N-1, `kill:0.15`) |

`run_all.sh` now includes the first-collection scenarios and exits 1 while N-1 is open.

| ID | Phase | Acceptance criterion | Result |
|---|---|---|---|
| FC-1 | 3 | The plugin creates a server's first collection by API, at startup, after a scan and during the initial scan: one owned collection, right members, persists | Passed |
| FC-2 | 3 | A kill during that creation converges without manual action | **Failed** at one of three delays (N-1) |
| M-2 | 3 | A storage check that never returns does not block sync, edit, delete or cleanup | Unit tests only |

## Phase 3 results (run 2026-11-30)
```
./build.sh                                                            # 111 unit tests passed
research/phase0/run_all.sh <DBZ Kai dir> <DBZ Super dir> <shots dir>  # every runtime suite, resets the instance
research/phase0/run_phase3.sh                                         # Phase 3 only; synthetic media, about 10 minutes
```
| Suite | Result |
|---|---|
| `phase3.py`: reconciliation, recovery, substitution, access, backup, cleanup | 105 passed |
| `phase2.py` regression | 65 passed |
| `admin_page.mjs` (headless Firefox) | 10 passed |
| Phase 1 checks (`smoke.py`, `browser.mjs`) | 18 passed, probe loaded |

| ID | Result |
|---|---|
| R-1 | Passed for what exists: a renamed episode is listed under its new ID with watched state, and the series collection is unaffected. Stored **episode** references do not exist yet (Phase 4). |
| R-2 | Passed (episode and series) |
| R-3 | Passed: replaced files are listed under the same series |
| R-4, R-5, R-6 | Passed |
| SG-3 (library, parental rating, blocked tags, maintenance routes), SG-4, SG-7, SG-9 | Passed |

Limits of these results are listed in `REVIEW_OPUS.md`.

## Phase 2 results (run 2026-11-30)
```
./build.sh                                                     # 69 unit tests passed
research/phase0/run_phase2.sh <DBZ Kai dir> <DBZ Super dir>    # 64 runtime checks passed, 0 failed
```
`run_phase2.sh` resets the test instance and rebuilds the synthetic media. Passed at runtime: PoC-1…PoC-8, SG-1…SG-5, SG-8, S-2 (paging bounds), and the D-013 marker checks. F-0 is covered by unit tests only.

Not covered at runtime: parental-rating limits (library access and blocked tags are covered), a silently failing collection write (unit test only), and any non-API client.

## Proof of concept (Phase 2): two series under one franchise
| ID | Acceptance criterion |
|---|---|
| PoC-1 | A franchise containing series A and series B is created through the API and persisted to JSON. It survives a server restart. |
| PoC-2 | Browsing the franchise lists both series' seasons and episodes, discovered dynamically. Adding an episode file and rescanning makes it appear with no config change. |
| PoC-3 | Titles, overviews, dates and images come from Jellyfin items. The plugin stores no copies of metadata. |
| PoC-4 | Play actions use the original item IDs. Played, resume position and Next Up stay identical to playing the item from its library. |
| PoC-5 | The projected BoxSet appears in Collections and contains exactly the two series. |
| PoC-6 | A checksum and listing of the media directory and NFOs is identical before and after all operations. |
| PoC-7 | After removing the plugin and restarting, the library is functional, no unknown-type warnings appear (I7), and the only leftovers are the plugin JSON and the BoxSet, which an explicit cleanup action can remove. |
| PoC-8 | A corrupt franchise JSON is detected, logged, quarantined and restored from backup. Other franchises keep loading. |

## Flattened franchise seasons
| ID | Phase | Acceptance criterion |
|---|---|---|
| F-0 | 2 | A view with flat presentation and section overrides survives save, reload and franchise edits unchanged; overrides of a removed source are dropped with it |
| F-1 | 4 | A flat listing shows every season of every source directly under the franchise, paged, including newly discovered seasons. Grouped listing shows series then seasons |
| F-2 | 4 | Virtual name, number, position and hidden flag apply per section. Jellyfin metadata and NFOs are unchanged |
| F-3 | 4 | A movie, specials section or category can be positioned between season sections |
| F-4 | 4 | Overrides still apply after a renamed series folder is approved as the replacement (D-028) |
| F-5 | 6 | The web browser offers both presentations without an extra series layer in flat mode |

## Resilience (Phase 3)
| ID | Scenario | Expected |
|---|---|---|
| R-1 | Rename an episode file, then rescan | The episode is listed under its new ID with watched state; the series collection is unaffected. Stored episode references arrive in Phase 4. A renamed **series** folder follows SG-9 |
| R-2 | Delete an episode | It is reported as missing and hidden from views. The reference is kept, and it is restored if the file returns. |
| R-3 | Replace the files in a series folder with re-encoded ones | The series stays resolved at its path and the new files are listed by season and episode. At a different path, SG-9 applies |
| R-4 | Metadata refresh with "replace all" | No change to franchise data |
| R-5 | Concurrent API edits | The first write succeeds. An edit based on the old version is rejected (412), and the file is never corrupted (D-014) |
| R-6 | Export, wipe and import | The franchise is restored identically |

## Safeguards (D-010…D-017)
| ID | Phase | Acceptance criterion |
|---|---|---|
| SG-1 | 2 | A cached ID that points to a missing item, a wrong type, or different identity at the same path is rejected, and the ladder continues or reports unresolved |
| SG-2 | 2 | Two candidates sharing a provider ID, or provider IDs that disagree, give **Ambiguous**. Nothing is selected, and the candidates are reported |
| SG-3 | 1+ | Every endpoint rejects anonymous calls (401). Writes reject non-admins (403). A user without access to a library sees none of its titles, IDs or counts. A reflection test fails if a controller lacks `[Authorize]` |
| SG-4 | 2, 3 | A BoxSet with a missing or mismatched marker or `collectionId`, including a same-named user BoxSet, is never changed or deleted, by sync or by cleanup |
| SG-5 | 2 | Update or delete without `If-Match` returns 428, and with a stale value 412. Parallel writers produce exactly one success |
| SG-6 | 1, 6 | With File Transformation absent, or with a callback that throws or returns null, `/web/` serves the stock client and the server API still answers |
| SG-7 | 3 | R-1…R-6 pass before routine production use is recommended |
| SG-9 | 3 | A provider-ID match at a different path (copy, rename, relocation) is reported as a replacement candidate: not browsed, not projected, reference unchanged, across runs and restarts. The original recovers automatically. Only a version-checked approval re-points it (D-028) |
| SG-8 | 2, 4 | A franchise with several views and groups owns exactly one BoxSet |

## Performance (Phase 8, baseline in `research/phase0/scale.out`)
| ID | Criterion |
|---|---|
| S-1 | A timeline page of 50 items over ≥3k episodes renders in under 300 ms server time on the test instance |
| S-2 | No endpoint returns unbounded lists. Every list takes `startIndex`/`limit`. |
| S-3 | Projected BoxSets never contain episodes from `dateWindow()` rules |

## Regression for each Jellyfin upgrade (Phase 9)
1. Run the same harness on the new image tag.
2. Rerun PoC-1…7 and R-1.
3. Confirm the File Transformation injection still loads, or degrades cleanly.
4. Diff the plugin API's OpenAPI document.

## Phase 4–5 remediation results (2026-12-01, gate P5-G)
| Suite | Result |
|---|---|
| `./build.sh` | 204 unit tests passed (175 before: 29 more, and 7 existing tests amended for the corrected semantics) |
| `research/phase0/run_phase5r.sh` | 31 checks passed, 0 failed (new, synthetic media) |
| `research/phase0/run_phase3.sh` (reconciliation, schema persistence) | 105 passed, 0 failed |
| `research/phase0/run_phase4.sh <Kai dir> <Super dir>` (regression) | 50 passed after 4 expectations were updated to D-034 (first run: 46 passed, 4 failed, all intended changes: season position default, schema stays 1 or 2) |
| `research/phase0/run_phase5.sh <Kai dir> <Super dir>` (regression) | 59 passed, 0 failed |

Covered by the new runtime suite: seasons numbered by year; a multi-episode file; whole-series hide; anchors to a missing season and for a user without the series library; schema stability through collection recreation; refusal of unnumbered-season references and partial anchors; anchor-only series not in the collection; stale pages after an edit and after a policy change; no null entries after a policy change.


## Phase 6.1 results (2026-12-01, isolated instance, gate P61-G)
| Id | Check | Result |
|---|---|---|
| 61-1 | Franchise card in the Shows and Movies grids of each library holding a member; placed by name; once per franchise after 4 back/forward rounds; link is `#/franchise?id=` and carries no item id or native action; `viewer` (Shows only) and `moviegoer` (Movies only) get cards only where they see a member | PASS (`phase61.mjs`) |
| 61-2 | Card opens unified seasons of both series directly | PASS |
| 61-3 | Collection URL replaced by the franchise page; Back goes to the previous page, no loop; Back from the franchise returns to the list | PASS |
| 61-4 | `&fo=native` shows the native collection | PASS |
| 61-5 | Play queues original Episode/Movie ids | PASS (decoding itself is not testable headless, see HANDOFF) |
| 61-6 | "Show in library" off: card gone at once, originals stay (hiding without a card fails open) | PASS |
| 61-7 | Hiding on replaces Kai and Super by the card; off restores; defaults shown/not hidden | PASS |
| 61-8 | Dashboard creates (series search), switches, edits (editor inline), renames, deletes; also with File Transformation removed | PASS (`phase61_dashboard.mjs`, also `noft`) |
| 61-9 | No Edit control in the browsing experience; admin routes keep their 403 for non-admins (existing `phase6_nonadmin.sh`, controller tests) | PASS |
| 61-10 | Media, metadata, user data unchanged: no write path was added (`LibraryEntries` computing never writes, unit tested); `verify`/`jfu-media.py compare` run in the next rehearsal | unit-tested; rehearsal not rerun |
| 61-11 | File Transformation + Home Screen Sections: 3 cold starts, registration OK, index.html carries both scripts (`phase61_shutdown.sh`) | PASS |
| 61-12 | Stop 1-4 s after start, 6 times: no `ObjectDisposedException` or scheduled-task error; deterministic unit test `DisposingDuringARunRaisesNothing...` fails on the old code | PASS |
| tooling | `tools/production/test_jfu_api.py` replays pre-install and post-install (step 4) baselines through `verify` and `verify-upgrade`; fails against the old script, passes now. `rehearse_upgrade.sh` now re-takes the baseline after `create` (not rerun) | PASS |
Also: 224 unit tests; mobile (390 px) no overflow; light theme checked (screenshots `research/phase0/.data/shots/p61-*.png`, git-ignored). `phase6.mjs`, `phase6_editor.mjs` and `phase6_play.mjs` test the superseded collection button, Edit panel and `hiding.js` and are replaced by `phase61*.mjs` for those parts.
Known cosmetic: when the collection URL is replaced, Jellyfin's own details view logs one console error ("item or serverId cannot be null") because its hash changed under it. Library counts, A-Z jump and non-name sorts do not include the card (documented limits).

## Phase 6.1 refinements (0.3.1.0) results
| Check | Result |
|---|---|
| 227 unit tests (artwork fallback order, page info per user, custom description in settings only, shutdown race) | PASS |
| `phase61.mjs`: artwork with real images (collection image, first member with artwork, placeholder), library cards with their own artwork, custom description set/cleared/persisted and series metadata unchanged, first-series description when none, year range and season count, series named on every season card, Play queues original ids starting at the timeline's next-up entry with the stored resume position, timelines/paging/stale revision (retained from Phase 6), hiding changes nothing on the server, restricted users | PASS |
| Collection URL: the franchise page shows over it without rewriting history; the earlier console error is gone. The one remaining console error ("item or serverId cannot be null") comes from Jellyfin's own native collection page opened with `&fo=native` and is not caused by the plugin | documented |
| `phase61_dashboard.mjs` (also without File Transformation): create, switches, description persistence (settings.json only), editor inline, editor conflict keeps typed text, rename, delete | PASS |
| `tools/production/test_jfu_api.py` | PASS |
| `rehearse_031.sh` 0.3.0.0 -> 0.3.1.0 upgrade and rollbacks | 288 PASS, see `PRODUCTION_UPGRADE.md` |
Superseded Phase 6 browser checks for the collection button, Edit panel and `hiding.js` are not recreated; their behavioural coverage (timelines, anchors, paging, stale revision, restricted users, editor conflict) is in the phase61 suites.
