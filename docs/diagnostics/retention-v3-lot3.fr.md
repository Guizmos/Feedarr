# Rétention V3 — Lot 3

## Périmètre et provenance

Version analysée et exécutée dans une archive Git isolée **`62ab93fd56db62fd521041483414e2305056e30e`**, sur `dev`, alignée avec sa référence locale `origin/dev`. Le moteur utilisé est celui des Lots 1 et 2. Les points de chronométrage sont injectés dans la copie jetable. Le dépôt principal conserve son chantier matching et son index vide.

Aucune sauvegarde technique NAS de **Feedarr** ou **Feedarr-test** n’a été identifiée dans les emplacements vérifiés. Le répertoire local de développement repéré est resté intact. Aucune base active ni aucun volume NAS n’a été ouvert. Les résultats ci-dessous proviennent de **fixtures synthétiques** sur stockage local macOS. L’indexeur désactivé et l’indexeur indisponible sont des profils simulés, sans requête réseau. Le lanceur crée SQLite avec les migrations applicatives et appelle `HistoryMaintenanceWorker.RunCycleAsync` sans hôte web, autosync ni client fournisseur.

La simulation temporelle part d’une référence synthétique restée intacte, reproduite par sauvegarde SQLite dans un clone de travail distinct avec les mêmes fichiers et dates. Le grand stock est une fixture jetable créée directement dans son espace de travail. `quick_check`, `foreign_key_check` et les déclarations de fichiers et stores sont vérifiés avant/après. A1–A2 fournissent les classifications de provenance et dépendances, A3 le worker, A4 la frontière des stores dérivés, A5 les mesures SQLite, A6.1 l’ordre de grandeur historique et A6.5b la procédure sur copie. L’inventaire A6.1 reste une référence historique, sans nouvelle mesure NAS.

## Inventaires initiaux

| Mesure | Simulation temporelle | Échantillon de rattrapage |
|---|---:|---:|
| Releases | 62 | 4 800 |
| Âge en jours, 0–7 / 8–30 / 31–60 / 61–90 / >90 | 0 / 0 / 61 / 1 / 0 | 0 / 0 / 4 800 / 0 / 0 |
| Releases expirables à 30 jours | 60 | 4 800 |
| Releases corrigées | 2 | 0 |
| Entités actives / sans release | 60 / 4 | 4 800 / 105 000 |
| Entités supprimables au départ | 0 | 1 000 |
| Entités `legacy_unknown` | 1 | 104 000 |
| Posters sur disque / sans propriétaire | 19 / 0 | 20 000 / 1 000 |
| Stores sur disque / sans propriétaire | 6 / 0 | 260 / 260 |
| Référence vers fichier absent | 1, défaut semé | 0 |

La simulation temporelle démarre avec 2 releases manuelles sur la source active, 35 films sur la source désactivée et 25 films sur l’indisponible. La source peu active commence vide. Le grand stock contient 1 200 films anciens par source. Les déclarations des trois familles de propriétaires, la ventilation source/catégorie et les motifs complets figurent dans le JSONL.

Sur la simulation temporelle, quatre entités sans release sont bloquées par quatre motifs différents : association Arr, provenance de réutilisation P4, correction manuelle, provenance inconnue. Un cache de matching manuel conserve aussi son poster. Sur le grand stock, `legacy_unknown` explique à lui seul la protection de 104 000 entités, dont 18 000 possèdent un poster présent. Ces cohortes n’apportent aucune preuve permettant de lever la protection. Les fichiers sans propriétaire qui sont encore jeunes relèvent de la grâce, et ceux dont le nom est inconnu demandent un contrôle de provenance. Aucun faux positif de protection n’a été démontré.

## Horloge, charge et stabilité

