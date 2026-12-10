# Matching V3 — M4-F, enrichissement adaptatif hors ligne

Le runner `exactComparison` ajoute un objet `Enrichment` à la comparaison. Le plan est calculé après la voie exacte M3, le classement M4-A, les faits M4-B, l’admission par famille M4-C et la comparaison des homonymes M4-E. Il ne modifie aucun de ces résultats. Il identifie la proposition éventuelle, les rivaux encore plausibles, les identités exclues, les preuves manquantes et l’enrichissement existant susceptible de les fournir. Il n’exécute aucun appel.

## Priorité et arrêts

| Disposition | Interprétation et suite du rejeu |
| --- | --- |
| `Protected` | Identité établie, lock ou association manuelle. Aucune demande. |
| `Resolved` | Identité déjà admissible après les contrôles de famille. Aucune demande supplémentaire. |
| `CoverageInsufficient` | Couverture non attestée, limite de collecte déjà dépassée ou jeu apparenté absent du pool. L’enrichissement d’un sous-ensemble ne répare pas cette couverture. La reprise éventuelle relève de M5. |
| `DefinitiveContradiction` | Incompatibilité établie, conflit d’identité ou veto de portée. Les identités exclues ne sont pas enrichies. Un titre de recherche approximatif peut rester réparable par un alias propriétaire, tandis qu’une édition absente garde son statut de preuve manquante. |
| `PotentiallyResolvable` | Au moins un enrichissement pertinent reste envisageable. Réévaluer avec la nouvelle preuve typée, le pool complet et les mêmes règles. La réussite de la collecte ne vaut pas résolution. |
| `EvidenceUnavailable` | Aucun chemin discriminant disponible dans les captures et capacités actuelles, ou demande déjà tentée, contradictoire ou hors budget. Une preuve fournie ultérieurement peut être rejouée. |

Le plan privilégie les preuves de portée discriminantes. Les alias propriétaires viennent ensuite quand ils peuvent lever une incertitude sur le titre. L’ordre ne dépend pas du score. Les demandes sont regroupées par identité canonique, capacité et portée. La présence de plusieurs variantes de titre ou de requête ne multiplie pas les demandes.

Le runner accepte facultativement un `EnrichmentState` avec les tentatives déjà observées, les projections disponibles pour ce rejeu et le budget logique restant lorsqu’il est connu. Une tentative insuffisante, indisponible, contradictoire ou déjà observée ne déclenche pas la répétition de la même demande. Dans une collision, l’absence d’une preuve nécessaire chez un rival peut rendre cette voie inexploitable pour les autres. Une autre voie indépendante reste visible si elle peut encore apporter un discriminant. Les contre-exemples montrent aussi qu’un refus explicite d’épisode arrête la demande.

## Capacités réutilisées

| Famille | Plan et condition de réévaluation |
| --- | --- |
| TV et émissions | P5/P6B fournit les détails du programme, les alias, les liens externes et la structure. Les épisodes et dates n’entrent en jeu que si la demande porte sur cette saison, cet épisode ou cette diffusion. Sans détails typés du programme, le plan commence par cette attestation. Pour une année hypothétique ou un homonyme temporel, le plan demande la première diffusion indépendante du témoin lié. Une date d’épisode et un identifiant externe seul ne la remplacent pas. |
| Films | P6C fournit les alias propriétaires. Si une année d’œuvre est qualifiée et que le millésime doit départager plusieurs films, l’historique de sorties du mécanisme P6A peut documenter une première sortie originale, une sortie locale ou une ressortie. Le plan exprime la preuve attendue. Il ne présume pas que `MovieExactYearPriority` ouvrirait son enrichissement pour une collision identique ni que la capture suffit à rejouer une décision film complète. |
| Jeux | Les adaptateurs IGDB/RAWG projettent plateforme, édition et relations lors de la collecte. Une projection figée disponible peut compléter une donnée manquante. Le plan ne suppose aucune capacité de détail autonome pour compléter une projection manquante. Une édition déjà perdue dans le contexte de la release doit être rétablie dans ce contexte. |
| Anime, audio et imprimé | Les détails Jikan peuvent vérifier structure et relations dans leur budget existant. Les projections audio et imprimées ne sont réutilisables que si elles ont été capturées. Un artiste, ISBN ou numéro absent du contexte de release exige une preuve de ce côté. Les données d’un candidat ne la remplacent pas. |

