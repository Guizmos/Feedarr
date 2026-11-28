# Feedarr 3.0.0 — A new generation of release matching

Feedarr 3 brings the V2 matching engine, administrator authentication, encrypted configuration backups and historical maintenance to the self-hosted release dashboard.

## Highlights

- **Matching V2:** shared category-aware recognition, candidate ranking and atomic metadata publication for movies, series/programmes, animation, anime, PC games, audio, books and comics. Better handling of contextual suffixes, title variants, years, seasons and episodes. Ambiguous results can remain unmatched instead of forcing an identity; manual matches are protected.
- **Metadata and artwork:** verified identity reuse, compatible poster-store reuse, improved provider fallback and bounded response caching. More informative matching diagnostics and read-only replay tooling.
- **Authentication:** initial administrator creation replaces the old setup wizard; browser login, persistent sessions, remember-me and logout, with API Basic authentication retained. HTTPS-only access is configurable; use HTTPS for remote access.
- **Configuration backups:** password-encrypted portable `.feedarr` archives, preview and transactional restore. Backups cover configuration and secrets, not the library, posters or authentication state.
- **Maintenance:** bounded history cleanup, derived-store eviction, protected entities and technical-log retention. Automatic cleanup is opt-in; SQLite free-page metrics show reusable space, not necessarily reclaimed disk space.
- **Interface:** redesigned release details, library pagination and search improvements, improved empty states and more direct tracker navigation.
- **Reliability:** safer poster storage and deduplication, prevention of overlapping source syncs, improved HTTP timeout handling, fewer unnecessary SQLite FTS rewrites, and preservation of known Arr associations during partial refreshes.
- **Security and deployment:** hardened outbound URL handling, explicit private integration allowlists, image processing with SkiaSharp, and guarded multiarchitecture Docker publication with OCI provenance labels.

## Important changes for 2.x users

Read the [upgrade guide](upgrade-v3.md) before updating. Back up the entire persistent data directory, including encryption keys, before starting 3.0.0. The configuration backup feature is not a full disaster-recovery backup. Existing legacy setup/bootstrap and rollout options should not be carried over automatically. Maintenance remains disabled by default until explicitly enabled.

This draft describes the beta candidate at `caddac3`; final security and migration validation and release SHA confirmation are required before publication.

[Candidate comparison](https://github.com/Guizmos/Feedarr/compare/v2.5.20...caddac3c10383e5a8092e6c8db589b79e1816683)
