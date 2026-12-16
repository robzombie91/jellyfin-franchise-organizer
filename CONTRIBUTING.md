# Contributing

Thank you for your interest in Jellyfin Franchise Organizer. Bug reports, reproducible test cases, documentation improvements, and focused pull requests are welcome.

## Before opening a pull request

1. Search existing issues and pull requests for related work.
2. For substantial changes, open an issue first to discuss the behavior and scope.
3. Keep changes focused and explain the user-visible problem they solve.
4. Include tests for new behavior and regressions.
5. Update documentation when behavior, configuration, compatibility, or installation changes.

## Development environment

The current source targets:

- Jellyfin Server 12.4.x / plugin ABI `12.4.0.0`
- .NET 10 (`net10.0`)
- C#
- Docker for the repository build workflow

Run the repository build from its root:

```bash
./build.sh
```

This restores, builds, runs the automated tests, and packages the plugin. If you intentionally change dependencies, follow the lock-file update instructions in the README and include the reviewed lock-file changes.

## Project design principles

Contributions should preserve these core constraints:

- Treat the plugin as an organizational layer over Jellyfin's existing library.
- Reference original Jellyfin items; playback must continue to use original item IDs.
- Do not move, rename, duplicate, or delete original media.
- Do not rewrite original NFO files, artwork, or metadata.
- Do not access Jellyfin's internal database directly.
- Do not expose media-library information to external services.
- Respect Jellyfin's per-user library permissions.
- Keep API authorization and administrator-only operations intact.
- Use bounded/paged queries for potentially large libraries.
- Make persistence changes versioned, recoverable, and safe across restarts.
- Avoid changing Jellyfin Server or Jellyfin Web files on disk.

## Testing expectations

- Add or update unit tests for model, storage, API, and reconciliation behavior.
- Add or update web tests for client-side behavior. Run them with `node --test tests/web/*.test.mjs` (Node.js 22; `./build.sh` runs only the .NET tests).
- Use an isolated Jellyfin test instance for integration testing.
- Never run destructive experiments against a production server or a contributor's real media library.
- Include the test commands and results in the pull request description.
- Do not claim a scenario is runtime-tested if it is covered only by a unit test.

## Releasing (maintainers)

From 1.0.0.1 on, releases are published by `.github/workflows/release.yml`:

1. Commit the version change: `build.yaml` (version and changelog), the project's `<Version>`, `meta.json` and `CHANGELOG.md`.
2. Build the package from that commit, with a clean working tree. The plugin records the commit it was built from, and the release check refuses a package whose source changed afterwards.
3. Commit `packages/<version>/` (the zip with the DLL and `meta.json`, `SHA256SUMS`, `release-notes.md`) and the new first entry in `manifest.json` (MD5 of the zip).
4. Check it: `node tools/release/verify-release.mjs <version>`.
5. Push that commit to a branch named `publish-v<version>`. The workflow checks the candidate again, builds it, runs every .NET and JavaScript test, compares the packaged plugin with its own build, refuses an existing release or tag, publishes, and checks the uploaded file. Merge to `main` afterwards; that makes the manifest live.

Earlier releases have a workflow file each (`publish-<version>.yml`); leave them and their packages as they are.

## Pull request checklist

- [ ] The change has a clear purpose and limited scope.
- [ ] Tests cover the new behavior or regression.
- [ ] `./build.sh` passes.
- [ ] Documentation is updated where needed.
- [ ] No credentials, tokens, personal paths, or library exports are included.
- [ ] No original media, NFO, artwork, or metadata is modified.
- [ ] Compatibility and migration implications are explained.

## Reporting security issues

Do not report vulnerabilities in a public issue. Follow [SECURITY.md](SECURITY.md).
