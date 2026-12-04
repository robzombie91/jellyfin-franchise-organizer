# Release 0.4.0: administration workspace (Phase 9.1)
Status: **prepared, NOT built as a release, NOT merged, NOT deployed.** Production runs 0.3.2.2. Source: branch `phase-9.1-admin-workspace`. Deployment needs the user's explicit approval; the user runs the `sudo` steps. Gate items marked ☐ are open.

## Changes the user will see
- **New administration workspace** (Dashboard > Plugins > Franchise Organizer): franchise list with search and a prominent **+ New franchise**; five tabs per franchise (Overview, Members, Viewing orders, Appearance, Advanced); Save/Cancel with an unsaved-changes bar; conflict handling that keeps your draft; delete needs the typed name. Follows the Jellyfin theme (dark and light palettes). Keyboard navigable. Reconcile-all, export/import and uninstall cleanup sit in a collapsed **Plugin management** section.
- **Appearance:** custom description, **custom sort name** (places the card in name-sorted libraries as Jellyfin sorts a forced SortName), **poster and backdrop chosen from the franchise's own series/movies**, per-library card placement, hide originals. Nothing is uploaded and no media or metadata is written.
- **Safer settings:** an unreadable `settings.json` is never overwritten (kept as-is plus a `.unreadable-<hash>` copy, writes refused, a banner and Health explain how to recover); saves are atomic and version-checked (412 on a stale save); unknown fields written by newer versions are preserved; deleting a franchise removes its presentation entries.
- Unchanged: franchise documents, identities, native collections, permissions, playback records, the user-facing franchise page (Phase 9.3 redesign is not part of this release).

## Rollback caveat (D-037)
0.3.2.2 cannot be changed. Rolling back to 0.3.2.2 keeps all franchise data, but **sort names and artwork choices are forgotten after 0.3.2.2's next settings write** (cosmetic; everything else is kept). `settings.json` is included in the upgrade snapshot. The installer must therefore NOT describe this rollback as "no settings change" the way earlier pairs did.

## Release gates
- ✔ Phase 9.1 browser run: 70/70 passed on the rebuilt plugin (artwork, light and dark contrast, conflict, corrupt-settings banner and recovery); screenshots in `/tmp/phase91-shots` reviewed by Claude. ☐ **User visual acceptance still open.**
- ✔ xUnit 269/269, 0 warnings (build of the release content; manifest test caught `meta.json`, now 0.4.0.0). `node --test tests/web` 17/17; old `admin_page.mjs` 0 failures.
- ☐ Full `run_all.sh` not run (risk-based: the release changes no playback or migration logic beyond settings.json, covered by the rehearsal; run it on request).
- ✔ Upgrade rehearsal `tools/production/rehearse_0400.sh` (exact 0.3.2.2 artifact -> 0.4.0.0 -> rollback -> upgrade -> sort name/artwork/If-Match -> rollback -> 0.3.2.2 write -> final upgrade): **284 PASS, 0 FAIL**. Franchise files and settings byte-identical across upgrade and rollback; new fields survive a rollback and are forgotten only at 0.3.2.2's next write (the documented loss); unknown fields survive a 0.4.0 save. `If-Match` is optional for older clients by design (D-037).
- ✔ Merged locally into `master` (`e7fe138`, not pushed); artifact built twice from a clean clone: identical.
- ✔ Pinned in `jfu-server.sh` (`V400_*`) and `jfu-api.py` (0.4.0.0 markers); `bash -n`, `test_jfu_api.py` 12/12.
- ☐ Copy the artifact to `~/jellyfin-unified-prod/artifact-0.4.0.0-e7fe138/` (currently only in the Claude scratch directory), then the user decides on production.

## Artifact (source commit `e7fe138` on master, built twice from a clean clone: identical)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `0110fee0daf76166d8abccf4461461156c08c9e30f61145e0ee8e029083d1e4b` |
| meta.json | `4e1f662b87da9b0f4eb4751739636536bc84d434db2096c00483ab0406e0564e` |

## Production procedure (after approval; the user runs sudo)
Same safeguards as `RELEASE_0.3.2.2.md`: verify checksums; `jfu-api.py check`, `config-baseline --focused`, `export`; `sudo tools/production/jfu-server.sh backup` (verify the newest dated directory); `sudo tools/production/jfu-server.sh upgrade <artifact dir>`; `jfu-api.py config-verify 0.4.0.0 --focused`. Rollback: `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<timestamp>` (compatible rollback: franchise files and settings.json are kept, so sort names and artwork stay in the file but 0.3.2.2 forgets them at its next settings write; the pre-upgrade snapshot predates them, so restoring it would not bring them back either).
Manual acceptance (user, Ctrl+F5 first): open the workspace; each tab; change a description and save; custom sort name moves a card in a name-sorted library; choose a poster; delete confirmation; mobile width; existing franchises and cards unchanged; browser console free of `[FranchiseOrganizer]` warnings.

## Deferred
Phase 9.2 media picker and visual editor, 9.3 franchise page redesign, 9.4 timeline grid; `Summaries` cost at hundreds of franchises (L6); Unicode glyphs in `browser.js`/`editor.js`. BUG-005 remains open.