Les limites restent celles des mécanismes existants. P5/P6B prévoit 6 identités et 30 requêtes logiques dans le parcours standard, 12 identités et 40 requêtes dans le parcours étendu qualifié, avec au plus 2 replis d’alias. Les films gardent la fenêtre d’alias de 6 identités et le plafond nominal de 12 du collecteur. Jikan garde 5 identités à enrichir et 12 requêtes logiques. Le plan vérifie une borne inférieure sur les demandes et le solde capturé quand il existe. La faisabilité exacte d’un chemin à plusieurs requêtes et la gestion du budget restent à M5.

## Rejeux et témoins

Les **36 références précédentes et les 9 contre-épreuves M4-E** conservent champ par champ les décisions V2/V3, les scores, les marges, les preuves et les protections. Les deux contrôles des associations manuelles conservent également leur résultat. L’inversion des pools et des premières diffusions capturées produit une sortie identique.

| Témoin | Résultat et preuve manquante |
| --- | --- |
| The Americans | Le plan conserve les trois rivaux, dont `82553` sans année. Il demande les détails typés pour établir les liens et les premières diffusions indépendantes. La projection disponible ne les démontre pas et l’abstention reste inchangée. |
| L’Impératrice et Mayans M.C. | Les identités `131488` et `76231` restent respectivement candidates. Le millésime hypothétique nécessite un lien catalogue vérifié et une première diffusion observée chez le témoin. Les projections antérieures ne suffisent pas à les établir. |
| Normal, Annihilation, The Running Man et Silent Night | L’historique original et local est la piste disponible côté film. Les collisions restent ouvertes. Les contrôles manuels de Normal et Annihilation ne génèrent aucune demande. |
| Éditions et plateformes de jeux | Une incompatibilité de plateforme ou d’édition connue n’est pas à réenrichir. Un rival à l’édition inconnue reste plausible. Returnal et les relations absentes du pool restent bloqués sur la couverture. |
| Frankenstein (2025), TMDB film `1062722` | Association manuelle protégée, aucune demande. Le pool automatique complet n’est pas disponible. |
| V (1983), TMDB TV `14141` | Association manuelle protégée, aucune demande. L’utilisateur confirme que le titre initial contenait 1983, conservé dans le titre nettoyé « V 1983 ». Il a renommé la release en « V » avant de sélectionner la fiche de 1983. Le titre brut complet initial n’est plus disponible avec certitude. Anomalie potentielle du parsing à reproduire en **M4-G**, avec un titre brut attesté. Aucun changement de parsing dans M4-F. |

Les simulations ajoutent des preuves suffisantes, insuffisantes ou contradictoires. Deux premières diffusions indépendantes et compatibles avec leur identité permettent à la politique existante de départager les cas synthétiques qualifiés. Un seul relevé, ses copies ou des valeurs contradictoires ne suffisent pas. Une couverture partielle, un conflit définitif et une association manuelle arrêtent le plan. Les propositions issues des projections historiques indiquent les données manquantes. Elles ne démontrent aucune nouvelle identification réelle.

Les **237 tests ciblés** passent, ainsi que le build Release du runner et `git diff --check`. Les fichiers de rejeu restent locaux dans `tools/parser-benchmark/local/m4-f/`. V2 demeure actif et conserve ses budgets et ses décisions. Aucun appel fournisseur réel, changement de seuil, migration, rematching, commit ou push. M4-G n’a pas été commencé.
