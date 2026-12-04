# Feedarr · Audit A0 de la journalisation

Branche `dev`, commit `e8dd23d`, 3 décembre 2026.

**Recommandation.** Appliquer la sélection d’événements à la collecte des **Logs persistés**. Conserver la console Docker comme sortie opérationnelle avec ses filtres de niveau actuels. Garder Historique hors de cette configuration. Le premier déploiement doit reproduire les destinations, niveaux et valeurs par défaut actuels. L’activation de nouvelles collectes SQLite et la modification des niveaux historiques doivent être des décisions distinctes.

## 1. Inventaire

[L’inventaire exhaustif par site d’émission](audit-journalisation-a0-inventaire.csv) donne le fichier et la ligne, le producteur, la méthode, le niveau, la catégorie ou le type, le template, les expressions transmises, la destination, la cadence potentielle, les champs sensibles à examiner, le statut au regard du badge et la politique proposée. Le CSV est en UTF-8 avec séparateur point-virgule. Les expressions sont du code source, avec une mise à plat des retours à la ligne, sans données capturées sur une instance.

Un événement inventorié est **un site d’émission**. Un message à plusieurs variantes dans une branche compte une fois, deux appels au même template comptent deux fois. Les producteurs sont les types déclarants, les scripts et le programme hôte. Un producteur affecté à plusieurs familles compte dans chacune et une seule fois au total. Les cadences sont des estimations statiques et indiquent l’unité qui peut multiplier les émissions. Aucun volume réel en production n’a été mesuré.

| Famille | Sites | Producteurs | ILogger | Également persistables via diagnostic | SQLite Logs direct | SQLite Historique |
|---|---:|---:|---:|---:|---:|---:|
| Arr et demandes | 79 | 5 | 64 | 6 | 15 | 0 |
| Base et stockage | 10 | 2 | 10 | 0 | 0 | 0 |
| Fournisseurs et résilience | 16 | 9 | 16 | 2 | 0 | 0 |
| Indexeurs et catégories | 47 | 6 | 31 | 5 | 16 | 0 |
| Maintenance et rétention | 53 | 4 | 40 | 3 | 13 | 0 |
| Matching et métadonnées | 37 | 8 | 37 | 0 | 0 | 0 |
| Notifications | 6 | 3 | 6 | 0 | 0 | 0 |
| Posters et miniatures | 82 | 9 | 69 | 9 | 13 | 0 |
| Releases et API | 15 | 2 | 15 | 0 | 0 | 0 |
| Synchronisation RSS | 48 | 5 | 39 | 1 | 0 | 9 |
| Système et démarrage | 21 | 7 | 19 | 0 | 0 | 0 |
| Sécurité et secrets | 34 | 9 | 31 | 0 | 0 | 0 |
| Téléchargements | 9 | 1 | 9 | 0 | 0 | 0 |
| **Total dédupliqué** | **457** | **64** | **386** | **26** | **57** | **9** |

Les cinq sites restants écrivent sur stdout/stderr, dont deux en C# et trois dans l’entrypoint Docker. Les 66 écritures directes se répartissent en 64 via `ActivityRepository` (les appels aux wrappers sont comptés à leur origine) et deux via SQL transactionnel. Parmi les 386 sites ILogger, 176 sont Warning, 116 Information, 55 Debug, 38 Error, un Critical et zéro Trace. Le seuil Trace concerne les catégories Feedarr et les filtres du framework restent indépendants. Aucun site applicatif `LogTrace` n’a été trouvé.

**Méthode.** Extraction des appels C# avec l’arbre syntaxique Roslyn, puis rapprochement des écritures directes, inserts SQL, wrappers, catégories réelles et templates du catalogue. Contre-lecture de `Console`, des appels `Log` génériques, des helpers de matching, de l’entrypoint et des enregistrements structurés hors journal. Les providers de journalisation du framework et des dépendances sont des producteurs externes dont les messages dépendent de leurs versions et configurations. Ils sont traités comme un flux à part, hors des 457 sites du dépôt.

### Destinations et garanties actuelles