La campagne fixe **184 jours**, avec 36 imports par jour sur la source active, deux imports tous les trois jours sur la source peu active et aucun import sur les deux sources inactives. Trois appels au worker par jour simulent un intervalle de huit heures pour cette charge. Pendant ce test, les quotas RSS ne sont pas appliqués aux imports synthétiques afin de mesurer la régulation par l’âge. Les chemins RSS et les quotas existants sont couverts séparément par les suites de régression. Deux identités déjà expirées sont représentées avec une date réécrite et sans date. Les deux écritures sont rejetées. Une nouvelle instance du worker recharge les curseurs au jour 70.

L’horloge calendaire est injectée. Les chronomètres et le plafond du worker restent ceux du temps réel. SQLite attribue l’orphelinat avec l’horloge système. Comme la simulation se déroule entièrement dans le passé, le banc traduit après chaque cycle les nouveaux horodatages d’orphelinat vers la date simulée. Avant cette traduction, leur valeur future empêche toute suppression anticipée. Le test existant `AutomaticMaintenance_ExpiredReleasesReleaseResourcesOnlyAfterLastOwnerAndGrace` couvre la chaîne et le trigger sans cette traduction de fixture.

| Point de mesure | Releases en base | Entités | Posters | Stores | SQLite, octets | WAL, octets |
|---|---:|---:|---:|---:|---:|---:|
| J0 | 62 | 64 | 19 | 6 | 606 208 | 0 |
| J60 | 1 102 | 2 204 | 283 | 100 | 2 461 696 | 4 597 952 |
| J90 | 1 102 | 2 306 | 283 | 100 | 2 744 320 | 4 643 272 |
| J120 | 1 102 | 2 276 | 283 | 100 | 2 961 408 | 4 700 952 |
| J150 | 1 102 | 2 298 | 283 | 100 | 2 961 408 | 4 700 952 |
| J180 | 1 102 | 2 204 | 283 | 100 | 2 961 408 | 4 700 952 |
| J184 | 1 250 | 2 352 | 321 | 114 | 2 961 408 | 4 700 952 |

Le retard éligible en fin de fenêtre quotidienne oscille de **0 à 148 releases**. Sa moyenne reste **73,3** sur chaque mois complet à partir du deuxième. Le point J184 est un pic de cette oscillation. Le régime est borné sous cette charge, et les volumes SQLite et WAL se stabilisent sur les trois points mensuels J120–J180. Les objets volontairement protégés sont suivis séparément et leur taille à long terme dépend de leur débit de création.

En **552 cycles**, sur 6 748 nouvelles releases admises, le worker retire 5 560 releases, 4 460 entités, 1 416 posters et 506 stores, soit **5 802 972 octets logiques** de fichiers supprimés. Les deux sources sans acquisition terminent à zéro release. La correction et les fichiers protégés demeurent présents. La référence manquante semée au départ est toujours la seule. Le contrôle final retourne **zéro nouvelle référence cassée**, zéro perte de correction protégée et zéro erreur SQLite.

## Performances et espace

Le grand stock comptait **109 800 entités**, dont 104 000 de provenance inconnue. Les 4 800 releases ont disparu au **cycle 48**, les 1 000 entités déjà hors grâce au **cycle 10**, les 260 stores orphelins au **cycle 2** et les 2 000 posters éligibles au **cycle 95**. Les 4 800 entités devenues orphelines pendant cette campagne sont encore en grâce. Les 104 000 `legacy_unknown` restent intactes.

| Phase | Examens sur 95 cycles | Éligibles / supprimés | Temps moyen de phase |
|---|---:|---:|---:|
| Releases | 4 800 | 4 800 / 4 800 | 2,76 ms |
| Entités | 9 500 | 1 000 / 1 000 | 5,09 ms |
| Posters | 20 900 | 2 000 / 2 000 | 335,34 ms |
| Stores | 260 | 260 / 260 | 3,69 ms |

