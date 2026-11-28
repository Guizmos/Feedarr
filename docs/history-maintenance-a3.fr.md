# A3 — Maintenance historique autonome et bornée

Base : `dev`, HEAD `0dea415`. A1/A2 conservés. Matching V2 P7, P4/P6A,
classification, grâce de 30 jours, cache historique et sauvegardes métier inchangés.
Aucune migration, activation de production, purge réelle, VACUUM, commit ou push.
Les suppressions de validation concernent exclusivement les fixtures temporaires.

## Ordonnancement et activation

`HistoryMaintenanceWorker` est un singleton également enregistré comme hosted service.
Il ne consulte ni les sources ni l'activation des synchronisations. Premier passage
après 5 minutes, puis toutes les heures à partir du début du passage précédent.
Après redémarrage : attendre au moins 5 minutes et ne pas anticiper le prochain
passage persisté. Aucun rattrapage massif des heures d'arrêt.

Le paramètre `automaticHistoryPurgeEnabled` dans les réglages `maintenance` vaut
`false` par défaut. Dans ce mode, le cycle observe sans supprimer ni modifier les
données métier ou les fichiers. Seuls les curseurs et le dernier rapport opérationnel
sont persistés. La simulation respecte les références présentes ; elle ne simule pas
leur disparition après suppression d'entités.

Activation explicite par l'API existante : lire `GET /api/settings/maintenance`, puis
renvoyer les mêmes réglages à `PUT /api/settings/maintenance` avec
`automaticHistoryPurgeEnabled: true`. Aucun appel d'activation n'a été effectué.
Un ancien client omettant ce booléen rétablit la valeur sûre `false`.
Le réglage fait partie des paramètres ; les curseurs/rapports sont hors de la liste
blanche des sauvegardes de configuration. Leur périmètre ne devient pas une sauvegarde
SQLite ou posters.

## Collecteurs et limites

L'orchestration reste dans `RetentionService` et réutilise la classification A2,
`DeleteHistoryEntities`, `CleanupLegacyPosterFiles` et `CleanupOrphanedStoreDir`.
Aucun second moteur de suppression. Le scan horaire complet déclenché auparavant
par `ApplyRetention` est retiré ; les nettoyages ciblés des releases et des stores
remplacés restent présents.

Un cycle dispose d'un budget coopératif de 30 secondes et de trois fenêtres :

- 100 entités examinées maximum, protégées comprises ; transactions de 10 et
  revalidation complète sous transaction immédiate. Aucun balayage global de cohortes
  du cache n'est ajouté au cycle.
- 250 fichiers plats maximum. Liste blanche automatique, références de toutes les
  tables propriétaires `poster_file`, grâce de 30 jours et revalidation A1 inchangées.
  Le plafond existant de 100 tentatives de suppression de fichiers plats est conservé.
- 250 stores maximum. Les références releases/entités et les vérifications de chemins
  et liens symboliques restent celles du GC existant. Les stores n'acquièrent pas
  de nouvelle politique d'âge.

Avec A4, les validations de stores reconstructibles partagent ces mêmes 500 places :
les fenêtres de fichiers/stores sont réduites, sans augmenter le plafond. L'ordre
prioritaire tourne également après un cycle complet.

Les 500 candidats physiques sont les fichiers plats et les dossiers de stores ;
les vérifications récursives de sécurité d'un store restent coopératives. Les noms
sont énumérés pour sélectionner une fenêtre ordonnée en mémoire bornée ; cette
énumération reste O(nombre de noms), avec vérification d'annulation à chaque nom.
Le budget ne peut interrompre instantanément un appel filesystem ou SQLite bloqué.
Si l'énumération ne peut achever une fenêtre dans le budget, la phase est reportée.

L'ancien endpoint `cleanup-posters` conserve son nettoyage plat explicite et utilise
maintenant la même fenêtre progressive persistante de stores. Son scan plat manuel
n'est pas le cycle automatique. Les rapports manuels et automatiques ne se chevauchent
pas grâce au verrou partagé.

## Concurrence et reprise

Le worker prend `MaintenanceLockService` sans attente : une maintenance manuelle ou
une autre exécution provoque un report. Le coordinateur existant fournit une entrée
exclusive sans attente pour exclure les sauvegardes/restaurations, sans bloquer les
synchronisations. L'ancien nettoyage manuel de posters utilise aussi ce coordinateur.
Les leases de publication restent prises par unité. Un store occupé est reporté
sans attendre son verrou ; les autres candidats peuvent avancer.

Deux lignes opérationnelles réutilisent `app_settings` :

- `history_maintenance_cursor` : ID d'entité, noms de fichier/store et prochaine phase ;
- `history_maintenance_report` : dernier rapport et prochain passage.

Le checkpoint suit chaque lot d'entités ou candidat physique traité. Une interruption
entre commit/unlink et checkpoint peut rejouer une unité ; elle ne permet pas de
supprimer une référence valide. Les erreurs et protections ne bloquent pas indéfiniment
la tête d'une fenêtre : le curseur avance, puis revient au début après le dernier
élément. Un candidat devenu éligible derrière le curseur revient au tour suivant.
L'ordre des phases est persisté avant leur démarrage pour éviter la famine entre
phases lorsqu'un budget expire. Un état illisible fait échouer le cycle sans purge.
Les garanties de progression supposent des appels d'énumération qui aboutissent.

## Rapport et validation

`GET /api/maintenance/history-maintenance` expose le mode, les limites, les curseurs,
le dernier/prochain passage, la durée, les candidats et éligibles de la fenêtre,
les motifs de protection, suppressions, erreurs, reports et interruption/budget.
Les compteurs sont ceux de la fenêtre, pas un inventaire global ni un snapshot unique.
L'automatisation n'écrit aucun événement par candidat dans `activity_log` ; un seul
résumé de cycle est émis dans les logs applicatifs.

Tests ciblés : simulation sans sources/autosync, limites et progression derrière
les protections, redémarrage, activation explicite, absence de logs candidats,
concurrence automatique/manuelle/restauration, publications, store occupé,
interruption après commit, budget simulé, délai initial et cadence horaire.
Réutilisation des suites A1/A2, P4/P6A, réglages et coordinateur, plus un round-trip
ciblé des sauvegardes de configuration. Les verrous restent propres au processus :
plusieurs instances partageant les mêmes fichiers ne sont pas couvertes.

Complément A5 : les activations API exigent le header explicite
`X-Feedarr-Confirm-Maintenance: ENABLE_AUTOMATIC_HISTORY_MAINTENANCE`.
Une restauration de paramètres remet les deux opt-in à false ; les curseurs restent
opérationnels et ne sont pas exportés/importés. La phase de logs partage le budget
horaire et ajoute son propre curseur de 500 lignes maximum.
