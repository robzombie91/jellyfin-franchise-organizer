# Jellyfin Franchise Organizer

**Organize television series, movies, specials, and other existing Jellyfin items as one browsable franchise.**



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
