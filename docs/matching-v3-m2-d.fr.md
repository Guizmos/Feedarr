# Matching V3 — M2-D, typage et routage

Quatre releases Spectacle auparavant refusées entrent désormais dans le parcours TV existant. Une collection ROM classée Film et sans identité existante s’abstient avant la collecte. Les catégories affichées, le parsing historique et les chemins d’identité établis sont conservés. [Corpus de non-régression](matching-v3-corpus.fr.md)

## Qualification interne et parcours

| Niveau | Source et rôle |
| --- | --- |
| Catégorie de classement | La catégorie fonctionnelle provient du classement existant et pilote l’affichage. Les catégories standard Torznab constituent un indice indépendant, avec détection des familles incompatibles. |
| Type parsé | `TitleParser` conserve sa projection par catégorie. Ainsi, `movie` pour Film, Animation ou Spectacle peut être une valeur dérivée du classement. Les lectures lexicales série et émission produisent des indices de structure et la qualification M2-C distingue dates d’épisode et autres mentions calendaires. |
| Famille et type proposé | La qualification interne combine le classement, la structure, les marqueurs de forme et les namespaces établis. Un film documentaire ou d’animation relève du catalogue vidéo. Une animation épisodique peut relever de la TV générale et une entrée Anime conserve le catalogue dédié. Un spectacle unitaire reste une proposition de forme quand la preuve se limite au routage disponible. |
| Type de recherche | `ResolveVideoType` conserve le résolveur vidéo existant avec les cas contextualisés ci-dessous. `SearchCandidateGenerator` continue à générer les requêtes à partir de la catégorie de parsing. Le chemin V2 reparse sous série/émission lorsque le routeur a choisi TV. Les adaptateurs spécialisés restent les mêmes. |

La qualification de développement expose le type parsé, les familles standard, la famille de catalogue, le type d’œuvre proposé, le type de recherche et le namespace établi, avec provenance, confiance et contradictions. Un namespace établi indique une protection d’identité, indépendamment de la justesse historique de cette association. L’inspection hors ligne distingue un résolveur qui propose une recherche et un worker qui conserve l’identité avant toute recherche. [Qualification](../src/Feedarr.Api/Services/Posters/PosterFetchService.RoutingQualification.cs) · [Génération existante](../src/Feedarr.Api/Services/Matching/SearchCandidateGenerator.cs)

### Règles opérationnelles

- **Spectacle récurrent.** Lever le seul refus « famille Movies contre preuve TV » quand une saison ultérieure explicite, sans épisode ou année d’œuvre retenue, est suivie d’une langue de release et corroborée par WEB, une résolution et un codec. Une date d’émission qualifiée relève d’une autre portée et ne déclenche pas cette exception. Les familles standard mélangées ou non vidéo, un namespace établi et les associations manuelles conservent leurs protections. Un test du worker confirme l’usage de `/search/tv` avec la catégorie Spectacle inchangée.
- **Marqueur isolé.** Dans les catégories vidéo génériques, une saison seule sans indice technique indépendant, date qualifiée ou famille TV standard ne suffit pas à conforter une proposition TV. Le test négatif inclut un S/E isolé. Dans les deux corpus, cette garde ne change aucune route conditionnelle.
- **Collections ROM.** La combinaison explicitant une collection ROM et une console, sans signature d’encodage vidéo, bloque l’auto-recherche d’un film ou d’un jeu individuel dans les entrées vidéo. La réutilisation locale est également écartée pour ces collections. Le parcours des autres donneurs reste celui d’avant M2-D, y compris pour les spectacles nouvellement routables. Une collection dont l’identité est déjà établie reste protégée.
- **Branches spécialisées.** La qualification des jeux réutilise la portée du générateur IGDB/RAWG. Les mentions PC et console sont des revendications textuelles, le portage et la recompilation décrivent une provenance de distribution, et l’édition commerciale ou un DLC autonome décrivent une portée de contenu. Un compte de DLC inclus ne qualifie pas un DLC autonome. Le nom de plateforme, la présence d’un port ou l’édition ne changent ni la branche ni ses preuves d’acceptation. Le format Jikan reste un indice propre à l’anime. Un tag documentaire décrit la forme de l’œuvre sans décider à lui seul entre un film et un programme.

## Témoins avec métadonnées de routage

Les douze lignes ci-dessous proviennent d’une lecture ciblée en lecture seule de l’instance locale. Les valeurs d’identité et de catégories standard ont été projetées sur le même objet d’entrée que le routeur. Le rejeu n’a lancé aucune collecte. La colonne « avant » décrit la sortie du résolveur vidéo précédent avec les données du témoin. En production, la protection de l’identité s’applique en amont du résolveur.

