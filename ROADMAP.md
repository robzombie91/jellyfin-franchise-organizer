# Roadmap

This document describes broad project direction, not a promise that every item is scheduled or approved.

## Current development focus

- UI polish across the franchise page and its layouts, including consistent grids that mix episode thumbnails with film and series posters.
- Continue usability improvements across season, timeline, and chronological browsing modes.
- Improve compatibility checks and release documentation for Jellyfin upgrades.
- Continue testing with franchises of different sizes and structures.

## Potential future work

- Further browsing and layout refinements.
- Performance improvements for very large franchises.
- Additional accessibility and mobile-client testing.
- Better onboarding and configuration guidance.
- Optional external metadata for templates (Phase 9.5.3): opt-in and off by default; not started.

## Done recently

- Franchise templates and a community collection with voting, reviews, duplicate flagging and a per-person submission limit: released in 0.7.5.0 and 0.7.5.1, closed 2026-12-16 (design D-053, [docs/templates.md](docs/templates.md)).

## Compatibility policy

Jellyfin Server and web-client upgrades can change plugin extension points. Compatibility with a new Jellyfin release should be verified before the plugin is advertised as supporting it.

## Status

The source tree may contain work that has not yet been packaged or published. A feature is considered released only when it appears in a tagged release with matching artifacts and release notes. Check [GitHub Releases](https://github.com/robzombie91/jellyfin-franchise-organizer/releases) for published versions.
