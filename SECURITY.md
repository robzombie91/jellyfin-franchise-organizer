# Security policy

## Reporting a vulnerability

Please do not publish security vulnerabilities, exploit details, credentials, or private server information in a public issue.

Use GitHub's **Report a vulnerability** option in the repository's Security tab if private vulnerability reporting is enabled. If that option is unavailable, contact the repository maintainer privately through their GitHub profile and request a secure reporting channel.

Include:

- A concise description of the issue
- The affected version or commit
- The Jellyfin Server version and relevant environment details
- Reproduction steps or a proof of concept that does not expose real user data
- Potential impact and any known mitigations

Do not include real API keys, passwords, authentication tokens, private media paths, or personal library exports.

## Scope

Security reports are especially relevant to:

- Authentication and authorization on plugin API routes
- Administrator-only operations
- Per-user library visibility and access control
- File handling and custom artwork uploads
- Path traversal, symlink handling, and unsafe file operations
- Configuration import/export and backup recovery
- Cross-site scripting or unsafe web-client injection
- Exposure of private media-library information

## Supported versions

The project is under active development. Check the repository's Releases page for the versions currently receiving fixes. Development branches are not guaranteed to receive security updates.
