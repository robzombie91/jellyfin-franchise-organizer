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

## Resolutions
(filled in as each finding is fixed)
