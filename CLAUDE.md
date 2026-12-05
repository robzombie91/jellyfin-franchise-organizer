# CLAUDE.md: Jellyfin Franchise Organizer

This is a personal-use Jellyfin 12.4 plugin that presents existing media as unified franchises. It is non-destructive. Read `HANDOFF.md` first, and `FEASIBILITY.md` (with its evidence IDs) only for the sections you need.

## Status (2026-12-05)
Production runs **0.4.1.0 (accepted 2026-12-04)**. **0.5.0.0 (Phase 9.3 franchise page and inline episode browser, review remediated and accepted) is merged into master locally and prepared as a release candidate; it waits at the production deployment gate** (artifact `~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d`, see `RELEASE_0.5.0.md`; no push, no deployment). Phases 9.1, 9.1.1 and 8 are complete. **Phase 9.2 (visual viewing-order editor, saved viewing preferences; target 0.6.0.0) is implemented on branch `phase-9.2-visual-editor` and waits at its acceptance gate** (`PHASE_9_2_REPORT.md`; not merged, no version bump). Phase 9.4 and later are not begun (9.4 inherits the artwork blob cache, L3). BUG-005 remains an open investigation. Development proceeds only as the user authorizes each checkpoint. See `ROADMAP.md`.

## Testing policy (risk-based)
Run targeted tests for what changed (xUnit via `./build.sh`, `node --test tests/web`, the relevant isolated-instance scripts). Full regression suites (`run_all.sh`), upgrade rehearsals and release packaging only for release candidates or when the change touches data integrity, migration or playback state, and only when the user asks. Never test against production.

## Hard restrictions (from PROJECT_BRIEF.md §7, all mandatory)
- Never move, rename, duplicate or delete media files. Never rewrite NFOs, media artwork or metadata.
- Reading existing media directories and NFO files **is** permitted, for inspection and for creating synthetic test fixtures. Writing, renaming, deleting or modifying anything in production media directories is prohibited.
- Production media mounted into Docker must be mounted explicitly read-only. Do not duplicate video files unnecessarily. Copied NFOs and synthetic media stay out of Git. Tests never modify production metadata.
- No direct Jellyfin database access, reads included (use `ILibraryManager` and the other supported APIs). No custom `BaseItem` types. No channels for franchise content.
- No duplicate playable entries. Playback always uses the original item IDs.
- No changes to Jellyfin Server or Jellyfin Web source or installed files. **Never use JavaScript Injector**, because it writes `index.html` on disk. File Transformation (in-memory) is allowed.
- No external services, and no library data sent to third parties.
- **Never touch the production server** (`jellyfin.service`, `/var/lib/jellyfin`, `/etc/jellyfin`) without explicit permission. Experiments run in the Docker test instance (`research/phase0/`, internal network, read-only media).
- Do not install development dependencies without asking first.
- **Secrets never appear on a command line** (no `curl -H ... Token=`, no inline env vars, no `--key` arguments) or in output. Read keys from mode-600 files inside Python/Fish (`--key-file`); use the provided scripts for authenticated calls.
- Commit only when asked.

## Stack
- C#, net10.0, `Jellyfin.Controller`/`Jellyfin.Model` **12.4.0**, targetAbi `12.4.0.0`, and minimal dependencies.
- Persistence: versioned JSON files, written atomically, under `PluginConfigurationsPath/FranchiseOrganizer/`.
- Web UI: plain ES modules, injected through File Transformation (called by reflection), with a standalone-page fallback.
- Tests: xUnit, plus the Docker harness.

## Key facts that drive the design (do not re-investigate)
- Item ID = MD5(UTF-16LE(type FullName + path)). It is stable across rescans and restarts and **changes when a file is renamed or moved** (I1–I3).
- Watched state follows provider keys across renames (I4). **BoxSet and playlist links are dropped** when an item is deleted or renamed (I5), so the plugin JSON is the source of truth and the Reconciler re-projects.
- BoxSets should hold only top-level members. Timelines use paged `InternalItemsQuery` (`AncestorIds`, date range, `StartIndex`/`Limit`), never materialised lists (§8).

## Model allocation
- **Sonnet 5.5:** routine implementation, tests, docs and debugging.
- **Opus 5.5:** architecture, data-model changes, data-integrity or security review, cross-layer debugging, upgrade investigations.
- **Haiku 5.5:** mechanical edits only.
- **Fable 5.2:** only after two failed reasonable attempts, an invalidated architectural assumption, risk to user media or playback data, or an irreversible design decision. Record context in `HANDOFF.md` before switching.

## Working conventions
- Record verified facts once, in the right file. README is status; FEASIBILITY is evidence; ARCHITECTURE is design; DECISIONS holds rationale; ROADMAP holds phases and gates; TEST_PLAN holds acceptance; HANDOFF holds the next step.
- Tag claims with [SRC] (confirmed by source), [RUN] (confirmed at runtime), [DOC] (supported by documentation) or [HYP] (hypothesis). Never claim something works unless it was tested or confirmed in source.
- Jellyfin 12.4 source: `git clone --depth 1 --branch v12.4 https://github.com/jellyfin/jellyfin.git`. Search it selectively.
- Update `HANDOFF.md` at the end of every session.
