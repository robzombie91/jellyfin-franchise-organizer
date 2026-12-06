# Installation

## Before you install

Franchise Organizer runs inside the Jellyfin Server process. Read the release notes and review the source before installing it.

**Back up your Jellyfin data and configuration first.** The plugin does not move or rewrite your media files, but it creates plugin configuration and Jellyfin collection entries. A backup gives you a recovery path if an installation or upgrade does not behave as expected.

### Compatibility

The current source targets:

- Jellyfin Server 12.4.x
- Plugin ABI `12.4.0.0`
- .NET `net10.0`

Use a release that explicitly matches your Jellyfin Server version. Do not assume a build for another Jellyfin version is compatible.

## Get a release

1. Open the [GitHub Releases page](https://github.com/robzombie91/jellyfin-franchise-organizer/releases).
2. Select a published release, not a source branch or an untagged development artifact.
3. Read that release's notes and compatibility information.
4. Download the plugin archive and its published checksum file, when provided.
5. Verify the downloaded archive against the checksum supplied with that same release.

For a SHA-256 checksum file:

```bash
sha256sum -c SHA256SUMS
```

Do not use a checksum copied from another version.

> If there is no published release with an installable archive, the project is not yet ready for normal installation through this guide. Do not substitute a development build on a production server.

## Install from the Jellyfin plugin catalog

Use this method when the repository manifest lists a version that matches your Jellyfin Server.

1. In Jellyfin, open **Dashboard → Plugins → Repositories**.
2. Add this repository URL:

   ```
   https://raw.githubusercontent.com/robzombie91/jellyfin-franchise-organizer/main/manifest.json
   ```
3. Open the plugin catalog and locate **Franchise Organizer**.
4. Confirm the displayed version and compatibility before installing.
5. Install the plugin and restart Jellyfin.
6. Open **Dashboard → Plugins** and confirm that Franchise Organizer is active.

The repository manifest must point to a real published release. If the manifest does not list the version you intend to install, do not try to force an installation from it.

## Manual installation

Use this only with a published release archive:

1. Stop Jellyfin.
2. Locate the Jellyfin data directory and its `plugins` subdirectory.
3. Create a plugin directory named `FranchiseOrganizer_<version>`, using the exact version from the release.
4. Extract the release archive into that directory. Follow any release-specific packaging instructions.
5. Start Jellyfin.
6. Open **Dashboard → Plugins** and confirm that Franchise Organizer is active.
7. If the release includes web-client changes, hard-refresh the browser after the server has restarted.

Do not copy development build output directly into a production plugin directory unless the release instructions explicitly tell you to.

## Web interface integration

The integrated franchise browsing experience uses Jellyfin's web client and the **File Transformation** plugin. Install a compatible File Transformation release from its own official plugin repository if the Franchise Organizer release notes specify it.

Without the required integration, the plugin's server-side features and standalone page may still be available, but the normal Jellyfin web interface may not display the integrated franchise experience. Check the release notes for the exact fallback and limitations.

## Upgrading

1. Read the new release notes, including compatibility and migration notes.
2. Back up Jellyfin data and configuration.
3. Follow the release-specific upgrade procedure.
4. Restart Jellyfin and confirm the plugin is active.
5. Verify that franchises, collections, custom artwork, viewing orders, and user playback state remain as expected.
6. Complete the release's manual acceptance checks before removing the backup.

Do not downgrade across versions unless the release notes explicitly confirm that the downgrade is compatible.

## Uninstalling

1. Back up Jellyfin data and configuration.
2. Use the plugin's supported management or cleanup functions to remove franchise definitions and plugin-owned collection entries that you no longer want.
3. Stop Jellyfin.
4. Remove the Franchise Organizer plugin directory.
5. Start Jellyfin and verify that the server and original media libraries remain available.

Do not delete plugin configuration or collection data manually unless you understand exactly which items are owned by the plugin.

## Troubleshooting

When reporting an issue, include:

- Jellyfin Server version
- Franchise Organizer version
- File Transformation version, if installed
- Client/browser and operating system
- Steps to reproduce
- Relevant log messages or browser-console output, with secrets and private paths removed

Never post API keys, authentication tokens, passwords, or unredacted library exports.
