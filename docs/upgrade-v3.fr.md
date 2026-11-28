# Migration de Feedarr 2.x vers 3.0.0

> Brouillon — les tests de migration finaux et la validation de la publication restent à effectuer. Ce guide ne certifie pas la compatibilité de toutes les installations 2.x.

## Avant la mise à niveau

1. Suspendre les mises à jour automatiques du conteneur pendant la migration. Noter le digest de l'image actuelle, le Compose, les variables et les chemins des volumes.
2. Arrêter Feedarr et copier de façon cohérente l'intégralité du dossier persistant (base SQLite, éventuels fichiers WAL/SHM, affiches, clés et autres fichiers). Conserver l'ancienne image. Préserver les permissions, propriétaires et éventuelle clé de chiffrement externe.
3. Tester la 3.0.0 sur une copie isolée avec nom de conteneur, port et volume distincts. Éviter les synchronisations et actions externes en double depuis l'instance de test.
4. Consulter le [guide réseau](network-security.fr.md). Conserver les IP réelles des reverse proxies de confiance et les destinations privées nécessaires. Utiliser HTTPS pour les accès distants.

## Authentification et configuration

Feedarr 3 utilise un compte administrateur et des sessions web. Si un compte initial est demandé, le créer depuis une connexion de confiance avant d'exposer le service. Vérifier la connexion, la déconnexion, la PWA et les clients API utilisant Basic Auth. Vérifier la politique HTTPS dans les paramètres de sécurité.

Les anciennes variables `FEEDARR_BOOTSTRAP_SECRET`, `Security__TrustedReverseProxyTls`, `Security__RequireHttpsForBasicAuth` et les options expérimentales de déploiement progressif du matching ne font pas partie de la stack 3.0 recommandée. Conserver l'ancien Compose pour le rollback. Le moteur de matching V2 est utilisé par défaut.

L'archive de configuration chiffrée (`.feedarr`) **n'est pas une sauvegarde complète**. Elle contient les réglages, connexions et secrets, mais pas les releases, entités, affiches, identifiants administrateur, sessions, politique de transport ni logs. Les anciens formats de sauvegarde complète ne sont pas pris en charge par la nouvelle restauration de configuration. Ne pas remplacer une copie cohérente du volume par une restauration de configuration.

## Mise à niveau

Après publication officielle et validation de la migration isolée, utiliser le tag explicite `guizmos/feedarr:v3.0.0`, conserver le volume persistant initial et recréer le conteneur. Contrôler les logs de démarrage, la santé, l'accès administrateur, les intégrations, la bibliothèque et les affiches. Comparer les compteurs et un échantillon de correspondances manuelles avec la copie initiale. Laisser le nettoyage automatique historique et l'éviction des stores dérivés désactivés pendant la validation.

## Retour arrière

Arrêter le nouveau conteneur. Restaurer l'intégralité du dossier de données antérieur dans une destination propre, rétablir l'ancien Compose et redémarrer l'image précédente par son digest enregistré. Ne pas démarrer une image 2.x sur une base migrée, ni mélanger les fichiers SQLite anciens et nouveaux. Les modifications réalisées depuis la sauvegarde ne seront pas conservées par ce retour arrière.

Réactiver les mises à jour automatiques seulement après validation.
