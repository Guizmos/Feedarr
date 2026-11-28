# A4 — Identité, snapshots et ressources physiques

Base : `dev`, HEAD `0dea415`. A1/A2/A3 conservés. Audits A0, P4 et P6A repris.
Aucune migration ni modification du moteur de matching, des décisions P7 ou de la
classification des identités à conserver/supprimer. Aucun accès en production.

## Décision et portée

Implémentation limitée aux **stores dérivés** d'entités automatiques conservées :
copie `original.jpg` et miniatures, à condition de disposer de l'image originale
à plat, intacte et décodable. On détache seulement `media_entities.poster_store_dir`.
L'image à plat, `poster_key`, tous les IDs, snapshots, contradictions, métadonnées,
marqueurs manuels, horodatages et dépendances restent inchangés.

Le GC progressif A3 peut ensuite supprimer le store si aucun autre propriétaire ne
le référence. Un nouveau consommateur peut le régénérer depuis l'image préservée,
sans recherche, appel fournisseur ou sélection d'identité. L'accès normal à une
miniature de release déclenche cette récupération ; l'image reste disponible comme
fallback si la matérialisation ne peut aboutir. L'affichage d'une entité orpheline
continue de servir l'image à plat sans devoir créer de release.

**Arrêt de l'implémentation des évictions de métadonnées et d'originaux.** Leur
compatibilité complète avec la récupération normale et les preuves historiques
n'est pas démontrée. Les délais de 90 jours pour le payload de métadonnées et de
30 jours pour l'original restent des propositions, pas des politiques exécutées.

## Matrice des champs et preuves

| Support / champs | Rôle actuel | Décision A4 |
|---|---|---|
| `media_entities.id`, `unified_category`, `title_clean`, `year` | Identité locale, clé unique de rattachement, catégorie et contexte temporel | Toujours conserver |
| `tmdb_id`, `tmdb_media_type`, `tvdb_id`, `imdb_id`, `ext_provider`, `ext_provider_id` | Identités typées, aliases positifs et contradictions ; résolution RSS et identité établie | Toujours conserver, y compris les valeurs contradictoires |
| `ext_snapshot_version`, `ext_title`, `ext_release_date` | Vérification et corroboration indépendante P4/P6A, notamment titre principal et année du film | Preuves indispensables ; aucun effacement ni restampillage |
| `ext_updated_at_ts` | Disponibilité des donneurs de métadonnées et horodatage du snapshot | Conserver ; ne pas l'utiliser comme simple TTL de payload |
| `retention_origin`, `manual_match_provider/type/id`, `match_revision` | Provenance manuelle durable, verrou courant et invalidation des workers obsolètes | Toujours conserver ; une révision seule n'est pas une correction manuelle |
| `request_tmdb_id/status/updated_at_ts`, associations Arr | Identités de requête et dépendances métier | Conserver sans modification |
| `created_at_ts`, `updated_at_ts`, `orphaned_at_ts`, `poster_updated_at_ts` | Grâce, réutilisation et chronologie | Aucun changement lors du détachement |
| `poster_file` | Original disponible et référence physique ; son marqueur manuel peut aussi être une preuve historique | Conserver même si le store est évincé |
| `poster_key` | Namespace d'image et récupération du store | Conserver ; ne pas l'assimiler seul à une preuve de provenance |
| `poster_store_dir` | Référence à la copie canonique et aux miniatures | Seul champ pouvant devenir NULL sous les garde-fous A4 |
| `ext_overview`, `ext_tagline`, `ext_genres`, `ext_runtime_minutes`, `ext_rating`, `ext_votes`, `ext_directors`, `ext_writers`, `ext_cast` | Payload théoriquement retéléchargeable, aussi recopié par les parcours de snapshot existants | Conserver : réhydratation normale non garantie |
| Releases : `title`, `title_clean`, `year`, `unified_category`, `media_type`, `tmdb_media_type`, `season`, `episode`, IDs de catégories, `info_hash`, `raw_json` | Empreintes fortes, parsing, claims RSS, portée et contradictions P4/P6A | Aucune modification |
| Releases : `title_manual_override`, snapshots/IDs, provider/ID/hash/langue/path de poster | Corrections, preuve propre du donneur, intégrité et fallback FR/EN | Aucun effacement ; le matérialiseur republie seulement la référence au même store/image |
| `local_identity_reuse` : release/donneur/source/entité/provider/ID/evidence/date | Racine de provenance et exclusion des cascades P4 | Toutes les lignes et valeurs conservées |
| `poster_matches`, propriétaires supplémentaires | Cache historique, références physiques ou métier, traces manuelles | Aucun effacement ; toutes les protections A1/A2 restent actives |

