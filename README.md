<p align="center">
  <img src="docs/screenshots/logo.png" alt="Feedarr" width="120" />
</p>

<h1 align="center">Feedarr</h1>

<p align="center">Self-hosted RSS dashboard to aggregate, enrich and browse releases from your indexers.</p>

<p align="center">English · <a href="README.fr.md">Français</a></p>

<p align="center">
  <a href="https://github.com/Guizmos/Feedarr/actions/workflows/ci.yml"><img src="https://github.com/Guizmos/Feedarr/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI" /></a>
  <a href="https://github.com/Guizmos/Feedarr/releases"><img src="https://img.shields.io/github/v/release/Guizmos/Feedarr" alt="Release" /></a>
  <a href="https://hub.docker.com/r/guizmos/feedarr"><img src="https://img.shields.io/docker/pulls/guizmos/feedarr?logo=docker" alt="Docker pulls" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Guizmos/Feedarr" alt="License" /></a>
</p>

## Features

- Aggregate Torznab feeds from Jackett and Prowlarr.
- Metadata and artwork enrichment (TMDB, TVmaze, Fanart, IGDB).
- Visual library, search and advanced filters.
- Sonarr and Radarr integrations.
- Setup wizard, source management, backup and restore.

## Screenshots

<table>
  <tr>
    <td><img src="docs/screenshots/library.png" width="320" alt="Library" /></td>
    <td><img src="docs/screenshots/details_modal.png" width="320" alt="Release details" /></td>
    <td><img src="docs/screenshots/providers.png" width="320" alt="Providers" /></td>
  </tr>
</table>

## Installation

Docker Compose or Portainer, using a single container:

```yaml
services:
  feedarr:
    container_name: FEEDARR
    image: guizmos/feedarr:latest
    restart: unless-stopped
    environment:
      App__DataDir: /app/data

      # Optional — file ownership
      # PUID: "10001"
      # PGID: "10001"

      # Optional — encryption (keep the same key)
      # FEEDARR_MASTER_KEY: "${FEEDARR_MASTER_KEY}"

      # Optional — trusted reverse proxy
      # Security__KnownProxies__0: "192.168.1.10"
      # Security__KnownNetworks__0: "192.168.1.0/24"

      # Optional — private integrations (SSRF)
      # App__Security__TrustedHosts__Prowlarr: "prowlarr:9696"
      # App__Security__TrustedHosts__Sonarr: "sonarr:8989"
      # App__Security__TrustedHosts__Radarr: "radarr:7878"
      # App__Security__TrustedHosts__Jackett: "jackett:9117"
      # App__Security__TrustedHosts__Seer: "seer:5055"
      # App__Security__TrustedNetworks__0: "10.50.0.0/24"

      # Legacy authentication only (V1)
      # FEEDARR_BOOTSTRAP_SECRET: "${FEEDARR_BOOTSTRAP_SECRET}"
      # Security__TrustedReverseProxyTls: "true"
      # Security__RequireHttpsForBasicAuth: "true"
    volumes:
      - ./data:/app/data
    ports:
      - "8888:8080"
```

Only `App__DataDir` is set here to make the persistent path explicit (image default: `/app/data`). No additional environment variable is required for a standard startup. Retain your existing data volume when upgrading.

| Optional variable | Purpose |
| --- | --- |
| `PUID` / `PGID` | Host account IDs; default: 10001. |
| `FEEDARR_MASTER_KEY` | Custom encryption key; otherwise a key is retained in the data volume. Do not change it on an existing installation without a migration procedure. |
| `Security__KnownProxies__0` | Exact IP of a trusted reverse proxy. |
| `Security__KnownNetworks__0` | Trusted proxy subnet; prefer an exact IP. |
| `App__Security__TrustedHosts__<Name>` | Allows a specific private integration (host and port). |
| `App__Security__TrustedNetworks__0` | Allows a private RFC1918 subnet; less restrictive. |
| `FEEDARR_BOOTSTRAP_SECRET` | Legacy V1 authentication bootstrap secret. |
| `Security__TrustedReverseProxyTls` | Legacy V1 TLS option; only with an explicitly trusted proxy. |
| `Security__RequireHttpsForBasicAuth` | Legacy V1 Basic Auth HTTPS requirement (default: true in main configuration). |

Do not automatically carry legacy V1 authentication options into beta: V2 transport policy is configured in the application. The older experimental `App__MatchingV2MoviesEnabled` and `App__MatchingV2MoviesMinReleaseId` variables are omitted from the recommended Compose example because their support has not been confirmed in the current beta engine.

Use an absolute path on NAS/Portainer if necessary. Supply optional secrets through a secure environment and never publish their values. Recreate the container after changing environment variables.

```bash
docker compose up -d
```

Open **http://localhost:8888** to begin setup (use your server address for remote access). The image includes a health check at `/health`.

## Releases

| Docker image | Purpose |
| --- | --- |
| `guizmos/feedarr:latest` | Latest published stable release |
| `guizmos/feedarr:beta` | Test channel — V2 matching engine |

The V2 engine is undergoing validation. Docker publishing is temporarily paused; existing images remain available. Use a separate data volume for beta and back up your data before upgrading. Rolling back to V1 does not guarantee SQLite compatibility.

[GitHub releases](https://github.com/Guizmos/Feedarr/releases) · [Docker Hub](https://hub.docker.com/r/guizmos/feedarr/tags)

## Configuration and security

Complete the first-run wizard. For remote access, enable authentication and use an HTTPS reverse proxy to container port 8080 (or host port 8888). Preserve the entire data directory, including encryption keys.

### Private Docker/LAN integrations and SSRF

Private destinations are blocked by default. Allow only required services using `App__Security__TrustedHosts__<Name>` with an exact host and port. The Prowlarr example in Compose is optional. Recreate the container after environment changes. These exceptions do not apply to private torrent downloads.

- [Configuration guide](docs/configuration-wizard.md)
- [Network security and SSRF limitations](docs/network-security.md)

## Development

.NET 8 and Node.js 22. Git workflow: [dev](https://github.com/Guizmos/Feedarr/tree/dev) → [beta](https://github.com/Guizmos/Feedarr/tree/beta) → [main](https://github.com/Guizmos/Feedarr/tree/main).

```bash
dotnet run --project src/Feedarr.Api/Feedarr.Api.csproj -p:BuildWeb=true
```

## Support and license

[Report an issue](https://github.com/Guizmos/Feedarr/issues) · [Documentation](docs/) · [GNU GPL v3](LICENSE)
