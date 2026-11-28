# A5 — Exploitation SQLite, logs et interface Maintenance

Base : `dev`, HEAD `0dea415`. A1–A4 conservés. Aucun changement du matching V2 P7,
P4/P6A ; aucune éviction de métadonnées ou d'image originale à plat, purge de
`legacy_unknown`/`poster_matches`, activation NAS, VACUUM, commit ou push.

## Rétention des logs techniques

La maintenance A3 a une quatrième phase, sans nouveau worker : au plus **500 lignes
examinées** par cycle, transactions de **50** et revalidation immédiate avant DELETE.
Le curseur `AfterLog` réutilise la ligne opérationnelle A3. Les phases tournent après
succès ou interruption ; un préfixe de traces protégées n'empêche pas la progression.
Le budget coopératif total reste 30 secondes, 100 entités et 500 candidats physiques.

`technicalLogRetentionDays` vaut **90** par défaut, configurable de 1 à 3650 jours.
La suppression réelle suit l'opt-in de purge A3, toujours false par défaut.

Seuls les producteurs identifiés de synchronisation écrivent le marqueur versionné
`retentionClass: technical-sync-v1`, sans changer le message ou les champs JSON
existants. La famille d'événement doit être `sync`, avec une source connue et un
niveau reconnu. Les autres événements, logs historiques non marqués, JSON atypiques,
colonnes inconnues non vides et références métier sont conservés. Les mentions
manuelles/corrections/override/renommage sont conservées même en présence du marqueur.
Aucun backfill ne transforme les anciens événements en techniques démontrés.

Les CSV Retro Fetch et journaux de conteneurs ne sont pas classifiés ni effacés par
cette nouvelle rétention. Les commandes historiques de purge manuelle globale sont
également distinctes : la maintenance automatique ne les invoque jamais. Ne pas
annoncer une rétention universelle des logs ou une taille maximale absolue : les
traces durables restent conservées et un débit entrant supérieur au débit de
traitement peut créer un retard. Le test long terme élimine un historique synthétique
de 3 200 événements techniques sur huit années en conservant 80 traces durables.

Le dry-run manuel existant inclut un aperçu des 500 premières lignes de logs, selon
la durée configurée. Cet aperçu ne supprime aucun log et n'avance aucun curseur.
Le nettoyage manuel historique des entités/posters ne devient pas une purge de logs.

## SQLite et migration 0066

Le statut expose `pageCount`, `pageSize`, `freelistCount`, `reusableBytes`, tailles
physiques BDD/WAL et mode journal via une connexion read-only. Les octets réutilisables
sont `freelist_count * page_size`, pas une promesse d'espace rendu au filesystem.
Les mesures des fichiers et celles des pages sont proches dans le temps, sans être
un snapshot global du disque. Aucun checkpoint forcé ni VACUUM automatique ajouté.

Avant préparation de la migration, un test ciblé sur **10 000 releases et 10 000
entités** a comparé la requête réelle de GC `COLLATE NOCASE IN (...) UNION ...` :

- avant : `SCAN releases`, `SCAN media_entities` ;
- après : `SEARCH ... USING COVERING INDEX ... (poster_store_dir=?)` sur les deux ;
- le tri temporaire de l'UNION reste présent ; aucun gain de latence NAS chiffré
  n'est revendiqué.

La migration additive **0066_store_lookup_nocase_indexes.sql** ajoute seulement :
`idx_releases_store_nocase` et `idx_media_entities_store_nocase`, chacun sur
`poster_store_dir COLLATE NOCASE`. Pas de réécriture métier, unicité ou classification.
Le bénéfice justifie deux index proportionnels au nombre de lignes, avec un coût
additionnel de stockage/écriture et de construction au prochain démarrage déployé.
La justification a précédé leur application aux fixtures. Aucune base de production
n'a été migrée pendant ce lot.

Les fenêtres entités/logs utilisent déjà la clé primaire `id > curseur ORDER BY id`.
Aucun nouvel index de TTL des logs n'est nécessaire pour ce parcours borné.