| Témoin | Type parsé | Avant | Décision M2-D |
| --- | --- | --- | --- |
| Sacrifice S02E10 · `32101` | `movie` | TV | TV conservée. L’indice d’épisode rapproche l’œuvre d’une série, sans reclasser Film. |
| Dragon Ball Super Beerus S01E07 · `29389` | `movie` | TV | Association TV TMDB `312359` protégée. La classification Animation et le type parsé ne justifient aucune réassociation ni redirection vers Jikan. |
| Comedy Class S02 · `66836`, `66837` | `movie` | Refus | TV pour deux releases, sous Spectacle. La famille standard Movies demeure visible comme contradiction de classement. |
| Jamel Comedy Club S15/S14 · `77232`, `77234` | `movie` | Refus | TV pour deux releases, sous Spectacle. L’équivalent S14 est aussi documenté dans M0. |
| Dieudonné Spectacles Intégrale / Les Vamps Intégrale · `31838`, `31987` | `movie` | Refus | Refus conservé. Un pack et l’absence d’année exploitable ne prouvent pas la portée d’une œuvre unitaire. |
| Nintendo DS ROMs Set · `37220` | `movie` | Film | Abstention, collection sans identité unitaire. |
| Nintendo SNES ROMs Set · `37214` | `movie` | Film | Association manuelle protégée. Le même brut sans identité recevrait l’abstention. |
| Kokoriko · `101936` | `movie` | Film | Titre et année `Kokoriko` / 2023 conservés. Indice de spectacle unitaire, association TMDB movie `227640` protégée. Aucun élément n’attribue la publication historique au routeur. |
| Docteur · `82403` | `movie` | Film | Association existante protégée, cause de la discordance toujours inconnue. |

Le résultat sur ces témoins est **cinq changements opérationnels** : quatre refus récupérés vers TV et une recherche Film remplacée par une abstention. Une route TV, deux abstentions et quatre associations protégées sont conservées. Aucun de ces résultats ne constitue une nouvelle proposition d’identité fournisseur. Témoins de routage (artefact local `tools/parser-benchmark/local/m2-d/routing.jsonl`)

## Rejeu et limites

Les deux corpus figés ont été rejoués, soit **8 620 lignes, 5 782 releases distinctes**. Les **13 champs** et les qualifications temporelles sont identiques à M2-C. Les corpus de parsing ne conservent ni les catégories Torznab détaillées, ni les identités établies, ni le canal RSS. Ils permettent d’exécuter le code réel du routeur sur un scénario conditionnel avec ces valeurs absentes, mais **le routage historique complet reste non évaluable sur cette union**. Les douze témoins ci-dessus constituent un contrôle séparé et ne s’ajoutent pas à son dénominateur.

| Transition conditionnelle | 1er déc. | 3 déc. | Union |
| --- | ---: | ---: | ---: |
| Film vers film | 1 746 | 1 819 | 2 537 |
| TV vers TV | 1 906 | 1 918 | 2 572 |
| Jeu vers jeu | 142 | 187 | 187 |
| Abstention conservée | 414 | 484 | 484 |
| Film vers abstention | 2 | 2 | 2 |

Les deux différences conditionnelles sont les mêmes collections ROM dans chaque corpus. Pour la collection Nintendo SNES, la preuve locale de l’association manuelle prime dans le parcours réel. Les refus Spectacle corrigés exigent le contexte standard Movies qui manque au scénario conditionnel. Les décisions évaluées sur les 2 838 entrées communes sont identiques pour les deux projections.

Validation sur `dev`, base Git `c9993f4`, SDK `10.0.404` avec les lots précédents locaux. **1 063 tests .NET ciblés réussis**, incluant garde-fous transactionnels, réutilisation locale, routage et parsing. Le runner d’identification existant a reçu un mode de développement `-p:RoutingOnly=true`, sans adaptateur historique ni accès réseau. Deux tests Python du mode historique restent en erreur parce qu’il cherche `GetTmdbCandidatesAsync`, méthode déjà absente de la base Git. Ce mode historique et ses tests restent hors du changement de routage. Synthèse (artefact local `tools/parser-benchmark/local/m2-d/synthese.json`) · Écarts conditionnels (artefact local `tools/parser-benchmark/local/m2-d/ecarts-conditionnels.json`) · [Tests de routage](../src/Feedarr.Api.Tests/ContextualVideoRoutingTests.cs)

Les seuils, le scoring, les stratégies de collecte, les budgets et les API ne sont pas modifiés. Aucune écriture en base originale, aucun appel fournisseur, reparse persistant, rematching, commit ou push. Le raccordement au contrat commun reste prévu en M2-E.
