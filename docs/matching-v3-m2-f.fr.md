# Matching V3 — M2-F, qualification finale du Parsing V3

**Verdict GO pour publier le périmètre M2 sur `dev`, puis ouvrir M3 dans un lot distinct.** Les suites backend et Python Parsing/Matching concernées passent. Le défaut hérité du comparateur CLI vidéo est reproduit sur la base Git et reste une limite de l’outil. Aucun commit ni push n’a été effectué. [Roadmap officielle](matching-v3-roadmap.fr.md)

## Bilan consolidé

| Lot | Résultat vérifié en M2-F |
| --- | --- |
| M2-A | Les deux corpus figés représentent 8 620 lignes, 5 782 releases distinctes et 2 838 entrées communes. Les sorties historiques restent séparées des 13 champs recalculés. |
| M2-B | Les 12 corrections démontrées sont confirmées. La liste exhaustive des écarts depuis M2-A contient toujours les mêmes 63 releases et les mêmes valeurs. |
| M2-C | Les spans temporels, rôles, hypothèses et contradictions sont identiques à M2-E. Aucune promotion de l’année hypothétique dans les requêtes V2. |
| M2-D | Quatre refus Spectacle deviennent routables en TV. La collection Nintendo DS sans identité s’abstient et l’association manuelle de la Nintendo SNES reste protégée. Sacrifice conserve sa route TV. La TV de Dragon Ball Super Beerus et les associations de Kokoriko et Docteur restent protégées. |
| M2-E | Les lectures de parsing, routage et préparation des requêtes sont partagées par tentative. Les différences de catégorie de lecture qui portent une information propre à une famille sont conservées. |
| M2-F | L’unique changement du code après M2-E retire la fermeture allouée inutilement dans le parsing standard. Le chemin qualifié autonome évite également de créer une lecture mise en cache quand elle n’est utilisée qu’une fois. Aucune sortie fonctionnelle ne change. |

| Champ | Écarts vs M2-A, 1er déc. | Écarts vs M2-A, 3 déc. | Écarts vs M2-A, union |
| --- | ---: | ---: | ---: |
| TitleClean | 8 | 7 | 9 |
| Year | 4 | 3 | 4 |
| Edition | 20 | 21 | 26 |
| EpisodeSubject | 27 | 28 | 32 |
| ReleaseGroup | 2 | 1 | 2 |
| Resolution | 1 | 1 | 1 |
| Season, Episode, AirDate, BroadcastYear, Source, Codec, MediaType | 0 chacun | 0 chacun | 0 chacun |
| **Releases distinctes modifiées** | **52** | **53** | **63** |

**Écarts vs M2-E : zéro** sur les 13 champs, les qualifications temporelles, les routes conditionnelles et les requêtes V2. Les douze témoins M2-D concordent. Les 8 957 propositions retenues dans les routes des deux corpus et les cinq des témoins ont conservé texte, année, provenance, statut de l’année et portée. La projection conditionnelle de l’union conserve 5 780 routes et les deux abstentions ROM de M2-D. La seconde abstention reste conditionnelle à l’absence d’identité manuelle. Les corpus figés ne permettent pas de reconstituer le contexte historique complet de routage.

Les 112 060 champs du rejeu final concordent avec les empreintes de projection M2-E. Les empreintes de qualification et les sorties JSONL de routage coïncident également. La source du parser final a l’empreinte `a301482b939add8d80d66e3c2fa3e082d10ee2126faad3af7b03ca4eff1e72b0`. Base Git `c9993f49d1dcd1436df8420cf1bcfb0dda0ef9c3`, SDK `10.0.404`. Les preuves détaillées restent locales dans `tools/parser-benchmark/local/m2-f/`, dont `controle.json`, `query-stats.json` et les manifestes des deux corpus.

[Audit M2-A](matching-v3-m2-a.fr.md) · [Corrections M2-B](matching-v3-m2-b.fr.md) · [Temporalité M2-C](matching-v3-m2-c.fr.md) · [Routes M2-D](matching-v3-m2-d.fr.md) · [Contrat M2-E](matching-v3-m2-e.fr.md)

## Revue technique

