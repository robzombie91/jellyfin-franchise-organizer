# Phase 9.2 independent review and remediation

Review of branch `phase-9.2-visual-editor` through `04d1349` against the accepted 0.5.0.0 baseline (2026-12-05). The review was accepted by the user; release preparation is blocked until the findings below are remediated. Resolutions are recorded at the end of this file as they are done.

Review evidence: existing suites (xUnit 353, web 53, `phase92_api.py` 43/43, `phase92*.mjs`, `light92.mjs`); new probes: `phase93c.mjs` 58/58 on the 04d1349 build, a simulation of the client's `moveOps` against the server's `moveNode`; sources read: Jellyfin v12.4 `BackupService.cs` [SRC], `tools/production/jfu-server.sh` [SRC].

## Findings

| ID | Severity | Finding |
|---|---|---|
| H1 | High (new) | `moveOps` (`Web/draft.js`): the index counts only entries that stay, but the server applies each move to the current list, where selected entries not yet moved are still present. Order A B C D E, move A+B to after D: expected C D A B E, got C A D B E. Hits bulk "Move to…", bulk up/down and multi-entry drag. |
| M1 | Medium (new) | Removing a group removes its children too (`ViewEditor.RemoveNode`), but the confirmation counts only the selected rows and ignores anchor references when deciding which members leave the franchise. |
| M2 | Medium (new) | Preference `Seq` comes from each device's clock; a fast clock suppresses other devices' choices, and an unchanged-value write does not raise the stored `Seq`, so a late write can win across tabs or devices. |
| M3 | Medium | Report and D-040 call Jellyfin's native backup including `preferences/` an unverified hypothesis. Jellyfin 12.4 `BackupService.cs:407-456` [SRC] archives only top-level config xml/json, `config/users`, `config/ScheduledTasks`, root, and `data/{collections,playlists,ScheduledTasks,subtitles,trickplay,metadata}`: plugin configuration is not in it. The project's own `jfu-server.sh backup` tars the whole data folder and the pre-upgrade snapshot copies the plugin folder, so those do cover it. |
| M4 | Medium (release prerequisite) | `jfu-server.sh` has no 0.5.0.0 to 0.6.0.0 transition and no compatible-rollback entry; an unlisted rollback restores the snapshot and sets live edits aside. |
| L1 | Low | `busy` is one flag; Ctrl+S ignores it; undo, redo and Save are not serialised with in-flight validation. |
| L2 | Low | Oversized bodies without a declared length still answer 500. |
| L3 | Low | The "saved" banner stays beside "Unsaved: n changes". |
| L4 | Low | "Show more episodes" shows when everything is listed. |
| L5 | Low | Saving a date correction with "hide episode" unchecked un-hides an already hidden episode. |
| L6 | Low | Startup deletes preference files of users the lookup does not find; an incomplete lookup would delete everything. |
| L7 | Low (pre-existing, 9.3) | Date-only premiere dates shift a day early in timezones behind UTC on the franchise page. |

