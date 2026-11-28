<p align="center">
  <img src="docs/screenshots/logo.png" alt="Feedarr" width="120" />
</p>

<h1 align="center">Feedarr</h1>

<p align="center">Agrégateur RSS auto-hébergé pour centraliser, enrichir et parcourir les releases de vos indexeurs.</p>

<p align="center"><a href="README.md">English</a> · Français</p>

<p align="center">
  <a href="https://github.com/Guizmos/Feedarr/actions/workflows/ci.yml"><img src="https://github.com/Guizmos/Feedarr/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI" /></a>
  <a href="https://github.com/Guizmos/Feedarr/releases"><img src="https://img.shields.io/github/v/release/Guizmos/Feedarr" alt="Release" /></a>
  <a href="https://hub.docker.com/r/guizmos/feedarr"><img src="https://img.shields.io/docker/pulls/guizmos/feedarr?logo=docker" alt="Docker pulls" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Guizmos/Feedarr" alt="License" /></a>
</p>

## Fonctionnalités

- Agrégation de flux Torznab, Jackett et Prowlarr.
- Enrichissement des métadonnées et affiches (TMDB, TVmaze, Fanart, IGDB).
- Bibliothèque visuelle, recherche et filtres avancés.
- Intégrations Sonarr et Radarr.
- Assistant de configuration, gestion des sources et sauvegarde/restauration.

## Captures d’écran

<table>
  <tr>
    <td><img src="docs/screenshots/library.png" width="320" alt="Bibliothèque" /></td>
    <td><img src="docs/screenshots/details_modal.png" width="320" alt="Détails" /></td>
    <td><img src="docs/screenshots/providers.png" width="320" alt="Providers" /></td>
  </tr>
</table>

## Installation

Docker Compose ou Portainer, avec un conteneur unique :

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

Adaptez `PUID` et `PGID` aux identifiants de votre compte hôte (`id -u`, `id -g`). `./data` peut être remplacé par un chemin absolu sur votre NAS. Pour une installation existante, conservez votre volume et vos identifiants actuels.

```bash
docker compose up -d
```

Ouvrez **http://localhost:8888** pour commencer la configuration (remplacez localhost par l'adresse du serveur si nécessaire). L'image inclut un contrôle de santé sur `/health`.

## Versions

| Image Docker | Usage |
| --- | --- |
| `guizmos/feedarr:latest` | Dernière version stable publiée |
| `guizmos/feedarr:beta` | Version de test — moteur de matching V2 |

Le moteur V2 est en validation. Les publications Docker sont temporairement suspendues ; les images existantes restent disponibles. Utilisez un volume distinct pour la beta et sauvegardez vos données avant toute mise à niveau. Un retour à V1 ne garantit pas la compatibilité SQLite.

[Versions GitHub](https://github.com/Guizmos/Feedarr/releases) · [Docker Hub](https://hub.docker.com/r/guizmos/feedarr/tags)

## Configuration et sécurité

Utilisez l'assistant au premier lancement. Pour un accès distant, activez l'authentification et utilisez un reverse proxy HTTPS vers le port 8080 du conteneur (ou le port 8888 de l'hôte). Conservez le dossier de données complet, notamment les clés de chiffrement.

### Intégrations Docker/LAN privées et protection SSRF

Les destinations privées sont bloquées par défaut. Autorisez uniquement les services nécessaires via `App__Security__TrustedHosts__<Nom>` avec un hôte et un port exacts. L'exemple Prowlarr dans la stack est facultatif. Recréez le conteneur après modification. Les exceptions ne s'appliquent pas aux téléchargements de torrents privés.

- [Guide de configuration](docs/configuration-wizard.fr.md)
- [Configuration réseau et limites SSRF](docs/network-security.fr.md)

## Développement

.NET 8 et Node.js 22. Cycle Git : [dev](https://github.com/Guizmos/Feedarr/tree/dev) → [beta](https://github.com/Guizmos/Feedarr/tree/beta) → [main](https://github.com/Guizmos/Feedarr/tree/main).

```bash
dotnet run --project src/Feedarr.Api/Feedarr.Api.csproj -p:BuildWeb=true
```

## Support et licence

[Signaler un problème](https://github.com/Guizmos/Feedarr/issues) · [Documentation](docs/) · [GNU GPL v3](LICENSE)
