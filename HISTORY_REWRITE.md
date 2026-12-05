# History rewrite (2026-12-05)

The repository history was rewritten once to remove personal data: every commit now carries the GitHub noreply identity, `tools/pokemon/manifest/` (a personal media inventory) was purged from all commits, and a local home path was scrubbed from one document. File contents and trees are otherwise identical to the pre-rewrite history; the tag `v0.3.2.2-beta.1` is unchanged.

Commit hashes quoted in older documents (for example "source commit `500a89d`") are the **pre-rewrite** hashes. The release artifacts keep them in their version strings (`0.5.0.0+500a89d…`). Mapping for the commits the documents cite (old -> new):

| Old | New | What |
|---|---|---|
| `981ed31` | `44aa806` | 0.3.0.0 |
| `7296cf9` | `84089f5` | 0.3.1.0 |
| `7935392` | `2427c22` | 0.3.1.1 |
| `3a72aed` | `272acc5` | 0.3.2.0 |
| `2dd913f` | `5ba2445` | 0.3.2.1 |
| `19c5a24` | `7ea65fc` | 0.3.2.2 |
| `e7fe138` | `ba1bfc7` | 0.4.0.0 |
| `49d90a5` | `f3aff5b` | 0.4.1.0 |
| `6979059` | `2083954` | 9.3 season-request and scroll fixes |
| `4e2d3cf` | `df6326a` | 9.3 review remediation |
| `500a89d` | `e08ac28` | 0.5.0.0 artifact source |

The full old->new list of all 115 commits is in the pre-rewrite bundle backup kept outside the repository.