- **Isolation.** Le contexte et son cache sont créés pour un titre brut et une tentative. Aucun cache de lecture global ou partagé entre requêtes n’est ajouté. Le chemin TV copie la projection quand la saison calendaire doit être traduite pour la recherche. Les lecteurs du même contexte dans le worker sont séquentiels, et le rejeu réutilise le contexte seulement si le titre brut concorde. Le snapshot et la révision restent contrôlés avant publication. Les transactions, locks, contrôles d’identité existante et corrections manuelles sont inchangés.
- **Travail partagé.** Le parsing catégorisé est réutilisé entre routage, génération de requêtes et enrichissement. Jikan partage sa lecture et son contexte entre requête et classement. Le parcours bande dessinée partage la lecture du titre et de l’année. Les lectures avec des règles différentes, les titres transformés par un adaptateur et la comparaison de deux releases par P4 gardent des entrées distinctes.
- **Allocation corrigée.** Le premier profil soulevait environ 98 octets supplémentaires par parsing standard entre M2-D et M2-E. La fermeture de qualification capturait des variables du chemin commun avant même la branche optionnelle. Elle est maintenant créée dans un helper appelé uniquement si la qualification est demandée. Aucun raccourci de parsing, seuil, veto ou budget n’a changé.
- **Compatibilité.** Le diff garde les types de réponse et les 13 champs sérialisés. Aucune migration, modification des tables, configuration d’API ou mutation de catégories n’entre dans le lot. Les fixtures d’identité, d’abstention, de concurrence, de budget et de publication restent dans la suite. Les anciens helpers historiques supprimés du runner ne sont reliés à aucun chemin de production.

## Performances

Mesures Release sur Arm64, SDK 10.0.404 et runtime .NET 10.0.15. Le benchmark standard existant a exécuté 10 passes mesurées après 3 chauffes par corpus et par binaire. Les allocations sont rapportées par ligne.

| Parsing standard | Médiane M2-A → M2-F | P95 M2-A → M2-F | Octets par ligne M2-A → M2-F |
| --- | ---: | ---: | ---: |
| 1er décembre | 34,5 → 47,0 µs | 161,2 → 180,0 µs | 44 737 → 80 616 |
| 3 décembre | 32,8 → 49,7 µs | 156,1 → 171,0 µs | 44 741 → 81 477 |

Le temps cumulé passé dans le parseur par le runner augmente de 31 % sur chaque corpus depuis M2-A. Les allocations augmentent de 80 à 82 %. Cette hausse est antérieure au raccordement M2-E, comme le montre la comparaison du binaire M2-D au binaire final ci-dessous. La mesure cumulée ne ventile pas le coût par règle.

Comparaison M2-D → M2-F sur les 8 620 lignes réunies, avec 3 chauffes et 7 passes mesurées par parcours. Temps et allocations médians, arrondis.

| Parcours | Temps par passe | Octets par ligne |
| --- | ---: | ---: |
| Parsing standard | 417,3 → 419,9 ms | 88 541 → 88 541 |
| Parsing avec qualification temporelle | 441,4 → 445,4 ms | 93 086 → 93 239 |
| Préparation du matching mutualisée | 1 306,6 → 747,4 ms | 291 109 → 160 847 |

La mutualisation réduit de 43 % le temps et de 45 % les allocations dans le parcours local mesuré, qui combine routage, génération de requêtes et préparation des entrées de matching, dont une relecture TV. Les trois parcours conservent leurs sommes de contrôle entre M2-D et M2-F. Les mesures des deux tableaux proviennent de runners et de profils de chauffe différents. Le benchmark de préparation exclut le réseau, SQLite et la publication. Il ne chiffre pas le gain du worker complet. Les mesures brutes restent dans `tools/parser-benchmark/local/m2-f/`.

## Tests, build et éléments non évaluables

- **Backend Release : 3 216 réussis, zéro échec**, après la correction d’allocation. Le rejeu des fixtures de décision V2 est couvert notamment par les suites P6A/P6C/P7, les contrats jeux et la réutilisation P4. Elles incluent jeux de réponses figés, contrôles homonymes, refus de concurrence et corrections manuelles. Les fichiers d’export et de labels du rejeu P7 optionnel ne sont pas disponibles sur cette machine. La justesse sur ces captures n’est donc pas requalifiée.
- **Python : 47/47** pour le benchmark du parser, le runner d’identification et les contrats de capture. **3/3** pour le comparateur du benchmark Matching. Le CLI historique `tools/test_matching_v2.py` donne **12/13** avec le socket local autorisé. Son test de comparaison dépend de `matchingReplayComparison.js`, déjà absent de `HEAD`. Le test reproduit la même erreur sur une extraction de la base Git. Ce défaut hérité n’a pas été modifié.
- **Build Release** et `git diff --check` vérifiés. Les dépendances de build .NET utilisent les restaurations locales disponibles. Les tests de transport utilisent des doubles ou le socket local. Aucun appel fournisseur n’a été lancé.

