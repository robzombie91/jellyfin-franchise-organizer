# Release 0.4.1.0 (Phase 9.1.1, custom franchise artwork) - CANDIDATE, awaiting approval

Branch `phase-9.1.1-custom-artwork` (not merged, not pushed). Production stays on 0.3.2.2 until 0.4.0.0 is deployed and accepted; 0.4.1.0 upgrades from either.

## Changes
- Appearance tab: Automatic / From a franchise member / Custom image for poster and backdrop independently; file picker, drag and drop, preview, Replace, Remove; recommended 2:3 and 16:9; JPEG/PNG/WebP up to 5 MiB. Unsaved uploads are previewed locally and change nothing until Save; Cancel discards them.
- Custom artwork on franchise library cards, the franchise page, the workspace list and Overview; falls back to the automatic artwork if the file is missing or unreadable.
- Backup/export/import and franchise deletion include the images. Design and rationale: DECISIONS D-038.
- Cosmetic backlog: no duplicate error when settings are unreadable; correct singular/plural labels ("1 viewing order", "1 member"); appearance verified in Jellyfin's real light theme.

## Test results (risk-based; no full regression suite, no rehearsal yet)
- xUnit 318/318 (49 new: validation matrix, store, save/replace/remove, conflict, permissions, route, delete, export/import, 0.4.0 settings round trip). Web 18/18. Browser (isolated Jellyfin 12.4): `phase911.mjs` 95/95 (twice), `phase91.mjs` 70/70 regression. Screenshots: `research/phase0/.data/shots-911/`.

## Compatibility
- Settings and API additions are optional and backward compatible; 0.4.0 clients and settings files work. Rolling back to 0.4.0.0 drops the custom artwork references on its next settings write (files stay orphaned in `artwork/`, harmless).
- Export carries images but, as before, not other presentation settings.

## Limitations
- A stale browser tab keeps its previous state until reloaded. Images are not re-encoded or cropped (CSS crops wrong-shaped images; a note warns). Orphaned staging files are pruned on the next upload.

## Gates (not done)
Merge, artifact build and pin, upgrade rehearsal (0.4.0.0 -> 0.4.1.0), push, production deployment: all need the user's approval.
