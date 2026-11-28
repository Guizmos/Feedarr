# Feedarr 3.0.0 — A new generation of release matching

Feedarr 3 brings the V2 matching engine, administrator authentication, encrypted configuration backups and historical maintenance to the self-hosted release dashboard.

> [!WARNING]
> **Feedarr 3.0 requires a fresh installation for users of the legacy V1 engine (including the previous stable Docker image). In-place migration is not supported.** Disable automatic updates, preserve your entire old data directory and image, and deploy V3 with a new, empty data directory. Never point V3 at your V1 volume. Existing V2 beta users should back up their data and check compatibility before reusing their volume.

## Highlights

- **Matching V2:** shared category-aware recognition, candidate ranking and atomic metadata publication for movies, series/programmes, animation, anime, PC games, audio, books and comics. Better handling of contextual suffixes, title variants, years, seasons and episodes. Ambiguous results can remain unmatched instead of forcing an identity; manual matches are protected.
- **Metadata and artwork:** verified identity reuse, compatible poster-store reuse, improved provider fallback and bounded response caching. More informative matching diagnostics and read-only replay tooling.
- **Authentication:** initial administrator creation replaces the old setup wizard; browser login, persistent sessions, remember-me and logout, with API Basic authentication retained. HTTPS-only access is configurable; use HTTPS for remote access.
- **Configuration backups:** password-encrypted portable `.feedarr` archives, preview and transactional restore. Backups cover configuration and secrets, not the library, posters or authentication state.
- **Maintenance:** bounded history cleanup, derived-store eviction, protected entities and technical-log retention. Automatic cleanup is opt-in; SQLite free-page metrics show reusable space, not necessarily reclaimed disk space.
- **Interface:** redesigned release details, library pagination and search improvements, improved empty states and more direct tracker navigation.
- **Reliability:** safer poster storage and deduplication, prevention of overlapping source syncs, improved HTTP timeout handling, fewer unnecessary SQLite FTS rewrites, and preservation of known Arr associations during partial refreshes.
- **Security and deployment:** hardened outbound URL handling, explicit private integration allowlists, image processing with SkiaSharp, and guarded multiarchitecture Docker publication with OCI provenance labels.

## Time-limited initialization

On a fresh installation, create the administrator within five minutes of the server starting. If the window expires, restart the container to reopen it. Refreshing the page does not extend the deadline. No initialization token or additional environment variable is required. Keep the instance inaccessible to untrusted users until the account is created; the time limit does not authenticate the first visitor. Existing administrators are unaffected.

## Moving from V1

Read the [transition guide](upgrade-v3.md). Configure sources and integrations again on a fresh installation. History, manual matches and old releases are not imported. Legacy backup formats are unsupported; preserve the complete V1 volume.

The final candidate is prepared on `release/3.0.0`, from beta `4a54251b9f08c6fd3ecc413d2bb96bfaecb4552b`, validated by CI, Docker publication and operation on FEEDARR-TEST. It preserves the validated V2 code, integrates `main` history and includes the updated documentation from PR #63. The exact candidate SHA and its CI result are recorded in the promotion PR targeting `main`. Merge and stable publication still require final approval.

The last Docker `latest` image before V3 corresponds to `v2.5.15`; the last GitHub release is `v2.5.20`. Neither should be confused with the V1 comparison image `legacy-auth`. V3 refuses incompatible V1 schemas before migrations or data-volume writes, including Docker permission changes. Compatible V2 beta databases remain supported, including those with pending administrator migrations.

[Compare against the Docker stable](https://github.com/Guizmos/Feedarr/compare/v2.5.15...release/3.0.0) · [Compare against the GitHub release](https://github.com/Guizmos/Feedarr/compare/v2.5.20...release/3.0.0)
