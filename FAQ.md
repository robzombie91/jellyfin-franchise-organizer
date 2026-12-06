# Frequently asked questions

## What is a franchise?

A franchise is a custom view that groups related Jellyfin items—such as multiple television series, movies, specials, and individual episodes—under one logical entry. It lets you organize related media without changing where Jellyfin stores the files.

## Does the plugin move or rename my media?

No. The plugin is designed to reference existing Jellyfin items. It does not need to move, rename, or duplicate the underlying media files.

## Does it modify my NFO files or original metadata?

The plugin is designed not to rewrite original NFO files, media artwork, or metadata. It stores its own franchise configuration separately and uses Jellyfin's existing item information.

## Are watched status and resume progress preserved?

Playback uses the original Jellyfin item IDs. Watched status and resume progress therefore remain associated with the original media items rather than a duplicate playable copy.

## Can I combine multiple television series?

Yes. A franchise can reference multiple series and organize their seasons and episodes in a shared presentation.

## Can movies or specials appear between episodes?

Yes. Supported entries can be placed into a manual or chronological viewing order, including between episodes. The exact placement controls depend on the view and plugin version.

## Can a franchise contain only movies?

Yes. A television series is not required for a movie-only franchise.

## Can I have more than one viewing order?

Yes. A franchise can contain multiple views, allowing different ways to organize the same underlying media.

## Can I hide the original library entries?

The plugin supports optional hiding of original entries when a franchise is used as the preferred presentation. Review the release documentation and test the behavior with your library and client setup before enabling it broadly.

## Does it work in every Jellyfin client?

Do not assume that every client supports the custom franchise browser. The integrated browsing experience is designed for the Jellyfin web client. Other clients may show the native Jellyfin collection entry point and its members, but custom views and controls can vary by client.

## Is File Transformation required?

File Transformation is used for the integrated web-client experience. The plugin also provides a standalone page fallback. Consult the installation guide and release notes for the behavior supported by the version you install.

## Where is franchise configuration stored?

The plugin stores its own configuration under Jellyfin's plugin configuration area. Back up the Jellyfin data and configuration directories before upgrades or uninstalling.

## What Jellyfin version is supported?

The current source targets Jellyfin Server 12.4.x and plugin ABI `12.4.0.0`. Always check the exact compatibility stated by the release you intend to install.

## How do I report a problem?

Open a GitHub issue with the Jellyfin version, plugin version, client/browser, reproduction steps, expected behavior, and relevant redacted logs. Never include credentials, API keys, private media paths, or unredacted library exports.