| Flux | Chemin actuel | Volume / limites | Badge Logs |
|---|---|---|---|
| ILogger applicatif | Hébergement ASP.NET Core, console Docker et autres providers actifs selon environnement. Filtres dynamiques sur les catégories Feedarr et filtres propres au framework/providers. | Par requête, tentative, release ou cycle. Un cycle Arr parcourt les applications et une synchro RSS peut émettre une ligne Debug par item. | Aucun pour la console. |
| Diagnostic ILogger | Correspondance exacte catégorie + `OriginalFormat`, niveau, garde des messages posters de niveau inférieur à Warning, liste de champs autorisés, file bornée, batch SQLite `diagnostic`. Le message SQLite est un résumé fixe et les champs sont sélectionnés. | 20 entrées/s au plus à l’admission, file 256, empreinte sur 30 s, vidage par lots de 50 toutes les 2 s, conservation cible 7 jours et plafond de 10 000. Duplicats, saturation et échecs peuvent perdre des lignes. | Possible après persistance et selon le niveau. Les lignes `information` et `critical` sont mal comptées par la requête actuelle. |
| Activité directe Logs | Types `arr`, `source`, `poster_fetch`, `maintenance`, `history_cleanup`. Seuil permanent avant l’ouverture de la connexion quand le service de niveau est injecté. | Par opération métier ou action administrative. Écriture synchrone. | Oui selon le niveau et les préférences. |
| Historique | `AddTechnicalSync` persiste avec type `sync` et provenance technique pour la rétention. Les résultats, erreurs, délais et résumés de diagnostic de la synchronisation partagent ce type. | Par synchronisation, source ou flux. Seuil Logs ignoré par conception. | Inclusion actuelle erronée. |
| Audit SQL | `HistoryActivity` écrit `history_cleanup` dans la transaction de suppression d’entités ou de posters. Ce type est **visible dans Logs**. | Par lot ou fichier audité. Seuil permanent et signal de badge contournés. | Possible via `BadgeInfo` au prochain résumé. |
| Démarrage brut | `FileMasterKeyProvider` et `docker/entrypoint.sh`. | Démarrage ou génération de clé. Le script journalise aussi un échec de protection du répertoire des secrets. | Aucun. |

