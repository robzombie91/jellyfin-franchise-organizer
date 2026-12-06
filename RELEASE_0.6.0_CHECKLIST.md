# 0.6.0.0 release checklist (requirements only; nothing prepared)

Phase 9.2 (visual editor, saved viewing preferences) is on branch `phase-9.2-visual-editor`. This file records what the release still needs. No artifact, hash or version bump exists yet, and none is to be made until the user asks.

## Required before a production artifact
1. `tools/production/jfu-server.sh` allows `upgrade` only up to 0.4.1.0 -> 0.5.0.0 and knows no compatible rollback for 0.6.0.0. Add: 0.5.0.0 -> 0.6.0.0 upgrade, and 0.6.0.0 -> 0.5.0.0 **compatible rollback** that keeps live franchise data and `preferences/` (an unlisted pair currently restores the pre-upgrade snapshot and sets live edits aside).
2. Rehearsal on the isolated instance: **0.5.0.0 -> 0.6.0.0 -> 0.5.0.0 -> 0.6.0.0**, showing that franchise edits and viewing preferences made after the first upgrade survive the rollback and the second upgrade, and that 0.5.0.0 reads the data folder with `preferences/` present (shown once in `phase92_api.py`: leaves the files untouched [RUN]).
3. Backup and restore: verify that `jfu-server.sh backup` and the pre-upgrade snapshot contain `plugins/configurations/FranchiseOrganizer/preferences/`, and that a restore brings the preferences back. Jellyfin's own backup does not contain plugin configuration (`BackupService.cs:407-456` [SRC]); it must not be presented as sufficient.
4. Only then: version bump (0.6.0.0), packaging, hashes of the built artifact, manual acceptance list, production gate.

## Not part of this checklist
Merge into master, push and deployment each need the user's explicit approval for the exact action.
