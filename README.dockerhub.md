# Feedarr

Self-hosted RSS release dashboard for Torznab, Jackett and Prowlarr. Aggregate releases, identify media using the V2 matching engine, browse artwork and metadata, and integrate with Sonarr and Radarr.

## Quick start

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
      - ./data:/app/data
    ports:
      - "8888:8080"
```

Run `docker compose up -d` and open http://localhost:8888 (or your server address). Use a dedicated persistent volume; adapt the host path and optional UID/GID to your deployment. Create an administrator if prompted. For remote access, use an HTTPS reverse proxy and explicitly trust only the actual proxy and required integration destinations.

## Image tags

| Tag | Channel |
| --- | --- |
| `latest` | Latest stable release |
| `v3.0.0` | Version-pinned stable image |
| `beta` | Test channel |

Images target Linux amd64 and arm64. Use a separate data volume for beta.

**Upgrading from 2.x?** Back up the entire persistent data directory, including encryption keys, before updating. Encrypted configuration archives do not include the library or artwork. See the migration guide before upgrading.

[GitHub](https://github.com/Guizmos/Feedarr) · [Upgrade guide](https://github.com/Guizmos/Feedarr/blob/main/docs/upgrade-v3.md) · [Network security](https://github.com/Guizmos/Feedarr/blob/main/docs/network-security.md) · [Issues](https://github.com/Guizmos/Feedarr/issues)
