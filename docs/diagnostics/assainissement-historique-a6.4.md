# A6.4 — Répéter l’assainissement sur une copie isolée

L’outil `tools/history-assainissement.py` cible une copie technique déjà migrée
vers V2 P7 (migration 0065 requise). Il n’est relié ni au service HTTP ni au
worker A3. La sauvegarde applicative couvre toujours les paramètres.

## Avant le dry-run

Utiliser Python 3.11+ sur macOS ou Linux avec SQLite 3.37+.
Préparer une copie locale cohérente, issue d’une sauvegarde technique complète.
Suivre [la procédure SQLite A5](../sqlite-maintenance-a5.fr.md) et conserver
séparément la copie de référence pré-migration. Si la sauvegarde de départ
inclut du WAL, ouvrir, migrer et fermer proprement un clone isolé avec
Feedarr V2 avant de lancer l’outil. Conserver les clés nécessaires à une
restauration à côté de l’archive selon la procédure A5 si elles sont stockées
hors du répertoire des données.

Les répertoires source, archive, répétition et résultat sont distincts.
Prévoir l’espace pour trois copies supplémentaires, dont l’archive que l’on
placera sur le volume de sauvegarde. Les lectures d’empreintes couvrent tous
les fichiers. Garder les copies hors ligne et les chemins privés. En
particulier, ne jamais pointer l’outil sur un volume monté dans l’application.
La présence de WAL, SHM, journal SQLite ou restauration en attente arrête
l’outil. Ces contrôles ne détectent pas à eux seuls tout processus externe.

## Commandes locales

Depuis la racine du dépôt, utiliser des chemins dont les parents existent.
Les destinations créées par `archive` et `restore` doivent être absentes.

```sh
umask 077
python3 -B tools/history-assainissement.py plan /copies/feedarr-v2-fermee
```

Le rapport affiche les nombres avant/après projetés, les motifs de protection
et les octets logiques distincts qui perdraient tous leurs propriétaires
détectés. Il contient un `plan_id` liant la cohorte au contenu exact de la
copie. Examiner ce plan avant d’archiver.

```sh
python3 -B tools/history-assainissement.py archive \
  /copies/feedarr-v2-fermee /sauvegardes/historique-v2 /copies/repetition \
  --plan-id IDENTIFIANT_DU_RAPPORT
```

L’archive contient les lignes complètes et les dépendances via la base entière,
ainsi que tous les fichiers de données, dont les posters exclusifs.
Le manifeste enregistre les migrations, les tailles et les SHA-256.
L’outil recrée une copie de restauration distincte et vérifie chacune de ses
empreintes, l’intégrité SQLite et les clés étrangères. Pour valider aussi
le démarrage et l’affichage, lancer Feedarr V2 sur un **clone de cette
répétition** dans un environnement isolé. La répétition vérifiée reste intacte
pour le contrôle qui précède le retrait.

L’opération suivante demande l’acceptation explicite du risque. Des
corrections historiques sans marqueur peuvent rester récupérables uniquement
depuis l’archive. Une identité archivée ne sera plus disponible pour une
réutilisation future depuis la base active.

```sh
python3 -B tools/history-assainissement.py apply \
  /sauvegardes/historique-v2 /copies/repetition /copies/resultat \
  --plan-id IDENTIFIANT_DU_RAPPORT \
  --accept ACCEPT_LEGACY_CORRECTIONS_MAY_ONLY_EXIST_IN_ARCHIVE
```

L’outil prépare un troisième clone à partir de l’archive et retire les lignes
en lots de 10. Une entrée opérationnelle dans `app_settings` enregistre
l’avancement dans la même transaction que le lot. Elle est extérieure aux
clés exportées par la sauvegarde des paramètres. À la reprise, relancer la
même commande. L’outil vérifie l’archive et recalcule les protections du clone.
Entre les lots, `data_version` sous réservation d’écriture détecte un autre
écrivain SQLite. Chaque ligne à retirer doit toujours correspondre à celle
de l’archive. En cas d’écart, conserver la copie pour examen ou repartir d’une
restauration.

```sh
python3 -B tools/history-assainissement.py restore \
  /sauvegardes/historique-v2 /copies/rollback
```

Ce rollback reconstruit la photographie complète dans un emplacement neuf.
Il ne fusionne pas des mises à jour intervenues après la photographie.

## Lecture du résultat et contrôle du GC

- Les releases et les entités référencées restent en place, quelle que soit
  l’activation de la source. Sont aussi conservés les donneurs P4, snapshots
  déjà estampillés, traces manuelles, requêtes, références déclarées ou
  conventionnelles et données inconnues détectées. Tout statut Arr restant
  bloque le retrait de l’entité. L’expiration des négatifs relève d’A6.3.
- Une entrée du cache entre dans le lot seulement si son fichier la rattache
  à un candidat legacy et qu’aucune preuve protégée ou aucun propriétaire
  conservé détecté ne l’exige. Les entrées isolées ou de format inconnu
  restent en place. La recherche A6.3 ne trouvait pas de lecteur fonctionnel
  V2 du service, mais le runtime utilise toujours la table pour les
  invalidations, les statistiques et les protections A1/A2. L’extinction
  complète nécessiterait de traiter ces usages et de conserver les preuves
  durables. Aucun nouveau cache n’est introduit.
- La mesure physique couvre les références directes des colonnes
  conventionnelles, avec correspondance de casse conservatrice. Des données
  encodées dans une colonne non conventionnelle peuvent exiger une revue
  métier. Un store absent représente zéro octet. Les métriques ne certifient
  ni l’âge, ni la provenance physique, ni l’éligibilité au GC.
- Après validation de la restauration et du résultat, utiliser uniquement
  « Analyser sans supprimer » sur un clone du résultat pour comparer avec
  le collecteur A1/A3. Le GC existant garde ses leases, sa revalidation et
  ses protections. Les fichiers plats de provenance inconnue peuvent rester
  en place même une fois leurs références retirées. L’outil A6.4 ne retire
  aucun fichier et ne reconstruit aucun store.
