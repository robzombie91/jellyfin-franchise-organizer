# Jellyfin Franchise Organizer (early beta)

A Jellyfin **12.4** plugin that presents the series, movies and specials you already have as unified **franchises**: virtual seasons and categories, timelines and custom viewing orders (release order, chronological, manual). It is **non-destructive**: it never moves, renames, copies, deletes or rewrites your media, NFO files, artwork or metadata, and playback always uses the original items.

> **Early beta for invited testers.** Version 0.3.2.2 runs on the author's own server, but it has had little exposure to other libraries. Back up your Jellyfin data directory before installing, and report problems through GitHub Issues.

## What it does
- Create a franchise from several series and/or movies in the dashboard; the plugin keeps a Jellyfin collection in step with it.
- A franchise page like a series page, with seasons or flattened entries, groups, resume and play buttons.
- Optional **franchise cards** in your library listings (alphabetical, ascending and descending, paged libraries) and optional **hiding of the originals**, in presentation only.
- Per-franchise choice of the libraries that show the card.
- Everything stored as versioned JSON next to the plugin configuration; nothing is written to your media folders.

## Review the code before you install it
This is a server plugin: it runs inside your Jellyfin process with that process's permissions. **Before installing, please have the code reviewed, ideally by one or more independent LLMs and/or someone you trust, and do not rely on this README's own claims.** Suggested approach:
1. Give the reviewer the whole repository (`src/`, `tests/`, `build.sh`, `manifest.json`) and ask for malicious or suspicious behaviour: network access or data exfiltration, process execution, dynamic code loading, reading or writing outside the plugin's own folders, credential or token handling, obfuscation, hidden telemetry, and anything touching media files or the Jellyfin database.
2. Ask it to check that the release matches the source: build with `./build.sh` (Docker only) and compare behaviour, and verify the download with `SHA256SUMS`. A rebuild from a different commit has a different checksum because the commit id is embedded in the DLL.
3. Compare the findings of more than one reviewer, and read anything they flag yourself.

Where the author's own scan points a reviewer (a starting point, not proof): no `HttpClient`, sockets or process launching in `src/`; file writes only in `Storage/` (the plugin's own versioned JSON under its configuration folder); the only reflection call is in `Web/WebIntegration.cs`, which registers the web client with the File Transformation plugin; the browser scripts in `src/*/Web/` contain no `fetch` to external hosts, `eval`, or hard-coded URLs and talk only to the server's own API. See `RELEASE_BETA.md` for what the plugin is meant to do.

## Requirements
- Jellyfin **12.4.x** (the plugin targets ABI 12.4.0.0).
- The **File Transformation** plugin (3.0.3.0 tested) so the web client can load the plugin's UI in memory. Without it the server API and a standalone page still work, but not the cards and franchise pages in the normal web UI.

## Install
See [INSTALL.md](INSTALL.md) (plugin repository URL or manual install). Release files, checksums and notes: the Releases page.

## Build
Requires Docker only (the .NET 10 SDK image is pinned by digest).
```
./build.sh            # restore (locked), build, test, package into dist/FranchiseOrganizer/
```
`tools/production/make-artifact.sh` builds a release artifact with checksums from a clean, committed tree. The commit id is embedded in the DLL, so a rebuild from another commit has a different checksum.

## Documents
`ARCHITECTURE.md` (design), `DECISIONS.md` (rationale), `RELEASE_BETA.md` (what is in this beta and known limitations).

## Licence
GPL-3.0, see [LICENSE](LICENSE).