P4 cherche une **release donneuse**, y compris sur une source désactivée, avec une
racine vérifiée et corroborée. Une entité sans release n'est pas promue donneuse par
A4. Après rattachement ultérieur, son snapshot préservé reste exploitable selon les
contrats existants. L'absence de copie d'image dérivée n'est pas une nouvelle décision
de matching. Aucun alias positif n'est remplacé par NULL pour contourner un conflit.

## Critères d'éviction à 30 jours

L'entité doit être explicitement `automatic`, sans aucune release liée, même sur
source désactivée. Les associations Arr, requêtes et références de provenance P4
peuvent justifier sa conservation ; elles ne sont jamais modifiées. Les entités déjà
éligibles à la suppression A3 suivent A3 et ne sont pas détachées en supplément.

Les garde-fous secondaires sont vérifiés indépendamment du motif principal A2 :
une association Arr/P4 ne doit pas masquer une colonne inconnue non vide, une autre
dépendance métier ou une trace manuelle de cache/poster. `manual`, verrou manuel même
partiel, ancienne provenance inconnue et autres providers restent protégés.

La preuve restreinte admise est un snapshot TMDB vérifié, un ID positif movie/TV,
une catégorie compatible, le namespace exact `tmdb:type:id` / `tmdb-type-id` et un
nom automatique `tmdb-type-id-v2-<32 hex>.jpg`. Le seul nom d'un répertoire n'est pas
une preuve. Toutes les dates d'abandon/création/modification/poster/snapshot doivent
être valides et hors grâce de **30 jours**, comme A1/A2.

Sous lease de collecte et verrou du store :

- source à plat présente, sans lien symbolique, positive et <= 16 Mio ;
- image entièrement décodable, <= 16 millions de pixels ;
- store sans liens, sous-dossiers ou fichiers autres que `original.jpg` et les
  miniatures connues ; fichiers source/store hors grâce de 30 jours ;
- `original.jpg` de même taille et de même SHA-256 que la source préservée.

Ces limites techniques échouent en conservation. Aucun fichier atypique n'est
assimilé à un dérivé pour gagner de la place.

La suppression physique n'est pas exécutée pendant le détachement. Une transaction
SQLite immédiate relit toutes les protections avant de mettre uniquement la référence
de store à NULL. Le GC existant relit ensuite ses propriétaires sous verrou avant
suppression. Un store partagé reste protégé. Les images originales référencées
seulement par le cache restent également protégées ; A4 ne purge pas ce cache.

## Simulation, activation et budget

`automaticDerivedStoreEvictionEnabled` est un nouveau booléen des réglages de
maintenance, **false par défaut**. Il faut aussi `automaticHistoryPurgeEnabled=true`
pour détacher réellement. L'activation A3 seule n'active donc pas A4. Aucun de ces
paramètres n'a été activé hors des fixtures temporaires de tests.

Le dry-run historique expose les cohortes SQL de stores dans
`derivedStoreClassification`. Le rapport automatique ajoute les validations
filesystem, `derivedStoresReconstructible`, `derivedStoresDetached`, les motifs
`resource:*`, le mode de simulation propre à A4 et les candidats physiques examinés.
Une cohorte SQL `eligible` n'est pas à elle seule une preuve filesystem.
Les autres propriétaires conventionnels de stores (`store_dir` / `poster_store_dir`),
y compris les lignes de projection `poster_store_refs`, bloquent aussi le détachement
par conservation. Le GC conserve ses propres revalidations finales.

