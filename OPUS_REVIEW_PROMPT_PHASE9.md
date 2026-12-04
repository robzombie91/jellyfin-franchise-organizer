# Opus review prompt: Phase 9 design (copy and paste into a separate Opus 5.5 session; do not run automatically)

You are reviewing a design, not code. Repo: the repository root (Jellyfin Franchise Organizer plugin, C#/net10.0, Jellyfin 12.4, personal use, closed beta). Read first: CLAUDE.md (hard restrictions), PHASE_9_DESIGN.md sections 4, 5, 9, 13, then PHASE_9_0B_REPORT.md. Do not implement, build, or touch any server. Findings must be tagged [SRC]/[RUN]/[DOC]/[HYP] and cite files/lines.

Review and report PASS / CHANGE-REQUIRED / RISK for each:
1. **settings.json additions** (sort name, member artwork reference, any new Presentation fields): additive schema, defaults, validation, size bounds, unknown-field tolerance, effect on the atomic-write path.
2. **Config compatibility and migration/rollback**: 0.3.2.2 reading a newer file (does it drop or reject new fields? does a later save by 0.3.2.2 destroy them?), version stamps, backup before migrate, rollback to 0.3.2.2 without data loss for franchises, views, overrides.
3. **Draft preview endpoint** (server-side, uses TimelineEngine on an unsaved draft): authorization (admin only vs user), input validation, ItemId ownership/visibility checks, guarantee it never persists, resource limits (max nodes, max entries, payload size, timeout, concurrency/rate), DoS via large drafts, information disclosure through items the caller cannot see (note the known limitation that Jellyfin ignores library restriction on Ids lookups).
4. **Permission boundaries**: admin routes vs user routes after the changes; API-key vs user-session behaviour; per-user library restrictions in the new inline episode browser and artwork picks.
5. **ETag concurrency**: multi-tab and multi-admin editing, draft re-apply after 412, preview against a stale ETag, the order editor's undo/redo and unsaved state vs server revision, partial-failure semantics when a multi-node edit fails halfway (Move/Anchor sequences).
6. **Artwork references**: member item id + image type stored in settings; behaviour when the member is deleted/renamed (item IDs change on rename, I1-I3, BoxSet links drop, I5), orphan handling, no copying or writing of images, no media-directory writes, how the card image is served without custom BaseItem types or DB access.
7. **Future batch operations**: whether deferring the batch endpoint now leaves a compatible path (idempotency, per-item results, ETag per batch), and whether the picker's multi-add via single writes is safe under failure.
8. **Community template security (Phase 9.5)**: template format (data only, no code, no paths, no URLs fetched), import validation, size limits, schema allow-list, prototype-pollution/ID spoofing, no library data leaving the server, signing or provenance, how matching templates to the local library avoids leaking titles.
9. **Front-end**: use of localStorage sort-state reading, File Transformation injection, XSS handling for franchise names/descriptions/filenames in the diagnostics table, CSP implications, no new dependencies.
10. Anything in CLAUDE.md "Hard restrictions" the design might violate.

Output: a table of findings ranked by severity with a recommended design change for each, then a short list of questions you cannot answer from the repo. Keep it under 1,500 words. Do not propose features beyond the approved Phase 9 list.
