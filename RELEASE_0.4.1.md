# Release 0.4.1.0 (Phase 9.1.1, custom franchise artwork) - CANDIDATE, at the production deployment gate

Approved by the user (2026-12-04). Merged locally into `master` (source commit `49d90a5`, not pushed). Production was confirmed READ-ONLY (`jfu-api.py check`) to run **Franchise Organizer 0.4.0.0, Active, 11 franchises**; the upgrade path is 0.4.0.0 -> 0.4.1.0.

## Changes the user will see
- Appearance tab: Automatic / From a franchise member / Custom image for poster and backdrop independently; file picker, drag and drop, preview, Replace, Remove; recommended 2:3 and 16:9; JPEG/PNG/WebP up to 5 MiB, 100..8192 px, at most 16 megapixels. Unsaved uploads are previewed locally and change nothing until Save; Cancel discards them.
- Custom artwork on franchise library cards, the franchise page, the workspace list and Overview; automatic artwork if the file is missing or unreadable.
- Export/import and franchise deletion include the images. No duplicate error when settings are unreadable; correct singular/plural labels; verified in Jellyfin's real light theme.
- Design and rationale: DECISIONS D-038.

## Security and data-integrity review (focused; findings fixed before packaging)
| Area | Result |
|---|---|
| Malformed images, bombs | Structural validation (PNG CRCs/chunks, JPEG markers, WebP RIFF); no animation, no trailing data; the server never decodes pixels. **Fixed (medium):** decode ceiling lowered from 40 to 16 MP so a viewer's browser cannot be made to allocate far more. |
| Authentication/authorization | Staging and saving: administrators only (attribute test); retrieval: signed-in user who can see the franchise, else 404. Tested incl. a non-admin and a user with no library access. |
| Token exposure | **Fixed (medium):** images are fetched with an `Authorization` header and shown as blob URLs; no token in any URL, log or referrer (browser run asserts none). Route sends `Referrer-Policy: no-referrer` and a sandbox CSP. |
| Traversal, symlinks, names | Client names never used for storage; generated `poster-<sha12>.<ext>` only (regex-checked on every path build); unsafe names refused. **Fixed (low):** symlinked files or folders are refused; an existing same-named file is reused only if its bytes match. |
| Atomic replace/persistence | Atomic file writes, settings written atomically after the file; failed or stale saves leave nothing behind (prune under the gate); unreadable settings refuse the save before any write. |
| Concurrency/ETag | Saves, import and (now) delete serialise on one gate; stale `If-Match` -> 412 with no stray file; staged tokens are single-use. |
| Export/import | Every image validated before anything is written; slots/franchises checked; duplicates refused; only restored franchises get images. |
| Orphans | Replace/remove/refused saves prune immediately; delete moves the folder to `deleted/`; orphans left by a 0.4.0.0 write are pruned at the next artwork save. Not cleaned automatically: staging files older than an hour until the next upload; folders of franchises deleted while an older version ran (disk only). |
Remaining accepted limitations: an administrator can upload any structurally valid image (that is the feature); `ApiKey` query authentication still exists in Jellyfin itself but this plugin never uses it.

## Test results (risk-based; `run_all.sh` not run, no finding warranted it)
- xUnit 322/322. Web 18/18. Browser (isolated Jellyfin 12.4): `phase911.mjs` all passed (upload, drop, refusals incl. SVG/oversize/16 MP/unsafe name, Save/Cancel, replace, remove, conflict, permissions, cards, page, fallback, export/import, corrupt-settings banner, mobile, real light theme); `phase91.mjs` regression 70/70. Screenshots `research/phase0/.data/shots-911/`.
- **Upgrade and rollback rehearsal `tools/production/rehearse_0410.sh`: 179 PASS, 0 FAIL** (log `research/phase0/.data/rehearsal-0410.log`). Exact 0.4.0.0 artifact -> 0.4.1.0 (franchise files, settings.json and media byte-identical; config-verify full and focused) -> custom poster and backdrop (staging, save, replace, served, library entry, disguised SVG refused) -> restart persistence -> compatible rollback to 0.4.0.0 (files, settings and images intact) -> upgrade again, artwork exactly as before -> rollback + a 0.4.0.0 settings write (documented loss, files orphaned) -> final upgrade (automatic artwork, orphan pruned by the next upload) -> export carries the images.

## Compatibility
Settings and API additions are optional; 0.4.0.0 settings and clients work. **Rollback to 0.4.0.0:** franchise data and settings are kept and the plugin is replaced; custom artwork is not shown by 0.4.0.0 and its references are forgotten at 0.4.0.0's next settings write (image files stay, harmless, pruned by the next 0.4.1 artwork save). Export carries images but not other presentation settings (as before).

## Artifact (source commit `49d90a5`, built twice from a clean clone: identical)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `76194e0992f6dacf72ee7d3c051c05d614ee8de582bd55e74ed1a5e0dddc6c17` |
| meta.json | `3bd0d0c3718dc80df19e6cb165998ac60bb76ffdf4ae34b7f0a78fd3d908b47d` |
Copied to `~/jellyfin-unified-prod/` as `artifact-0.4.1.0-49d90a5/`, `sha256sum -c` OK; pinned in `jfu-server.sh` (`V410_*`, allowed pair 0.4.0.0 -> 0.4.1.0) and `jfu-api.py` (0.4.1.0 markers).

## Production procedure (the user runs sudo) and manual acceptance
See the end of the session reply and the top of `HANDOFF.md`.