Les **444 groupes suspects** restent à qualifier. Le **snapshot exact du 10 décembre de 5 504 releases** manque toujours. **P0-B IGDB reste en observation**. Les associations historiques discordantes, notamment Docteur, Kokoriko, Cash et Deux sur la balançoire, gardent une origine inconnue. Ces limites n’invalident ni la reproduction des corrections ni la conservation des gardes. Elles ne permettent pas de déduire une amélioration globale de l’identification ni de rouvrir des associations existantes.

## Périmètre publiable

La liste ci-dessous est calculée contre `HEAD` et inclut les nouveaux fichiers de source, de tests et de documentation. Le fichier historique de l’outil est supprimé. La vérification inclut les fichiers non suivis. Les corpus, preuves brutes, snapshots, captures, binaires de test et rapports de mesure privés restent ignorés. Les références aux artefacts locaux figurent sous forme de chemins documentaires.

- `docs/matching-v3-corpus.fr.md`
- `docs/matching-v3-m2-a.fr.md`
- `docs/matching-v3-m2-b.fr.md`
- `docs/matching-v3-m2-c.fr.md`
- `docs/matching-v3-m2-d.fr.md`
- `docs/matching-v3-m2-e.fr.md`
- `docs/matching-v3-m2-f.fr.md`
- `docs/matching-v3-roadmap.fr.md`
- `src/Feedarr.Api.Tests/ContextualVideoRoutingTests.cs`
- `src/Feedarr.Api.Tests/SharedTitleInterpretationTests.cs`
- `src/Feedarr.Api.Tests/TitleParserLexicalRefinementTests.cs`
- `src/Feedarr.Api.Tests/TitleParserSuffixSequenceTests.cs`
- `src/Feedarr.Api.Tests/TitleParserTemporalEvidenceTests.cs`
- `src/Feedarr.Api/Services/Matching/GameCandidateAdapter.cs`
- `src/Feedarr.Api/Services/Matching/JikanCandidateAdapter.cs`
- `src/Feedarr.Api/Services/Matching/LocalIdentityReuse.cs`
- `src/Feedarr.Api/Services/Matching/PrintCandidateAdapter.cs`
- `src/Feedarr.Api/Services/Matching/Replay/MatchingReplayService.Anime.cs`
- `src/Feedarr.Api/Services/Matching/Replay/MatchingReplayService.cs`
- `src/Feedarr.Api/Services/Matching/SearchCandidateGenerator.cs`
- `src/Feedarr.Api/Services/Matching/TelevisionEvidence.cs`
- `src/Feedarr.Api/Services/Matching/TelevisionSearchInput.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchRoutingContext.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchService.AnimeV2.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchService.PrintV2.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchService.RoutingQualification.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchService.VideoV2.cs`
- `src/Feedarr.Api/Services/Posters/PosterFetchService.cs`
- `src/Feedarr.Api/Services/Title/ParsedTitle.cs`
- `src/Feedarr.Api/Services/Title/TitleInterpretation.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Context.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Editions.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Episodes.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Game.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.SearchMetadata.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Suffix.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.Temporal.cs`
- `src/Feedarr.Api/Services/Title/TitleParser.cs`
- `tools/parser-benchmark/IdentificationRunner/CaptureComparison.cs`
- `tools/parser-benchmark/IdentificationRunner/HistoricalAdapter.cs` (suppression)
- `tools/parser-benchmark/IdentificationRunner/IdentificationRunner.csproj`
- `tools/parser-benchmark/IdentificationRunner/Program.cs`
- `tools/parser-benchmark/IdentificationRunner/RunnerRouting.cs`
- `tools/parser-benchmark/Runner/Program.cs`
- `tools/parser-benchmark/benchmark.py`
- `tools/parser-benchmark/identification.py`
- `tools/parser-benchmark/provider_capture.py`
- `tools/parser-benchmark/tests/test_identification.py`
- `tools/parser-benchmark/tests/test_provider_capture.py`
