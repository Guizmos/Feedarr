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
    image: guizmos/feedarr:latest
    container_name: FEEDARR
    restart: unless-stopped
    ports:
      - "8888:8080"
    environment:
      PUID: "10001"
      PGID: "10001"
      # App__Security__TrustedHosts__Prowlarr: "prowlarr:9696"
    volumes:
      - ./data:/app/data
```

Set `PUID` and `PGID` to your host account IDs (`id -u`, `id -g`). Replace `./data` with an absolute NAS path if needed. For existing installations, retain your current data mount and IDs.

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
