# Roadmap

This roadmap was revised from the brief using the Phase 0 findings. Each **gate** requires the user's explicit approval before the next phase starts. All experimental builds run in the Docker test instance. Nothing is installed on production without permission.

| Phase | Scope | Exit criteria / gate | Model |
|---|---|---|---|
| **0 ✔** | Environment, source and plugin investigation, runtime probes, architecture | **GATE 0: approve ARCHITECTURE.md and D-001…D-009; answer the HANDOFF questions** | Opus |
| 1 ✔ | Toolchain (.NET 10 SDK, per the user's choice), plugin skeleton, a reproducible Docker test harness (12.4 with synthetic DBZ Kai/Super layout), File Transformation smoke test (W6), mixed-BoxSet UI check (C7) | Skeleton loads in the test instance and answers `GET /FranchiseOrganizer/Health`; FT script injection verified; SG-3 and SG-6 skeleton checks pass | Sonnet (Opus reviews the harness) |
| 2 ✔ | Minimal two-series franchise: FranchiseStore v1, durable refs, ReferenceResolver, `series()` rule, one projected BoxSet, browse API (seasons and episodes, paged) | TEST_PLAN PoC-1…PoC-8 and SG-1, SG-2, SG-4, SG-5, SG-8 pass in the test instance. GATE 2 (production install) moved after the Phase 3 review (D-024) | Sonnet; Opus reviews data-integrity code |
| 3 ✔ | Reconciler (post-scan and events), missing-media reporting, export/import and backups, admin config page (dashboard `IHasWebPages`), uninstall cleanup | Rename, delete and restore scenarios pass (R-1…R-6, SG-4, SG-7). **Required before routine production use.** Then the targeted review, then **GATE 2: permission for a limited, supervised production install (D-024)** | Sonnet |
| 4 ✔ | **Flat and grouped section listing; virtual season name, number, order and hide overrides**; groups (virtual seasons and categories), `items()`, `specials()` and placement overrides, movies between episodes | Pokémon-style specials placed via overrides on synthetic data; F-1…F-4 pass | Sonnet |
| 5 ✔ | Multiple views per franchise, chronological and manual ordering, franchise next-item | Two views of one franchise, each with an independent order | Sonnet; Opus reviews ordering semantics |
| 6 | Web franchise browser (plugin route, posters, grouped **and flattened** season presentation, groups, resume, play buttons, continuous play queue) and standalone fallback page | Usable in jellyfin-web 12.4; degrades cleanly without FT | Sonnet |
| 7 | Pokémon validation on production (read-only to the library; writes only plugin JSON and BoxSets) | User acceptance | Sonnet; Opus for any data issue |
| 8 | `dateWindow()` rules; grouping by year, month, era, promotion, show and event type; WWE validation | Timeline pages of 50 render in under 300 ms at ≥3k items | Opus designs facets, Sonnet implements |
| 9 | Upgrade drill (12.x minor bump in the test instance), config migration tests, maintenance docs | Upgrade checklist is green | Sonnet |

## Deferred review findings (`CODE_REVIEW.md`, D-030)
| Finding | Work | When |
|---|---|---|
| L-2 (R-4) | Browse routes return 404 for newer-schema files; consider repairing only from admin routes and reconciliation | Phase 4 |
| M-3 | Re-read the document after collection writes and project once more if it changed | Phase 4 |
| M-5 | Verify writes against persisted state, once a suitable Jellyfin API is confirmed in source | Before routine use is recommended |
| L-3 | Cache resolutions for browse lists | Phase 4 or 6 |
| L-4 | Surface failed backup writes in the reconciliation status | Phase 4 |

**Moved earlier than in the brief:** WWE-scale performance was validated in Phase 0 (§8), and the rule-based design accounts for it from Phase 2 onwards.

## Phase 6 requirements recorded at the P5-G review (approved, not implemented)
- **Optional hiding of original items, per franchise.** Off by default. The switch and its state are stored separately from the franchise documents (plugin configuration), so turning it off or rolling back needs no schema change.
- **Presentation only, reversible.** Originals are filtered out of Jellyfin's own listings at presentation time; nothing is moved, renamed, copied or written, and unticking the option restores them immediately.
- **Efficient lookup.** A resolved-member lookup maintained by the reconciler (earlier L-3), not a resolution per listed item, and permission-aware: it never reveals a member to a user who cannot see it.
- **Fail open.** If the unified replacement cannot be shown (unreadable or newer-schema franchise, unresolved sources, switch off, error), the originals stay visible.
- **Unsupported schema for non-admins.** A newer-schema franchise answers a non-admin as if it did not exist (404) and exposes no internal configuration detail; administrators get the explanation (earlier L-2).

