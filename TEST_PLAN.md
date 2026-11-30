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

## Resilience (Phase 3)
| ID | Scenario | Expected |
|---|---|---|
| R-1 | Rename an episode file, then rescan | The reference resolves to the new ID through provider IDs, and BoxSet membership is restored (I3, I5) |
| R-2 | Delete an episode | It is reported as missing and hidden from views. The reference is kept, and it is restored if the file returns. |
| R-3 | Replace a series folder with re-encoded files | The resolver re-resolves through series provider IDs and `SxxEyy` |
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