## Interface

La page Maintenance existante affiche, sans mode avancé requis :

- état enregistré et dernier/prochain passage ; simulation ou purge, durée, compteurs
  de candidats/éligibles/suppressions, évictions A4, protections, reports et erreurs ;
- pages SQLite, pages libres, taille de page, BDD/WAL et espace réutilisable expliqué ;
- deux opt-in distincts, false par défaut, chacun confirmé puis enregistré avec le
  bouton existant ; durée de conservation des logs et validation 1–3650 ;
- le dry-run historique existant, avec aperçu des logs et candidats de stores dérivés.

Les autorisations ne sont ni copiées comme chaînes truthy ni perdues lors de la
normalisation/sauvegarde des autres réglages. Un chargement échoué interdit l'écriture
à partir de valeurs par défaut. Une activation API exige le header explicite :

`X-Feedarr-Confirm-Maintenance: ENABLE_AUTOMATIC_HISTORY_MAINTENANCE`

Ce header est envoyé après confirmation de l'utilisateur et n'est jamais persisté.
Le serveur vérifie atomiquement la transition false→true sous transaction SQLite ;
un formulaire périmé ne peut réactiver une autorisation remise à zéro sans confirmation.
L'enregistrement de valeurs déjà actives et la désactivation ne demandent pas ce header.
Cette exigence complète les exemples d'activation API A3/A4 antérieurs.

Les cartes, contrôles et tokens de thème existants sont réutilisés. La grille de
métriques est fluide et les libellés longs peuvent revenir à la ligne. Les tests de
rendu/états ne constituent pas une campagne visuelle multi-navigateurs.

## Coût des répertoires

Pas de refonte du parcours A3. La sélection ordonnée retient une fenêtre bornée,
mais parcourt toujours O(n) noms, avec vérification d'annulation pour chaque nom.
Le rapport ajoute `directoryNamesEnumerated` et `directoryEnumerationMs` pour rendre
ce coût visible sur NAS. Un test de 1 000 noms confirme 250 candidats de fichiers
inspectés, aucune suppression en simulation. Les validations de sources A4 partagent
le plafond physique de 500. Les appels système/SQLite bloqués restent non préemptifs.

## Sauvegarde applicative et remise en simulation

L'archive `.feedarr` conserve exclusivement les paramètres/connexions et leurs secrets.
Les clés `history_maintenance_cursor` et `history_maintenance_report` ne sont ni
exportées ni importées ; l'état opérationnel de la cible reste celui de la cible.
Après restauration, les deux autorisations automatiques sont **forcées à false**,
même si elles étaient actives dans l'archive ou la cible. La durée des logs est
restaurée comme paramètre, sans autoriser une suppression. Le worker relit les
réglages sous le coordinateur exclusif pour fermer la course avec cette remise à zéro.

Les tests vérifient les clés absentes de l'archive, les curseurs de cible inchangés,
les deux opt-in désactivés et l'absence de suppression après changement concurrent.

## Sauvegarde technique cohérente et rollback — procédure non exécutée

L'archive de paramètres ne remplace pas cette sauvegarde de données métier.

1. Préparer un emplacement privé et vide, noter version/digest de l'application,
   chemins montés, propriétaire/permissions et emplacement réel du trousseau de
   chiffrement/Data Protection. Conserver aussi la configuration de déploiement.
2. Pour les nouvelles sauvegardes, désactiver les deux opt-in via Maintenance et
   enregistrer. Vérifier leur valeur false avec les diagnostics read-only ci-dessous.
3. Arrêter proprement Feedarr et **tous** les autres writers de ces données ; vérifier
   l'arrêt effectif. Ne pas utiliser une simple copie du `.db` ouvert : une sauvegarde
   SQLite en ligne seule ne synchronise pas les fichiers posters avec le même instant.
