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
- Add or update web tests for client-side behavior.
- Use an isolated Jellyfin test instance for integration testing.
- Never run destructive experiments against a production server or a contributor's real media library.
- Include the test commands and results in the pull request description.
- Do not claim a scenario is runtime-tested if it is covered only by a unit test.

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
