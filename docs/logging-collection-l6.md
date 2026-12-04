# Extension de la collecte Logs · L6

Le catalogue conserve ses 118 identifiants et ses dix familles. La modale
présente 66 événements configurables, dont 54 activés par défaut, et deux
audits protégés. Douze des 45 candidats ont désormais des projections
facultatives.

| Famille | Acceptés | Restés console uniquement | Motif du report |
| --- | --- | --- | --- |
| Sources et indexeurs | `indexer.request.http_failed` | `sources.console.{report,degraded,failed,trace}` | Ces groupes mélangent configuration, erreurs et détails des requêtes. Le statut HTTP fournit un signal précis sans état de configuration ni URL. |
| Synchronisation RSS | `rss.console.failed` (échec de la boucle du planificateur uniquement) | `rss.console.{report,degraded,trace}` | Bilans déjà représentés dans Historique, messages unitaires fréquents et états techniques hétérogènes. |
| Arr et demandes | `arr.console.failed` (lecture de configuration uniquement) | `arr.console.{degraded,trace,report}` | Recouvrement avec les diagnostics de bibliothèque et les résultats métier déjà écrits. |
| Posters | `posters.job.cancelled`, `posters.attempt.retrying` | `posters.console.{degraded,report,trace,failed}` | Volume par job, messages de candidats et recouvrement avec les résultats définitifs existants. |
| Matching et métadonnées | `metadata.backfill.failed`, `matching.budget.exhausted` | `matching.console.{degraded,report}` | Une projection de groupe exposerait des détails par candidat et dupliquerait des décisions déjà visibles dans les diagnostics posters. |
| Services externes | `providers.circuit.opened` (transition uniquement) | `providers.console.{degraded,trace,report}` | Les groupes recouvrent des appels rapides et des erreurs répétitives. Les rejets pendant l’ouverture du circuit restent en console. |
| Téléchargements et releases | `releases.title.renamed`, `downloads.proxy.{cancelled,completed,failed}` | `downloads.console.{degraded,report}` | Mélange de validations, opérations sur les releases et messages de détail. Les projections du relais distinguent l’ouverture du flux, l’annulation et l’échec en amont. |
| Maintenance et stockage | Aucun | `maintenance.console.{degraded,report,trace,failed}` | Plusieurs opérations ont déjà des événements directs ou des diagnostics de rétention. Ces groupes mélangent bilans et pannes de stockage SQLite. |
| Sécurité et démarrage | Aucun | `security.console.{degraded,report,trace}` | Ces messages recouvrent la configuration, les migrations de clés et les contrôles d’accès. Les sorties protégées gardent leur destination. |
| Système et notifications | Aucun | `system.health.degraded`, `system.console.{trace,report,failed,degraded}` | Les sondes peuvent être très fréquentes et certaines erreurs surviennent quand SQLite est indisponible. Les groupes système recouvrent aussi les chemins d’invalidation des badges. |

## Opt-in et migration

Sur un réglage antérieur à L6, chaque famille explicitement activée conserve
ses choix et reçoit une exception désactivée pour chaque nouvel événement
qu’elle contient. Ces exceptions apparaissent dans la réponse existante et
sont persistées à la prochaine sauvegarde. Un document sans choix de famille
hérite du défaut du catalogue. L’ajout d’exclusions avance la version
exposée pour qu’un brouillon ouvert avant la mise à jour reçoive un HTTP 409.
Le seuil, les préférences des 54 événements et les deux audits sont
préservés. Une sélection
individuelle modifie son exception. Une sélection familiale ou globale
remplace les exceptions concernées et définit l’activation familiale quand
celle-ci diffère du défaut. La réinitialisation remet les 12 projections hors
collecte.

## Projection et charge

Les 20 nouveaux couples catégorie/template sont énumérés dans
`DiagnosticEventCatalog.OptIn.cs`. Le catalogue n’autorise que le sous-ensemble
documenté dans ce fichier pour les IDs regroupant plusieurs sites. Chaque
couple déclare sa liste de champs entiers. Une liste vide signifie que
seuls le résumé constant et les métadonnées fixes de l’événement sont
consignés. La projection ignore les scopes, l’exception et les arguments
textuels. Le diagnostic peut abaisser le seuil du transport SQLite sans
changer les catégories dont il abaisse déjà le seuil dans la console.

Les plafonds partagés restent à 20 admissions/s, une file de 256 éléments,
50 écritures par lot, 10 000 lignes de diagnostic et sept jours de
rétention. Les dimensions peu utiles aux événements fréquents sont omises
pour favoriser la déduplication sur 30 secondes. Une rafale d’événements
distincts peut tout de même partager le budget avec les diagnostics
existants et entraîner des rejets, visibles dans `diagnosticDropped`.
Les badges ne comptent que les écritures validées et reçoivent un signal
d’invalidation par lot modifié, soumis à la coalescence SSE existante.
