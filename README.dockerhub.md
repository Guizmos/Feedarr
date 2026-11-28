# Feedarr

Self-hosted RSS release dashboard for Torznab, Jackett and Prowlarr. Aggregate releases, identify media using the V2 matching engine, browse artwork and metadata, and integrate with Sonarr and Radarr.

## ⚠️ Important — Feedarr 3.0

**Feedarr 3.0 requires a fresh installation for users of the legacy V1 engine (including the previous stable Docker image). In-place migration is not supported.** Disable automatic updates, preserve your entire old data directory and image, and deploy V3 with a new, empty data directory. Never point V3 at your V1 volume. Existing V2 beta users should back up their data and check compatibility before reusing their volume.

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
      # New empty directory when moving from V1 to V3.
      - ./data-v3:/app/data
    ports:
      - "8888:8080"
```

Run `docker compose up -d` and open http://localhost:8888 (or your server address). Use a dedicated persistent volume; adapt the host path and optional UID/GID to your deployment. Create an administrator if prompted. For remote access, use an HTTPS reverse proxy and explicitly trust only the actual proxy and required integration destinations.

On a fresh installation, create the administrator within five minutes of the server starting. If the window expires, restart the container to reopen it. Refreshing the page does not extend the deadline. No initialization token or additional environment variable is required. Keep the instance inaccessible to untrusted users until the account is created; the time limit does not authenticate the first visitor. Existing administrators are unaffected.

## Image tags

| Tag | Channel |
| --- | --- |
| `latest` | Latest stable release |
| `v3.0.0` | Version-pinned stable image |
| `beta` | Test channel |

Images target Linux amd64 and arm64. Use a separate data volume for beta.

Legacy settings must be configured again. Old releases, manual matches and history are not imported. Encrypted configuration archives do not include the library or artwork. See the transition guide.

[GitHub](https://github.com/Guizmos/Feedarr) · [Transition guide](https://github.com/Guizmos/Feedarr/blob/main/docs/upgrade-v3.md) · [Network security](https://github.com/Guizmos/Feedarr/blob/main/docs/network-security.md) · [Issues](https://github.com/Guizmos/Feedarr/issues)
