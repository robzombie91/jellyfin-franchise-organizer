# Jellyfin Franchise Organizer

> [!IMPORTANT]
> **The Jellyfin plugin is in maintenance-only mode.** Active development has moved to [Franchise Organizer for Ferrofin](https://github.com/robzombie91/ferrofin-franchise-organizer). New features will be developed there.

![A franchise page in Viewing Order: the Marvel Cinematic Universe, with films, one-shots and Agent Carter episodes in one sequence, under the NetFin skin](docs/images/franchise-page-viewing-order.jpg)

![A franchise page in Release Order: the WWE Universe, with weekly episodes and pay-per-view events in date order](docs/images/franchise-page-release-order.jpg)

**Organize television series, movies, specials, and other existing Jellyfin items as one browsable franchise.**

Franchise Organizer is a Jellyfin server plugin that presents media you already have as a single franchise: all the series, films and specials of a universe in one place, in the order you want to watch them. It is non-destructive. It never moves, renames, copies or rewrites your media files, NFOs or metadata, and playback always uses your original library items.

> **Status:** 1.0, feature-complete for Jellyfin **12.4.x** (the only version it targets). Developed for personal use and shared as is. It has been tested on a disposable Docker Jellyfin instance with synthetic media and on the author's own server, with the Jellyfin web client. Other Jellyfin clients are tested by the community: please report what you find in the issues.

## What it does

- **One franchise, many sources.** Combine series, movies, specials, OVAs and other items into a franchise. Franchises appear as cards in your library listings (optionally hiding the originals) and have their own page.
- **Four ways to browse**, switchable on the franchise page:
  - **Seasons**: every season of every series.
  - **Shows**: each series, with its seasons.
  - **Viewing Order**: the viewing order you set, with films and specials placed between episodes.
  - **Release Order**: everything in release-date order.
- **Inline episode browser** on the franchise page: a series and season selector with a horizontally scrolling row of episodes, with watched marks, resume progress and Play buttons. Your series and season are remembered.
- **List and Grid layouts** for the main content of every mode, remembered per user, franchise and mode.
- **Play, Resume and Next Up** across the whole franchise, with the following episodes queued in viewing order.
- **Visual viewing-order editor** in the Jellyfin dashboard: drag and drop, groups, hiding episodes or seasons, placing a film or special at an exact point between episodes, splitting a season into episode ranges (to interleave series or wrap a season around a film), several viewing orders per franchise, and a draft with preview, undo and redo before you save.
- **Franchise cards that follow your library's sort, filters and letter picker** (Name, Date added, Release date, Date episode added), on every page of the listing.
- **Navigation:** Viewing Order and Release Order load more entries as you scroll, with a bar to search the viewing order and jump to a series, season, position or Next Up.
- **Date diagnostics** for administrators: advisory warnings for Release Order and bulk date corrections, kept in the franchise only (Jellyfin's metadata is never changed).
- **Visibility controls:** administrators can hide viewing modes or individual viewing orders from users and choose a default mode.
- **Custom artwork** for a franchise (poster, backdrop and library card).
- **Per-user preferences.** Each user's chosen mode, viewing order and layouts are kept on the server. Users only see what their Jellyfin permissions allow.
- **Templates (since 0.7.5.0):** save a franchise's viewing orders as a template without anything specific to your server, apply one with a preview against your own library (matched by TMDB/TVDB/IMDb IDs), and browse, vote on and review [community templates](docs/templates.md#the-community-collection).
- **Native collections.** Franchises are projected as ordinary Jellyfin collections, kept in step with your library as files are added, renamed or removed.

## Requirements

- Jellyfin Server **12.4.x** (plugin ABI `12.4.0.0`).
- The **File Transformation** plugin, installed from its own official repository, to show the franchise experience in Jellyfin's normal web interface. Without it, the server features and a standalone page still work, but the integrated web experience will not appear.

## Install from the Jellyfin plugin catalog

1. In Jellyfin, open **Dashboard → Plugins → Repositories → Add**.
2. Enter a name (for example `Franchise Organizer`) and this repository URL:

   ```
   https://raw.githubusercontent.com/robzombie91/jellyfin-franchise-organizer/main/manifest.json
   ```
3. Open **Dashboard → Plugins → Catalog**, find **Franchise Organizer** and install the latest version.
4. Restart Jellyfin, then hard-refresh your browser once.

Back up your Jellyfin data first, and read [INSTALL.md](INSTALL.md) for manual installation, upgrading, uninstalling and checksums.

## Known limitations

- Mobile layouts and icons were updated in 0.7.3.2. Compatibility can vary by client and device.
- In library listings, sorts that have no single meaning for a franchise (Random, ratings, runtime, play count, date played) show its card once, first on the first page.
- If two copies of an episode exist in your library, Jellyfin lists them as two episodes and so does the franchise. The plugin does not hide duplicates, because items from different series legitimately share season and episode numbers. Remove or hide the extra copy.
- Downgrading is only safe between versions whose release notes say so.

## Building from source

Requires Docker. The build runs in a pinned .NET 10 SDK image, restores dependencies from the repository's lock files, builds the plugin, runs the automated test suite and packages the plugin under `dist/`:

```bash
./build.sh
```

To intentionally update locked dependencies:

```bash
LOCKED=0 ./build.sh
```

Review dependency changes before committing updated lock files. Do not use a production Jellyfin server as a test environment.

## Documentation

- [Installation](INSTALL.md)
- [FAQ](FAQ.md)
- [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md)
- [Security policy](SECURITY.md)
- [Roadmap](ROADMAP.md)
- [Architecture overview](ARCHITECTURE.md)
- [Franchise templates and the community collection](docs/templates.md)

## Reporting bugs and requesting features

Use [GitHub Issues](https://github.com/robzombie91/jellyfin-franchise-organizer/issues). Include:

- Jellyfin Server version
- Franchise Organizer version
- Client and browser, if relevant
- A concise description of what you did and what happened
- Expected behavior
- Relevant redacted log or browser-console output

Do not include API keys, access tokens, passwords, private media paths, personal library exports, or unredacted server configuration.

## License

This project is distributed under the license in [LICENSE](LICENSE).