A4 utilise la fenêtre d'au plus 100 entités et le checkpoint A3, sans curseur ni
scan global supplémentaire. Les validations de ressources consomment le même total
de **500 candidats physiques** que les fenêtres de fichiers/stores ; ces dernières
réduisent leur taille en conséquence. Budget coopératif de 30 secondes conservé.
L'ordre des phases tourne aussi après un cycle complet, pour qu'une phase placée
après consommation du budget ne soit pas affamée. Aucun événement par candidat
n'est ajouté à `activity_log`.

Un arrêt après commit du détachement peut laisser un store sans référence : le
prochain parcours GC reprend ce cas. Aucun journal de suppression ou nouveau schéma
n'est nécessaire. Un second détachement est un no-op. Publications, restauration et
maintenance manuelle conservent les exclusions A3. Une récupération concurrente
reprend les leases et le verrou du matérialiseur ; un store existant d'image différente
ou de contenu inconnu n'est pas écrasé.

## Blocages et alternatives à valider

1. **Payload de métadonnées, proposition 90 jours.**
   `RefreshEstablishedMatchAsync` retourne immédiatement si le poster existe. Sinon,
   il peut transmettre `preservedDetails` d'un snapshot version 1 à
   `PublishVideoV2Async`, qui évite alors le téléchargement des détails. Vider seulement
   overview/cast/etc. peut donc conserver ou recopier des NULL sans réhydratation.
   Vider titre/date/version/updated_at peut, lui, modifier la disponibilité et la
   décision P4/P6A. Le test de caractérisation le confirme sur une fixture locale.
   Alternative proposée : séparer durablement la présence du payload de la preuve de
   snapshot, puis ajouter un réhydrateur d'affichage qui ne modifie pas les preuves.
   Cela demande une conception/validation distincte, potentiellement une migration,
   avant toute éviction à 90 jours.
2. **Image originale à plat.** Son effacement supprimerait le fallback local et,
   parfois, un marqueur manuel historique. Il faudrait démontrer et persister une
   provenance indépendante puis définir la récupération et les échecs fournisseurs.
   A4 conserve donc l'original, même au-delà de 30 jours.
3. **`legacy_unknown`.** Un snapshot récent ou un nom de store ne reconstitue pas
   l'historique manuel. Aucun reclassement ni éviction n'est effectué, même avec une
   copie source identique. Une preuve de provenance distincte serait nécessaire.

Le gain ne concerne donc pas toute la masse V1 : il concerne les copies et miniatures
d'automatiques démontrées conservées pour une dépendance connue. Il n'est ni mesuré
sur production ni assimilé à une réduction immédiate du fichier SQLite.

## Validation et limites

Tests ciblés : identité et toutes les colonnes conservées, idempotence, simulation et
opt-in distinct, grâce, manuel/legacy/source désactivée, colonne et dépendance inconnues,
cache manuel, liens, image différente, partage, cache-only, publication concurrente,
référence tardive, interruption après détachement, reprise GC, reconstruction locale,
accès normal aux miniatures, réutilisation P4 et contrats P6A, plafond physique commun.
Le test de récupération utilise des dépendances fournisseurs nulles pour interdire
implicitement un appel réseau. Les suites A1/A2/A3 sont conservées.

Limites A3 inchangées : budget coopératif, énumération des noms O(n), appels système
non préemptifs et verrous propres au processus. En cas d'échec de récupération,
l'image originale est conservée et servie ; aucune autre œuvre n'est recherchée.

Complément A5 : une activation API exige également le header de confirmation
`X-Feedarr-Confirm-Maintenance: ENABLE_AUTOMATIC_HISTORY_MAINTENANCE`.
La restauration de paramètres désactive les deux opt-in, même si l'archive les active.
