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

> [!WARNING]
> **Feedarr 3.0 nécessite une installation neuve pour les utilisateurs de l'ancien moteur V1 (y compris l'ancienne image Docker stable). La migration sur place n'est pas prise en charge.** Désactivez les mises à jour automatiques, conservez intégralement votre ancien dossier de données et votre image, puis déployez V3 avec un nouveau dossier vide. Ne montez jamais le volume V1 dans V3. Les utilisateurs de la beta V2 doivent sauvegarder leurs données et vérifier la compatibilité avant de réutiliser leur volume.
>
> [Guide de transition](docs/upgrade-v3.fr.md)

## Fonctionnalités

- Agrégation de flux Torznab, Jackett et Prowlarr.
- Enrichissement des métadonnées et affiches (TMDB, TVmaze, Fanart, IGDB).
- Bibliothèque visuelle, recherche et filtres avancés.
- Intégrations Sonarr et Radarr.
- Moteur de matching V2 : identification des releases et sélection des métadonnées par catégorie.
- Authentification par compte administrateur et sessions web.
- Gestion des sources, sauvegardes chiffrées de configuration et maintenance historique.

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
    container_name: FEEDARR
    image: guizmos/feedarr:v3.0.0
    restart: unless-stopped
    environment:
      App__DataDir: /app/data

      # Optionnel — permissions des fichiers
      # PUID: "10001"
      # PGID: "10001"

      # Optionnel — chiffrement (conserver la même clé)
      # FEEDARR_MASTER_KEY: "${FEEDARR_MASTER_KEY}"

      # Optionnel — reverse proxy de confiance
      # Security__KnownProxies__0: "192.168.1.10"
      # Security__KnownNetworks__0: "192.168.1.0/24"

      # Optionnel — intégrations privées (SSRF)
      # App__Security__TrustedHosts__Prowlarr: "prowlarr:9696"
      # App__Security__TrustedHosts__Sonarr: "sonarr:8989"
      # App__Security__TrustedHosts__Radarr: "radarr:7878"
      # App__Security__TrustedHosts__Jackett: "jackett:9117"
      # App__Security__TrustedHosts__Seer: "seer:5055"
      # App__Security__TrustedNetworks__0: "10.50.0.0/24"

    volumes:
      # Nouveau dossier vide pour la transition V1 → V3.
      - ./data-v3:/app/data
    ports:
      - "8888:8080"
```

Seul `App__DataDir` est renseigné dans cet exemple pour rendre le chemin persistant explicite (valeur par défaut de l'image : `/app/data`). Aucune variable d'environnement supplémentaire n'est obligatoire pour un démarrage standard. Pour passer de V1 à V3, utilisez un nouveau dossier de données vide.

| Variable optionnelle | Utilisation |
| --- | --- |
| `PUID` / `PGID` | Identifiants du compte hôte ; défaut : 10001. |
| `FEEDARR_MASTER_KEY` | Clé de chiffrement personnalisée ; sinon une clé est conservée dans le volume. Ne changez pas cette valeur sur une installation existante sans procédure de migration. |
| `Security__KnownProxies__0` | IP exacte du reverse proxy de confiance. |
| `Security__KnownNetworks__0` | Réseau de proxies de confiance ; préférez une IP exacte. |
| `App__Security__TrustedHosts__<Nom>` | Autorise une intégration privée précise (hôte et port). |
| `App__Security__TrustedNetworks__0` | Autorise un sous-réseau privé RFC1918 ; moins restrictif. |

Utilisez un chemin absolu sur NAS/Portainer si nécessaire. Pour les secrets optionnels, fournissez les variables via un environnement sécurisé et ne publiez jamais leur valeur. Recréez le conteneur après modification des variables.

```bash
docker compose up -d
```

Ouvrez **http://localhost:8888** pour accéder à Feedarr (remplacez localhost par l'adresse du serveur si nécessaire). L'image inclut un contrôle de santé sur `/health`.

## Versions

| Image Docker | Usage |
| --- | --- |
| `guizmos/feedarr:latest` | Dernière version stable publiée |
| `guizmos/feedarr:beta` | Canal de test des prochaines évolutions |

Utilisez un volume distinct pour la beta. Pour quitter V1, suivez le [guide de transition](docs/upgrade-v3.fr.md).

[Notes de version 3.0.0](docs/release-3.0.0.fr.md) · [Versions GitHub](https://github.com/Guizmos/Feedarr/releases) · [Docker Hub](https://hub.docker.com/r/guizmos/feedarr/tags)

## Configuration et sécurité

L'authentification est obligatoire. Créez un compte administrateur si Feedarr le demande. Pour un accès distant, utilisez un reverse proxy HTTPS vers le port 8080 du conteneur (ou le port 8888 de l'hôte). Conservez le dossier de données complet, notamment les clés de chiffrement.

### Création du premier administrateur

Sur une installation neuve, créez le compte administrateur dans les cinq minutes suivant le démarrage du serveur. Si le délai expire, redémarrez le conteneur pour ouvrir une nouvelle fenêtre. Actualiser la page ne prolonge pas le délai. Aucun jeton ni variable d’environnement supplémentaire n’est nécessaire. Limitez l’accès aux personnes de confiance jusqu’à la création du compte : le délai ne permet pas d’authentifier le premier visiteur. Les administrateurs existants ne sont pas concernés.

### Intégrations Docker/LAN privées et protection SSRF

Les destinations privées sont bloquées par défaut. Autorisez uniquement les services nécessaires via `App__Security__TrustedHosts__<Nom>` avec un hôte et un port exacts. L'exemple Prowlarr dans la stack est facultatif. Recréez le conteneur après modification. Les téléchargements via les intégrations approuvées et les flux RSS directs suivent des politiques distinctes ; consultez le guide réseau.

- [Configuration réseau et limites SSRF](docs/network-security.fr.md)

## Développement

.NET 8 et Node.js 22. Cycle Git : [dev](https://github.com/Guizmos/Feedarr/tree/dev) → [beta](https://github.com/Guizmos/Feedarr/tree/beta) → [main](https://github.com/Guizmos/Feedarr/tree/main).

```bash
dotnet run --project src/Feedarr.Api/Feedarr.Api.csproj -p:BuildWeb=true
```

## Support et licence

[Signaler un problème](https://github.com/Guizmos/Feedarr/issues) · [Documentation](docs/) · [GNU GPL v3](LICENSE)