Visual items: re-capture screenshots 03 and 13 (episode counts), 05 (active selection and bulk bar); correct captions of 14 and 15 (dashboard under Jellyfin's light theme); capture the group-removal confirmation and group dissolution.

## Resolutions (remediation, 2026-12-05)

Evidence is [RUN] unless tagged. Suites after remediation: xUnit 362, `node --test tests/web` 85, `phase92_api.py` 58/58, `phase92.mjs` parts editor, orders, picker, prefs and the new `remediation` part (all passed), `phase92b.mjs` and `light92.mjs` (passed), `phase93c.mjs` (passed; preference and date-rendering code changed). Full regression suites and the upgrade rehearsal were not run, as instructed.

| ID | Resolution | Evidence |
|---|---|---|
| H1 | `moveOps` rewritten: indices are computed on a model of the target list as the server applies each move (first entry before the entry that should follow the block, each later entry right after the previous). | `tests/web/moves.test.mjs`: every subset at every position of a six-entry list (249 cases) against a model of the server's `moveNode`, the review's example (A B C D E, move A+B after D gives C D A B E), group targets; two of them **fail on the 04d1349 `moveOps`**. Browser: bulk Move down/up and a drag of two non-adjacent entries to the end give the exact sequence. |
| M1 | The confirmation counts the group's children, separates "leaves this order" from "leaves the franchise" (retention rule incl. anchor references, mirrored from `ViewEditor`/`WithoutUnusedSources`), names the leaving members and customisations, and offers "Dissolve group, keep entries" (row button, bulk button, dialog). Media are never touched. | `tests/web/removal.test.mjs`; xUnit parity tests against the server's retention; browser: counts, named members, dissolve keeps both films in order (screenshots 17, 18). |
| M2 | Server-counted revision per (user, franchise) entry; PUT `IfRev`, DELETE `?ifRev=` required (428); stale gives 409 plus authoritative state, nothing written; client adopts the state, drops pending changes, shows a message, never retries; per-franchise serial queue kept; reset leaves a tombstone; unchanged write keeps the revision; legacy `seq` files load as revision 0; preferences stay separate from franchise documents and ETags (D-041). | xUnit (clock independence, two devices ordered by arrival, unchanged write, reset and delayed write also across restart, tombstone eviction, legacy file, 409/428); `tests/web/prefs.test.mjs` (clock skew, two tabs, delayed response, pending dropped, reset conflict); `phase92_api.py` REV and RESTART checks; browser: a stale page is refused, keeps what the user sees, is told, and Reset/choose work afterwards. |
| M3 | Report, D-040/D-041 corrected: native backup does not contain plugin configuration [SRC]; the three backup kinds are distinguished. | `PHASE_9_2_REPORT.md`, `DECISIONS.md`. Restore of `preferences/` from the project's full backup is to be verified in the release rehearsal [HYP until then]. |
| M4 | Requirements recorded in `RELEASE_0.6.0_CHECKLIST.md` (0.5.0.0 to 0.6.0.0 to 0.5.0.0 to 0.6.0.0 rehearsal, compatible rollback entries). No hash, artifact or version bump was made. | Document only. |
| L1 | Every draft change, undo, redo, discard, save, rebase and drop runs through one queue; the editor's busy flag is a counter. | Three `draft.test.mjs` tests **fail on the 04d1349 `draft.js`**; browser: two Ctrl+S in a row produce exactly one revision. |
| L2 | `BodySizeGuardAttribute` is an async resource filter: a declared length is checked first; an undeclared (chunked) body is read up to the limit and refused with 413, otherwise handed on from memory. (A first attempt that caught the exception afterwards was not enough: Jellyfin's pipeline still answered 200 with an empty body.) | xUnit (declared, chunked, exactly the limit, intact hand-over); `phase92_api.py` chunked 3 MiB gives 413, chunked 200 KiB is processed. |
| L3 | "Saved"/"Loaded the latest version" banners are cleared when a new change makes the draft dirty. | Browser. |
| L4 | `[hidden]` is enforced for the "Show more episodes" control. | Browser (no control when all 4 episodes are listed). |
| L5 | `entryOverrideOp`: nothing is sent unless a date was typed or the hide box was clicked; an untouched hide keeps the existing value; the box shows the current state of the chosen episode. | `orders.test.mjs`; browser: hide, add a date (stays hidden), click again (restored, date kept). |
| L6 | Files of unknown users are moved to `preferences/quarantine/<id>.<timestamp>.json` at server start (a hosted service; the first version ran only when the store was first used, corrected during the 0.6.0.0 rehearsal); an empty lookup touches nothing; idempotent. | xUnit. |
| L7 | `formatDay` renders date-only values in UTC. | `dom.test.mjs` runs five time zones and records the old rendering ("Mar 1, 2001" under America/Los_Angeles); browser (America/New_York): 2001-03-02 shows Mar 2, 2001. |

Visual evidence (`docs/phase9/screenshots-9.2/`): 03 and 13 recaptured (episode counts per season); 05 recaptured (two selected entries, bulk bar visible); 14 and 15 captions corrected (the dashboard stays dark under Jellyfin's light theme, so they show the dashboard's own appearance); 17 (group-removal confirmation) and 18 (group dissolved) added.

### Remaining limitations
- A stale tab's choice is refused once and must be repeated (by design: no automatic retry).
- A restore of `preferences/` from the full production backup, and the compatible rollback entries in `jfu-server.sh`, are unverified until the release rehearsal.
- Dissolving or removing a group whose entries belong to anchors elsewhere follows the server's retention rule exactly; the dialog predicts it, the server decides at Save.
- Browser checks ran in Firefox headless on the isolated instance only; real mobile apps were not tested.
