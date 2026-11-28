# Feedarr 3.0.0 — Une nouvelle génération de matching

Feedarr 3 introduit le moteur de matching V2, l’authentification par compte administrateur, les sauvegardes chiffrées de configuration et la maintenance historique.

> [!WARNING]
> **Feedarr 3.0 nécessite une installation neuve pour les utilisateurs de l'ancien moteur V1 (y compris l'ancienne image Docker stable). La migration sur place n'est pas prise en charge.** Désactivez les mises à jour automatiques, conservez intégralement votre ancien dossier de données et votre image, puis déployez V3 avec un nouveau dossier vide. Ne montez jamais le volume V1 dans V3. Les utilisateurs de la beta V2 doivent sauvegarder leurs données et vérifier la compatibilité avant de réutiliser leur volume.

## Nouveautés principales

- **Matching V2 :** reconnaissance contextuelle, classement des candidats et publication atomique des métadonnées pour les films, séries/émissions, animations, animés, jeux PC, audio, livres et BD. Meilleure prise en compte des suffixes, variantes de titres, années, saisons et épisodes. Les cas ambigus peuvent rester sans association ; les corrections manuelles sont protégées.
- **Métadonnées et affiches :** réutilisation des identités vérifiées et des stores compatibles, amélioration des fallbacks fournisseurs et cache borné des réponses. Diagnostics enrichis et outils de replay en lecture seule.
- **Authentification :** création initiale du compte administrateur à la place du Wizard, connexion web, sessions persistantes, mémorisation et déconnexion. Basic Auth reste disponible pour les API. Le mode HTTPS obligatoire est configurable ; utilisez HTTPS à distance.
- **Sauvegardes :** archives portables `.feedarr` chiffrées par mot de passe, aperçu et restauration transactionnelle. Elles contiennent la configuration et les secrets, pas la bibliothèque, les affiches ni l’état d’authentification.
- **Maintenance :** nettoyage historique borné, éviction des stores dérivés, protection des entités et rétention des logs techniques. Nettoyage automatique sur activation explicite ; les métriques SQLite distinguent l’espace réutilisable de l’espace réellement libéré.
- **Interface :** fiche release repensée, pagination et recherche améliorées, états vides simplifiés et accès plus direct au tracker.
- **Fiabilité :** stockage des affiches et déduplication plus sûrs, prévention des synchronisations concurrentes par source, gestion des délais HTTP, réduction des réécritures FTS et conservation des associations Arr connues lors des rafraîchissements partiels.
- **Sécurité et déploiement :** contrôles des URL sortantes, autorisations explicites des intégrations privées, traitement d’images avec SkiaSharp et publication Docker multiarchitecture contrôlée avec labels OCI.

## Initialisation sécurisée

Sur une installation neuve, créez le compte administrateur dans les cinq minutes suivant le démarrage du serveur. Si le délai expire, redémarrez le conteneur pour ouvrir une nouvelle fenêtre. Actualiser la page ne prolonge pas le délai. Aucun jeton ni variable d’environnement supplémentaire n’est nécessaire. Limitez l’accès aux personnes de confiance jusqu’à la création du compte : le délai ne permet pas d’authentifier le premier visiteur. Les administrateurs existants ne sont pas concernés.

## Transition depuis V1

Consultez le [guide de transition](upgrade-v3.fr.md). Reconfigurez les sources et intégrations sur une installation neuve. L'historique, les corrections manuelles et les anciennes releases ne sont pas importés. Les anciens formats de sauvegarde ne sont pas compatibles ; conservez le volume V1 complet.

Le candidat final est préparé sur `release/3.0.0`, depuis la beta `4a54251b9f08c6fd3ecc413d2bb96bfaecb4552b` validée par CI, publication Docker et fonctionnement sur FEEDARR-TEST. Il conserve le code V2 validé, intègre l’historique de `main` et la documentation actualisée de la PR #63. Le SHA exact du candidat et son résultat CI sont indiqués dans la PR de promotion vers `main`. La fusion et la publication stable restent soumises à validation finale.

La dernière image Docker `latest` avant V3 correspond à `v2.5.15` ; la dernière release GitHub est `v2.5.20`. Ces références ne doivent pas être confondues avec l’image de comparaison V1 `legacy-auth`. Le démarrage V3 refuse les schémas V1 incompatibles avant migration ou écriture dans leur volume, y compris avant les changements de permissions Docker. Les bases beta V2 compatibles restent acceptées, y compris lorsque leurs migrations administrateur sont en attente.

[Comparaison depuis la stable Docker](https://github.com/Guizmos/Feedarr/compare/v2.5.15...release/3.0.0) · [Comparaison depuis la release GitHub](https://github.com/Guizmos/Feedarr/compare/v2.5.20...release/3.0.0)
