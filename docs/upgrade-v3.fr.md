# Passer de Feedarr V1 à Feedarr 3.0

> [!WARNING]
> Une installation neuve est obligatoire pour les utilisateurs V1, y compris ceux de l'ancienne image Docker stable. La migration sur place n'est pas prise en charge. Ne montez jamais le dossier de données V1 dans V3.

## Conserver l'installation existante

1. Désactivez les mises à jour automatiques (dont Watchtower) du conteneur V1. Notez le digest de son image, son Compose, ses variables et ses chemins de volumes.
2. Arrêtez V1 et sauvegardez intégralement son dossier persistant de manière cohérente : base SQLite et éventuels WAL/SHM, affiches, clés et autres fichiers. Préservez les permissions, propriétaires et éventuelle clé externe.
3. Conservez l'ancienne image et épinglez-la par son digest enregistré si vous souhaitez continuer à utiliser V1. Ne supprimez pas le volume d'origine.

## Repartir de zéro avec V3

1. Après publication de V3, utilisez `guizmos/feedarr:v3.0.0` avec un **nouveau dossier de données vide**, par exemple `./data-v3:/app/data`. Utilisez un nom de conteneur et un port distincts si V1 reste en service.
2. Limitez l'accès à l'administrateur de confiance jusqu'à la création du premier compte. Utilisez HTTPS pour les accès distants et configurez le reverse proxy et les destinations nécessaires selon le [guide réseau](network-security.fr.md).
3. Reconfigurez les sources, fournisseurs et intégrations. Feedarr reconstruira sa bibliothèque à partir des flux disponibles ; les anciennes releases, corrections manuelles et activités ne seront pas transférées. Évitez les actions externes en double si les deux instances fonctionnent simultanément.
4. Vérifiez le démarrage, la santé, la connexion/déconnexion, les intégrations et les affiches avant d'exposer l'instance. Laissez le nettoyage historique automatique désactivé pendant la validation initiale.

Ne copiez pas la base V1, ses clés ou ses affiches dans le nouveau volume. Les anciennes variables de bootstrap/authentification et de déploiement expérimental du matching ne font pas partie du Compose V3 recommandé.

## Création du premier administrateur

Sur une installation neuve, créez le compte administrateur dans les cinq minutes suivant le démarrage du serveur. Si le délai expire, redémarrez le conteneur pour ouvrir une nouvelle fenêtre. Actualiser la page ne prolonge pas le délai. Aucun jeton ni variable d’environnement supplémentaire n’est nécessaire. Limitez l’accès aux personnes de confiance jusqu’à la création du compte : le délai ne permet pas d’authentifier le premier visiteur. Les administrateurs existants ne sont pas concernés.

## Sauvegardes de configuration et utilisateurs beta V2

La nouvelle archive chiffrée `.feedarr` contient les réglages, connexions et secrets, mais pas les releases, affiches, identifiants administrateur, sessions, politique de transport ni logs. Les anciens formats de sauvegarde complète ne sont pas pris en charge. Les utilisateurs V1 doivent reconfigurer V3.

Les utilisateurs beta V2 constituent un cas distinct : conservez une sauvegarde technique complète et cohérente, vérifiez que votre base est prise en charge par la version finale et testez sur une copie isolée avant de réutiliser le volume d'origine. La compatibilité de toutes les anciennes betas n'est pas garantie.

## Retour à V1

Arrêtez V3 puis redémarrez l'image V1 d'origine avec le volume V1 intact et son Compose initial. Si nécessaire, restaurez la sauvegarde V1 complète. Ne démarrez jamais V1 sur une base V3. Les changements effectués dans V3 ne seront pas transférés vers V1.

Réactivez les mises à jour automatiques uniquement lorsque vous êtes prêt pour le canal choisi.

## Image de comparaison V1

`guizmos/feedarr:legacy-auth` reste la référence de comparaison V1. Le workflow stable publie uniquement `latest`, `v3.0.0` et `3.0.0` ; il n’écrase pas `legacy-auth`. Son digest d’index enregistré est `sha256:46449b6f72d5b8cb5d977a10f5cfd1bc8de6345d6163b5ac08ce8312c47c1d0e`. Cette image ne porte pas de label OCI de révision prouvant sa source Git ; conservez le digest pour comparer V1 et V3.