Le cycle complet prend **351 ms en moyenne, 971 ms au maximum**. Le plafond de 30 secondes n’a été atteint dans aucun des 647 cycles des deux campagnes. La phase posters énumère 1 873 770 noms cumulés, avec **1,20 s d’énumération cumulée**, toutes phases fichiers confondues. La classification globale des entités hors cycle prend **77 ms avant et 135 ms après**. Sur les 95 cycles, 2 650 noms ont été reportés par la limite de tentatives de posters. Le curseur a repris les fenêtres et atteint zéro poster sans propriétaire. Il a parcouru 9 500 entités. À 100 examens par cycle, un tour du stock initial de 109 800 prendrait au moins **1 098 cycles**, soit **45,8 jours** à la cadence horaire sans interruption. Il s’agit d’une extrapolation et non d’un tour complet mesuré.

Dans la campagne temporelle, le cycle prend **178 ms en moyenne, 798 ms au maximum**. Les phases releases, entités, posters et stores prennent respectivement **0,93 / 5,41 / 118,99 / 48,55 ms** en moyenne. La charge entrante modélisée est de **36,7 releases par jour**, avec un plafond théorique de **300 examens de releases par jour** à trois cycles. Le débit réel sur les deux installations reste inconnu.

| Stockage du grand stock | Avant | Après |
|---|---:|---:|
| Lignes releases | 4 800 | 0 |
| Lignes entités | 109 800 | 108 800 |
| Posters physiques | 20 000 | 18 000 |
| Stores physiques | 260 | 0 |
| Octets logiques posters et stores | 81 921 560 | 73 728 000 |
| SQLite, octets | 22 728 704 | 24 064 000 |
| WAL, octets | 18 202 192 | 18 202 192 |
| Pages libres / octets réutilisables | 3 / 12 288 | 984 / 4 030 464 |
| Blocs alloués au répertoire de travail | 122 116 Kio | 113 340 Kio |

Les suppressions physiques représentent **8 193 560 octets logiques**. L’allocation locale du répertoire a baissé de **8 776 Kio** malgré une croissance du fichier SQLite de **1 335 296 octets**. L’inventaire après purge ne détecte aucune référence manquante. Les deux campagnes passent les contrôles d’intégrité et d’absence de perte protégée. Les 237 tests ciblés sur le commit publié passent aussi. Le mode de replay de sauvegarde a été exécuté sur une petite copie synthétique séparée et les empreintes du DB et du poster de référence sont restées identiques.

Les temps par phase excluent son premier checkpoint de sélection, que le temps total de cycle inclut. Le temps `DirectoryEnumerationMs` couvre les noms et la construction de la fenêtre. La différence avec le temps de phase inclut les métadonnées, les contrôles de références SQLite et les écritures de checkpoint. Elle ne constitue pas un profil SQL isolé. Les octets de fichier proviennent des suppressions confirmées. La taille SQLite et WAL et les pages libres sont relevées indépendamment. `du -sk` mesure les blocs alloués au répertoire de test sur le stockage local. Les snapshots, la compression et l’espace libre global du NAS restent hors de cette mesure. Aucun `VACUUM` n’a été lancé.

Aucune hausse de limite ni correction du moteur ne se justifie sur ces mesures locales. Le poste dominant à vérifier sur NAS est la phase posters. Si elle devient limitante, décomposer d’abord son coût par énumération, métadonnées, requêtes de propriétaires et checkpoints. Les plafonds de cadence concernent les **examens**, donc le débit de suppressions baisse quand la fenêtre contient principalement des lignes protégées.

## Reproduire sur des fixtures

Le lanceur nécessite le SDK .NET du dépôt, un cache NuGet local rempli, Python 3, `du` et l’accès loopback pour VSTest. La restauration n’utilise que ce cache. Depuis le dépôt, exécuter la commande suivante.

```sh
bash tools/retention-lot3/run-fixtures.sh
```

