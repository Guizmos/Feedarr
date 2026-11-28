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

> [!WARNING]
> **Feedarr 3.0 requires a fresh installation for users of the legacy V1 engine (including the previous stable Docker image). In-place migration is not supported.** Disable automatic updates, preserve your entire old data directory and image, and deploy V3 with a new, empty data directory. Never point V3 at your V1 volume. Existing V2 beta users should back up their data and check compatibility before reusing their volume.
>
> [Transition guide](docs/upgrade-v3.md)

## Features

- Aggregate Torznab feeds from Jackett and Prowlarr.
- Metadata and artwork enrichment (TMDB, TVmaze, Fanart, IGDB).
- Visual library, search and advanced filters.
- Sonarr and Radarr integrations.
- V2 matching engine: category-aware release identification and metadata selection.
- Administrator authentication and web sessions.
- Source management, encrypted configuration backups and historical maintenance.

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

    volumes:
      # New empty directory when moving from V1 to V3.
      - ./data-v3:/app/data
    ports:
      - "8888:8080"
```

Only `App__DataDir` is set here to make the persistent path explicit (image default: `/app/data`). No additional environment variable is required for a standard startup. When moving from V1 to V3, use a new, empty data directory.

| Optional variable | Purpose |
| --- | --- |
| `PUID` / `PGID` | Host account IDs; default: 10001. |
| `FEEDARR_MASTER_KEY` | Custom encryption key; otherwise a key is retained in the data volume. Do not change it on an existing installation without a migration procedure. |
| `Security__KnownProxies__0` | Exact IP of a trusted reverse proxy. |
| `Security__KnownNetworks__0` | Trusted proxy subnet; prefer an exact IP. |
| `App__Security__TrustedHosts__<Name>` | Allows a specific private integration (host and port). |
| `App__Security__TrustedNetworks__0` | Allows a private RFC1918 subnet; less restrictive. |

Use an absolute path on NAS/Portainer if necessary. Supply optional secrets through a secure environment and never publish their values. Recreate the container after changing environment variables.

```bash
docker compose up -d
```

Open **http://localhost:8888** to access Feedarr (use your server address for remote access). The image includes a health check at `/health`.

## Releases

| Docker image | Purpose |
| --- | --- |
| `guizmos/feedarr:latest` | Latest published stable release |
| `guizmos/feedarr:beta` | Test channel for upcoming changes |

Use a separate data volume for beta. To move from V1, follow the [transition guide](docs/upgrade-v3.md).

[3.0.0 release notes](docs/release-3.0.0.md) · [GitHub releases](https://github.com/Guizmos/Feedarr/releases) · [Docker Hub](https://hub.docker.com/r/guizmos/feedarr/tags)

## Configuration and security

Authentication is mandatory. Create an administrator account if prompted. For remote access, use an HTTPS reverse proxy to container port 8080 (or host port 8888). Preserve the entire data directory, including encryption keys.

### First administrator

On a fresh installation, create the administrator within five minutes of the server starting. If the window expires, restart the container to reopen it. Refreshing the page does not extend the deadline. No initialization token or additional environment variable is required. Keep the instance inaccessible to untrusted users until the account is created; the time limit does not authenticate the first visitor. Existing administrators are unaffected.

### Private Docker/LAN integrations and SSRF

Private destinations are blocked by default. Allow only required services using `App__Security__TrustedHosts__<Name>` with an exact host and port. The Prowlarr example in Compose is optional. Recreate the container after environment changes. Downloads through trusted integrations and direct RSS feeds follow different policies; see the network guide.

- [Network security and SSRF limitations](docs/network-security.md)

## Development

.NET 8 and Node.js 22. Git workflow: [dev](https://github.com/Guizmos/Feedarr/tree/dev) → [beta](https://github.com/Guizmos/Feedarr/tree/beta) → [main](https://github.com/Guizmos/Feedarr/tree/main).

```bash
dotnet run --project src/Feedarr.Api/Feedarr.Api.csproj -p:BuildWeb=true
```

## Support and license

[Report an issue](https://github.com/Guizmos/Feedarr/issues) · [Documentation](docs/) · [GNU GPL v3](LICENSE)