4. Sans redémarrer entre les copies, copier l'ensemble du répertoire de données,
   incluant la BDD, les éventuels sidecars WAL/SHM encore présents, tous les posters
   et le trousseau. Ne supprimer aucun sidecar et ne lancer aucun checkpoint/VACUUM.
   Un snapshot atomique du volume après arrêt convient également.
5. Produire un manifeste de tailles/hashes et vérifier la copie, l'espace disponible
   et les droits. La sauvegarde contient des données privées et secrets : la protéger
   selon les pratiques de sauvegarde de l'instance. Relancer la source uniquement
   après vérification de la copie et sur décision de l'opérateur.
6. Valider en environnement isolé, sans accès aux fournisseurs : contrôles SQLite en
   lecture seule (`quick_check`, `foreign_key_check`), schéma, compteurs et manifeste
   des posters/trousseau. Ne jamais tester une restauration par-dessus la production.

Rollback : arrêter à nouveau tous les writers, conserver le répertoire courant
intact à part, préparer la copie complète de sauvegarde dans un répertoire de staging
sur le même volume, vérifier hashes/droits puis basculer le **couple BDD + posters +
trousseau** ensemble. Repartir de la version/digest compatible enregistrée. Ne pas
fusionner une ancienne BDD avec les posters/trousseau d'un autre instant.

Les sauvegardes techniques prévues ici contiennent déjà les opt-in false. Pour une
ancienne sauvegarde technique où ils sont true, neutraliser ces deux paramètres
sur la **copie de restauration**, jamais dans l'archive source, avant le premier
démarrage ; la restauration physique ne passe pas par le service d'import des paramètres.
Ne pas considérer le délai initial de cinq minutes comme une protection suffisante.
Vérifier ensuite mode simulation et données restaurées avant toute réactivation.
Aucune étape de cette procédure n'a été exécutée sur le NAS.

## Diagnostics NAS préparés — lecture seule

Utiliser de préférence un snapshot cohérent monté en lecture seule, avec les sidecars
nécessaires au même instant. Ne pas utiliser `immutable=1` sur une base vivante.
Aucun transfert, installation, synchronisation ou commande destructive n'est inclus.
Adapter les chemins et le nom réel de BDD :

```sh
FEEDARR_DATA='/chemin/du/montage-en-lecture-seule'
FEEDARR_SQL='/chemin/des/diagnostics/sqlite-maintenance-readonly.sql'
stat -c '%n %s octets' "$FEEDARR_DATA/feedarr.db"
if [ -f "$FEEDARR_DATA/feedarr.db-wal" ]; then
  stat -c '%n %s octets' "$FEEDARR_DATA/feedarr.db-wal"
fi
sqlite3 -readonly "$FEEDARR_DATA/feedarr.db" < "$FEEDARR_SQL"
```

Le script produit seulement PRAGMA, agrégats et EXPLAIN, sans titres, URLs, secrets
ou noms individuels de posters. Son bloc JSON nécessite JSON1 ; s'il manque, conserver
les sorties SQLite/plans et omettre le bloc JSON. Un échec d'ouverture WAL read-only
ne doit pas être contourné par un mode écriture ou un checkpoint : fournir un snapshot
cohérent avec les sidecars appropriés.

Après déploiement ultérieurement autorisé, une session authentifiée peut lire
`GET /api/maintenance/history-maintenance` et lancer uniquement le GET de dry-run
`/api/maintenance/history-cleanup?limit=100&scanLimit=500`. Les métriques d'énumération
permettront de distinguer le coût des noms du volume de candidats traités. Aucun POST
ni opt-in de production n'est prévu pour cette prochaine validation.

Validation finale : **270 tests backend ciblés réussis** (268 de non-régression et
2 contrôles complémentaires des artefacts read-only), **16 tests frontend ciblés
réussis**, zéro échec ou ignoré. `git diff --check` réussi. Aucun build global,
service de production, purge NAS, checkpoint ou VACUUM n'a été exécuté.
Les agrégats de logs du script NAS peuvent parcourir la table : privilégier un
snapshot et un créneau adapté ; interrompre une lecture trop lente sans passer
la connexion en écriture.