Sources principales · [Enregistrement et filtres ILogger](../src/Feedarr.Api/Program.cs#L49) · [Provider et buffer](../src/Feedarr.Api/Services/Diagnostics/ActivityDiagnosticLoggerProvider.cs#L8) · [Worker](../src/Feedarr.Api/Services/Diagnostics/DiagnosticLogWorker.cs#L7) · [Écritures activité](../src/Feedarr.Api/Data/Repositories/ActivityRepository.cs#L23) · [Audit SQL](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.HistoryRetention.cs#L280).

### DiagnosticEventCatalog et autres diagnostics

Le rapprochement exhaustif trouve **25 couples catégorie/template dans six catégories ILogger**, tous associés à un site réel. Les 26 sites résultent d’un template d’échec Arr utilisé dans les chemins périodique et manuel. Les familles internes sont `sync` (1 template), `rss` (5), `providers` (2), `matching` (2), `posters` (7), `arr` (5) et `retention` (3). Le filtre exact sert de garde de confidentialité. L’entrée fournit une famille et un résumé sans identifiant public, politique de collecte ou libellé traduit. Les deux templates `matching` décrivent le résultat ou le saut TTL d’un job poster, pas l’ensemble du matching. [Catalogue](../src/Feedarr.Api/Services/Diagnostics/DiagnosticEventCatalog.cs#L5) · [Arr périodique](../src/Feedarr.Api/Services/Arr/ArrLibrarySyncService.cs#L176) · [Arr manuel](../src/Feedarr.Api/Services/Arr/ArrLibrarySyncService.cs#L238).

Le diagnostic temporaire abaisse le seuil des **catégories** du catalogue pendant 15, 30 ou 60 minutes. Le provider SQLite exige encore un template exact, mais la baisse du seuil agit aussi sur la console ILogger pour les autres templates de ces catégories. Les écritures directes Logs gardent le seuil permanent. L’expiration est évaluée en mémoire à l’usage, via l’horloge du service. [Niveaux](../src/Feedarr.Api/Services/RuntimeLogLevel.cs#L14) · [Configuration](../src/Feedarr.Api/Controllers/LoggingSettingsController.cs#L29).

Les flux suivants ont été vérifiés hors du décompte des sites de journalisation. Ils restent indépendants de la collecte Logs.

- Le **diagnostic de téléchargement** enregistre début/fin et résultat d’une tentative autorisée dans un cache mémoire à durée de vie limitée. Le middleware appelle le traitement existant et propage ses exceptions. L’état est exposé au navigateur autorisé, sans écriture de journal ni badge par ce canal. Les appels ILogger du contrôleur de téléchargements figurent dans le CSV. [Middleware](../src/Feedarr.Api/Middleware/DownloadDiagnosticsMiddleware.cs#L8) · [Cache](../src/Feedarr.Api/Services/Diagnostics/DownloadDiagnostics.cs#L9) · [Lecture API](../src/Feedarr.Api/Controllers/ReleasesController.cs#L59).
- Les **métriques API, serveur, fournisseurs et indexeurs** agrègent des compteurs ou échantillons, en mémoire ou dans leurs stores dédiés. Les warnings sur leurs erreurs de calcul, de stockage ou de rafraîchissement sont inventoriés comme ILogger. Les mesures elles-mêmes ne vont ni dans Logs ni dans le badge. [Filtre API](../src/Feedarr.Api/Filters/ApiRequestMetricsFilter.cs#L7) · [Métriques serveur](../src/Feedarr.Api/Services/ServerMetricsCollector.cs#L30) · [Statistiques fournisseurs](../src/Feedarr.Api/Services/ProviderStatsService.cs#L44).
- Les **projections et outils de replay matching**, le statut des sources et les rapports d’opération sont des états métier ou résultats d’API. Leurs émissions réelles, telles que le ranking ou le dépassement de budget, sont inventoriées au site ILogger. [Projection matching](../src/Feedarr.Api/Services/Matching/MatchingDiagnosticProjection.cs) · [Rapport de budget](../src/Feedarr.Api/Services/Posters/VideoResultBudgetDiagnostic.cs#L28).

## 2. Anomalies et incohérences

| Priorité | Constat et conséquence | Proposition |
|---|---|---|
| Haute | Torznab lit puis journalise jusqu’à 500 caractères du corps HTTP brut au niveau Warning. Retirer la query string de l’URL ne nettoie pas le corps et la troncature se produit après sa lecture complète. Un indexeur peut y renvoyer du contenu privé ou une valeur sensible. L’audit établit une voie d’exposition, sans constater de secret émis. [Torznab](../src/Feedarr.Api/Services/TorznabClient.cs#L71) | Journaliser statut, opération, hôte normalisé et corrélation. Exclure les corps. Garder la protection déjà en place dans le provider SQLite. |
| Haute | Le badge compte Historique, ignore certains alias, limite l’agrégat aux 200 dernières lignes par défaut et peut perdre des événements à la même seconde. Le repli peut utiliser la gravité de lignes lues. L’audit précédent reproduit un rouge « 1 » pour un seul `sync/error` avec Logs vide. Les purges, réponses tardives et états dupliqués aggravent le décalage. [Résumé SQL](../src/Feedarr.Api/Data/Repositories/ActivityRepository.cs#L227) · [Repli Sidebar](../src/Feedarr.Web/feedarr-web/src/hooks/useBadges.js#L137) | Corriger le périmètre, la normalisation, le curseur, le cache et l’acquittement avant d’élargir la collecte. |
| Haute | Deux écritures d’audit transactionnelles contournent le seuil et le signal. À l’inverse, certaines écritures directes utilisent une connexion synchrone sans garde à l’appelant. Une défaillance de journalisation peut donc remonter après une mutation métier déjà réalisée. `ArrController.TryAddActivity` illustre une protection locale, pas une garantie uniforme. [Audit SQL](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.HistoryRetention.cs#L280) · [Écriture dépôt](../src/Feedarr.Api/Data/Repositories/ActivityRepository.cs#L41) · [Wrapper Arr](../src/Feedarr.Api/Controllers/ArrController.cs#L100) · [Création de source](../src/Feedarr.Api/Controllers/SourcesController.cs#L377) | Rendre la journalisation ordinaire tolérante aux échecs d’écriture. Conserver le contrat transactionnel des audits d’intégrité identifiés et traiter ce changement séparément. |
| Moyenne | Une synchronisation publie plusieurs lignes Information par étape et un résultat Historique. `Sync debug` est enregistré en Information dans Historique. Les branches RSS peuvent écrire un avertissement par flux puis un avertissement de succès partiel. Une synchronisation Arr écrit début, téléchargement, échantillon de titres, résultat par app et fin de cycle. [RSS](../src/Feedarr.Api/Services/Sync/SyncExecutor.cs#L258) · [Flux directs](../src/Feedarr.Api/Services/DirectRss/DirectRssSyncService.cs#L36) · [Arr](../src/Feedarr.Api/Services/Arr/ArrLibrarySyncService.cs#L251) | Garder les résultats métier et distinguer le détail de tentative du résultat terminal. Proposer le détail en Debug opt-in et les bilans agrégés en Information. |
| Moyenne | Le poster traite une exception de tentative comme Error, puis peut émettre un autre Error après les retries, même si certaines tentatives pouvaient se rétablir. Un badge peut donc refléter une tentative échouée alors que le job réussit ensuite. Les annulations ordinaires sont Warning. Le message « failed (no retry) » n’explique le résultat que par `Status`. [Worker posters](../src/Feedarr.Api/Services/Posters/PosterFetchJobProcessor.cs#L123) | Séparer exception de tentative, annulation attendue, délai technique et échec final. Réserver Error à l’échec terminal ou au défaut non récupérable et donner un code de cause sans données libres. |
| Moyenne | La console imprime des titres, URLs d’applications Arr, détails de mappings et origines/chemins de requêtes. En SQLite, le résumé statique du provider peut être identique pour démarrage, échec et succès, avec des champs parfois absents après filtrage. `DiagnosticDropped` agrège plusieurs causes et une déduplication attendue ressemble à une perte de stockage. [Console Arr](../src/Feedarr.Api/Services/Arr/ArrLibrarySyncService.cs#L251) · [Garde CSRF](../src/Feedarr.Api/Services/Security/AntiCsrfOriginMiddleware.cs#L112) · [Capture](../src/Feedarr.Api/Services/Diagnostics/ActivityDiagnosticLoggerProvider.cs#L29) | Champs autorisés par événement, libellé dirigé par l’ID, raisons de rejet distinctes au moins dans les métriques internes. Ne pas recopier le format console en SQLite. |
| Moyenne | Une purge administrative via Maintenance peut recréer une ligne Information `Logs purged`. Cet audit de l’action a une utilité, mais il contredit une attente de vue vide et peut compter via `BadgeInfo`. [Purge administrative](../src/Feedarr.Api/Controllers/MaintenanceController.cs#L145) | Donner un ID explicite à cet audit et rendre sa politique de destination et de notification lisible. |

## 3. Catalogue proposé

Un ID stable à trois segments exprime **domaine, objet, résultat**. Le catalogue est compilé avec l’application. L’API expose la clé i18n, la famille, l’aide, le niveau, la disponibilité en diagnostic, le caractère verrouillé et les valeurs par défaut. Les libellés français et anglais appartiennent aux ressources d’interface. Les templates historiques restent exploitables, avec le message original comme rendu de secours pour les anciennes lignes. Les renames d’implémentation et de template conservent l’ID. Les renommages d’ID exigent un alias de migration.

| Groupe utilisateur | Exemples d’IDs et libellés | Politique |
|---|---|---|
| Sources et indexeurs | `sources.caps.failed` — Lecture des catégories impossible. `indexer.request.failed` — Requête indexeur échouée. `sources.categories.updated` — Catégories modifiées. | Résultats et diagnostics réseau distincts. |
| Synchronisation RSS | `rss.categories.classified` — Catégorisation d’un résultat RSS. `rss.feed.partial` — Échec partiel d’un flux. | Le premier est un diagnostic Logs. Le second décrit un état métier, émis dans Historique par le flux existant. Les identifiants d’Historique servent éventuellement à sa lecture, hors réglages Logs. |
| Arr et demandes | `arr.library.sync_failed` — Synchronisation de bibliothèque échouée. `arr.request.created` — Demande créée. | Fusionner les variantes partageant le même contrat avec des champs `appType` et `trigger`. |
| Posters | `posters.job.retry` — Nouvelle tentative. `posters.job.failed` — Récupération du poster échouée. `posters.manual.assigned` — Poster attribué manuellement. | Tentatives, résultat terminal et actions opérateur séparés. Le fournisseur est un champ. |
| Matching et métadonnées | `matching.budget.exhausted` — Budget de recherche atteint. `metadata.backfill.failed` — Enrichissement échoué. | Détails par item opt-in et classés par catégorie de contenu. |
| Services externes | `providers.config.unavailable` — Configuration fournisseur indisponible. `providers.circuit.opened` — Fournisseur temporairement suspendu. | Distinction entre configuration, appel et résilience. |
| Téléchargements et releases | `downloads.proxy.failed` — Échec du relais de téléchargement. `releases.title.renamed` — Titre modifié. | Le statut éphémère des tentatives reste distinct. |
| Maintenance et stockage | `maintenance.logs.purged` — Journaux effacés. `storage.migration.failed` — Migration SQLite échouée. | Audit transactionnel identifié. Défaillances d’intégrité protégées. |
| Sécurité et démarrage | `security.tls.policy_violation` — Politique TLS refusée. `security.keys.unavailable` — Clés de chiffrement inaccessibles. `security.origin.rejected` — Origine de requête refusée. | Protection ciblée, métadonnées minimales, agrégation des refus fréquents. |
| Système et notifications | `system.health.degraded` — Vérification d’état dégradée. `notifications.stream.failed` — Flux de notifications interrompu. | Éviter la récursion entre les erreurs de notification et leur propre badge. |

Les familles servent de contrôles groupés. Les événements individuels héritent de la famille et peuvent la surcharger. Une liste d’exceptions par ID suffit à mémoriser les choix. Un événement protégé affiche un verrou et sa raison. Regrouper les variantes n’implique jamais de fusionner échec partiel, échec terminal et réussite lorsque la destination ou la gravité doit différer.

## 4. Architecture minimale et performante

1. **Étendre le catalogue avec des IDs, garder l’autorisation exacte de projection.** Pour ILogger, utiliser d’abord `(category, OriginalFormat)` comme adaptateur des templates existants. Pour les nouveaux événements, passer un ID connu, éventuellement via `.NET EventId` avec définition statique. Pour les producteurs directs, introduire une entrée typée prenant l’ID et les champs prévus, en conservant l’API dédiée de synchronisation. Les templates console non catalogués et les bibliothèques restent hors du provider SQLite. Un template ajouté à une catégorie connue ne devient jamais collectable par simple préfixe.
2. **Charger et publier une politique immuable.** Réutiliser la persistance des réglages de journalisation, avec version et exceptions validées. Charger une fois au démarrage puis construire et publier atomiquement un snapshot après une sauvegarde réussie. Le snapshot contient le minimum, l’état/expiration du diagnostic et les décisions pré-résolues par ID. Un test de seuil et un accès constant suffisent sur le chemin chaud. Le versionnement évite qu’un client plus ancien écrase les choix récents. Aucune lecture SQLite par émission. Une configuration absente reprend les valeurs historiques.
3. **Prendre la décision avant formatage et persistance.** Pour un événement optionnel, vérifier la destination, l’autorisation d’événement et le seuil effectif avant la projection et la mise en file, ou avant la connexion pour un producteur direct. Le diagnostic peut abaisser le seuil uniquement pour les événements prévus, sans réactiver une famille ou un événement explicitement désactivé. À expiration, appliquer le seuil permanent aux nouvelles admissions. Le buffer existant peut terminer ses écritures déjà admises. Conserver ses limites et sa protection anti-récursion.
4. **Préserver des chemins indépendants pour Historique et les protections vitales.** Maintenir les écritures de résultats de synchronisation et leurs règles de rétention hors de la politique Logs. Les défauts critiques de démarrage, de chiffrement, de migration et d’intégrité gardent une sortie opérationnelle même si SQLite est indisponible, avec des champs minimaux. Une éventuelle copie SQLite de sécurité passe par une liste fermée, une politique explicite de seuil et des protections contre les rafales. Préserver la décision métier initiale même si le journal ordinaire ne peut pas écrire. Préserver les audits transactionnels indispensables jusqu’à décision en connaissance de leur garantie d’atomicité.
5. **Persister l’identité indépendamment du type.** Ajouter une colonne nullable `event_id` seulement si la recherche et la lecture structurée la justifient pour l’ensemble des nouvelles lignes. Sinon, commencer par l’enveloppe structurée déjà disponible. Garder `event_type` comme contrat de périmètre, y compris les valeurs historiques et les anciennes lignes. Projeter des champs typés limités. Aucun backfill des anciens messages libres. Les badges restent calculés à partir des événements Logs effectivement persistés et non lus, avec niveaux canoniques et préférences Badge*. Une désactivation arrête les futures admissions. Elle ne modifie ni les lignes existantes ni rétroactivement leur éligibilité au badge.

### Décision sur la console Docker

**Périmètre recommandé pour la première version : Logs persistés.** La console continue à recevoir les événements autorisés par sa configuration de niveau, y compris framework, démarrage et sorties shell. L’interface indique ce périmètre à côté des options. Cette décision maintient le dépannage d’un conteneur dont la base ne démarre plus et préserve le comportement courant. Elle ne résout pas la confidentialité du corps HTTP Torznab, qui relève d’une correction de contenu de la console.

Étendre ultérieurement la sélection à la console demanderait des réglages par destination, des IDs disponibles dès le bootstrap et une décision explicite pour les providers externes. Le filtre ILogger de niveau et catégorie ne voit pas le template individuel. Une politique événementielle console exige un provider/adaptateur qui inspecte l’état ou des appels typés. Elle doit préserver les événements critiques, les gardes de confidentialité et les attentes des utilisateurs de collecteurs Docker. Ne pas la coupler au premier déploiement.

## 5. Mise en œuvre progressive

| Étape | Complexité | Vérification et risque principal |
|---|---|---|
| 1. Catalogue et contrats, sans changement visible | Moyenne | Rapprocher les 25 couples exacts et les chemins directs. Tester ID unique, alias, traduction et refus d’un template imprévu. Risque de changer le comportement en assimilant catégorie et permission. |
| 2. Cohérence Logs/Historique et badge | Moyenne à élevée | Périmètre, niveaux/alias, compteur exact, curseur par ID, invalidation après écriture/purge, réponses tardives et deux onglets. Risque de notifications répétées ou sautées lors de la migration du curseur. |
| 3. Politique mémoire et paramètres persistants | Moyenne | Vérifier valeurs par défaut, échec de sauvegarde, mises à jour concurrentes, seuil × événement × destination, diagnostics temporaires à horloge contrôlée et aucune lecture de réglages par entrée. Risque de perdre une protection lors d’un remplacement de snapshot. |
| 4. Raccorder les écritures directes optionnelles, puis exposer l’interface | Moyenne à élevée | Vérifier absence de doublons, persistance à chaud, échec d’écriture sans impact métier, audits protégés et compatibilité aux anciennes lignes. Risque de modifier les garanties transactionnelles. |
| 5. Ouvrir de nouvelles collectes par petits lots | Variable par famille | Nettoyer la projection des champs avant activation. Vérifier volume des rafales posters et RSS, contention SQLite, saturation, nombre d’événements par badge et absence de régression de rétention. Mesurer séparément le volume console. |

Les risques dominants sont la duplication d’un événement entre deux entrées SQLite, l’élargissement du contenu sensible, la dépendance de l’activité métier à une écriture de journal et la perte d’alertes à la migration du curseur. La compatibilité par défaut se vérifie avec un inventaire de référence des destinations et tests ciblés, sans benchmark de traitements métier pendant A0.

## Addendum L1/L2

Les totaux ci-dessus décrivent l’instantané A0 historique. Dans le CSV, seules
les entrées affectées par L1 sont actualisées. Le blocage CSRF redondant et
l’ancien avertissement du wrapper Arr ont été retirés. L’alerte console
centralisée pour les écritures refusées a été ajoutée. L’inventaire actualisé
compte 456 sites. Les 57 sites directs de Logs et les 26 sites de projection
restent présents.

[Catalogue L2 et correspondance des sites](logging-event-catalog.md).
