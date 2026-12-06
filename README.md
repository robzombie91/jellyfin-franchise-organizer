# Jellyfin Franchise Organizer

**Organize television series, movies, specials, and other existing Jellyfin items as one browsable franchise.**

Jellyfin Franchise Organizer is a server plugin for building custom franchise views over media already indexed by Jellyfin. It lets you combine related content, arrange it into viewing orders, and browse it through franchise-oriented pages without moving or duplicating your media.

> **Development status:** The source tree currently identifies itself as version `0.5.0.0` and targets Jellyfin Server `12.4` (`targetAbi` `12.4.0.0`). Check the repository's [Releases](https://github.com/robzombie91/jellyfin-franchise-organizer/releases) page before installing: a version number in source is not, by itself, a published release. Do not install an untagged development build on a production server.

## What it does

- **Unify a franchise:** bring multiple television series, movies, specials, and individual episodes into one franchise.
- **Build custom viewing orders:** maintain multiple views for a franchise, including manual and chronological ordering.
- **Place content precisely:** position movies, specials, OVAs, and other entries between episodes or alongside seasons.
- **Choose how seasons appear:** use grouped or flattened season presentations where supported by the selected view.
- **Organize non-episode content:** use categories and groups for material that does not belong in the main episode sequence.
- **Support movie-only franchises:** create a franchise from films and other standalone items without requiring a television series.
- **Control library presentation:** choose which Jellyfin libraries display a franchise and optionally hide original entries where a franchise view replaces them.
- **Customize franchise presentation:** use display-name, ordering, artwork, and other supported overrides without rewriting the original media metadata.
- **Browse and manage franchises:** use the plugin's administration workspace and franchise browsing experience in the supported Jellyfin web interface.

The exact options available depend on the franchise configuration and plugin version.

## Designed to preserve your library

The plugin is an organizational layer over Jellyfin's existing library:

- It references existing Jellyfin items rather than copying media files.
- Playback uses the original Jellyfin item IDs.
- Watched state and resume progress remain associated with those original items.
- Franchise configuration is stored separately in the plugin's configuration area.
- The plugin does not intentionally rename, move, or rewrite your media files, NFO files, or original metadata.

The plugin creates and maintains Jellyfin collection entries as franchise entry points. Back up your Jellyfin data and configuration before installing, upgrading, or uninstalling any plugin.

## Compatibility

| Component | Target |
|---|---|
| Jellyfin Server | 12.4.x |
| Plugin target ABI | `12.4.0.0` |
| .NET | `net10.0` |
| Language | C# |
| Web interface integration | Jellyfin web client; File Transformation is used for integrated injection |

The custom franchise browser is primarily a web-client experience. Other Jellyfin clients may expose the native collection entry point but should not be assumed to support every custom franchise view or control. Client behavior can vary by platform and version.

The File Transformation plugin is required for the integrated web-client experience described by this project. A standalone plugin page is also provided as a fallback; consult the installation guide and release notes for the exact behavior of a particular release.

## Screenshots

See [`docs/phase9/`](docs/phase9/) for available interface screenshots and mockups. Screenshots may show development builds and should not be treated as a guarantee that every pictured feature is present in every published release.

## Build and test

The repository provides a Docker-based build script. From the repository root:

```bash
./build.sh
```

The script restores dependencies using the repository's lock files, builds the plugin, runs the automated test suite, and packages the plugin under `dist/`.

To intentionally update locked dependencies:

```bash
LOCKED=0 ./build.sh
```

Review dependency changes before committing updated lock files. Do not use a production Jellyfin server as a test environment.

## Installation

See [INSTALL.md](INSTALL.md). Only install a tagged release with published artifacts and checksums. The source branch may be newer than the latest release.

## Documentation

- [Installation](INSTALL.md)
- [FAQ](FAQ.md)
- [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md)
- [Security policy](SECURITY.md)
- [Roadmap](ROADMAP.md)
- [Architecture overview](ARCHITECTURE.md)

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