Le script archive le SHA publié sans prendre le matching non commité. Il enregistre `results.jsonl` et `test.log` dans le répertoire privé affiché. Les compteurs du JSONL sont des observations de fenêtres, et une ligne peut être examinée plusieurs fois. Les colonnes `oldUncorrected` servent d’indicateur d’âge pour les fixtures. Les compteurs exacts de règle TTL et de protections sont ceux du worker. Les phases 0 à 5 correspondent aux entités, posters, stores, logs techniques, statuts Arr et releases.

## Compléter sur des copies réelles NAS

1. Obtenir **deux sauvegardes techniques existantes et cohérentes**, une par instance, avec le DB et le WAL capturé si nécessaire, les posters et stores du même instant. Conserver le trousseau associé en sécurité pour les opérations de restauration. Le replay hors ligne n’en a pas besoin pour appeler le worker. Vérifier la provenance et le statut hors service avant de marquer chaque répertoire de référence avec `.feedarr-lot3-snapshot`. Utiliser un montage en lecture seule ou une référence immuable après ce marquage. [Sauvegarde cohérente A5](../sqlite-maintenance-a5.fr.md)
2. Sur la référence, lancer les diagnostics en lecture seule. Conserver les sorties et le manifeste initial dans un emplacement privé. Si l’ouverture WAL en lecture seule échoue, vérifier la cohérence de la sauvegarde. Si le schéma diffère du commit testé, refaire une copie et effectuer la migration séparément, selon A6.5b, avant de constituer la référence V3. [Procédure A6.5b](validation-assainissement-a6.5b.md)

   ```sh
   # REF désigne exclusivement une sauvegarde technique NAS attestée, hors service.
   sqlite3 -readonly "$REF/feedarr.db" 'PRAGMA query_only=ON; PRAGMA quick_check; PRAGMA foreign_key_check;'
   sqlite3 -readonly "$REF/feedarr.db" < docs/diagnostics/sqlite-maintenance-readonly.sql
   sqlite3 -readonly "$REF/feedarr.db" < docs/diagnostics/retention-v2-readonly.sql
   ```

3. Lancer d’abord le replay en simulation pour chaque référence. Le lanceur copie SQLite et les fichiers dans un clone temporaire et n’ouvre SQLite qu’après la copie. Il refuse un schéma différent, les journaux rollback et les liens dans les ressources copiées. Il relit le curseur depuis SQLite au milieu du passage et compare intégrité, corrections et propriétaires manquants avant/après. Exécuter sur un répertoire temporaire privé du système de fichiers à mesurer, avec suffisamment de place pour SQLite et l’intégralité des posters. Le clone et les tests n’ont besoin d’aucun accès fournisseur.

   ```sh
   FEEDARR_LOT3_CYCLES=16 bash tools/retention-lot3/run-fixtures.sh --snapshot "$REF"
   ```

4. Après examen du profil et de la sauvegarde, lancer une **nouvelle répétition** avec les deux autorisations explicites sur le clone uniquement. Commencer par 16 cycles, augmenter le nombre de cycles d’observation en fonction des curseurs jusqu’à couvrir le stock utile, et conserver les résultats de chaque répétition. L’éviction A4 reste désactivée. Le replay accélère le déclenchement tout en gardant l’heure courante et les plafonds. Une entité tout juste orpheline conserve donc sa grâce et ses fichiers pendant la répétition.

   ```sh
   FEEDARR_LOT3_CYCLES=16 bash tools/retention-lot3/run-fixtures.sh --snapshot "$REF" --purge-clone
   ```

5. Comparer aux inventaires de départ séparément pour Feedarr et Feedarr-test. Vérifier **zéro nouvelle référence cassée**, **zéro perte de correction**, `quick_check=ok`, `foreign_key_check` vide et progression des curseurs. Comparer le débit constaté au débit entrant mesuré, puis aux blocs alloués sur NAS hors snapshots, avec des mesures de volume prises au même instant que les inventaires. Lancer ces répétitions sur un espace de test isolé et réserver le contrôle de stabilité sur six mois au banc temporel. Les différences de performances NAS, la provenance des anciennes entités réellement protégées et les gains de volume réels restent à établir.
