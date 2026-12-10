# Matching V3 — M2-E, contrat partagé Parsing/Matching

Les lectures du titre brut sont désormais mutualisées par tentative. Le rejeu des **8 620 lignes** (5 782 releases distinctes) retrouve à l’identique les **13 champs**, les qualifications temporelles et les routes conditionnelles de M2-D. Les propositions de recherche et les requêtes retenues par le plan hors ligne sont identiques, y compris sur les douze témoins de routage. [Baseline M2-D](matching-v3-m2-d.fr.md)

## Contrat et intégration

`TitleInterpretation` ancre le contexte au titre brut exact. Chaque catégorie de parsing reçoit au plus une lecture dans ce contexte. `TitleReading` fournit la projection `ParsedTitle`, les segments de titre, d’édition et de sujet dont l’alignement dans le brut est unique, et les occurrences M2-C évaluées à la demande à partir de la même lecture. Les spans sont exprimés dans le titre brut. Une projection reste utilisable quand une réécriture du texte ou plusieurs occurrences empêchent de lui attribuer un span unique. Le routage et l’inspection consomment ce même contexte et réutilisent `RoutingQualification` M2-D pour la famille, le type, la portée, la provenance, la confiance et les contradictions.

`TitleParser.Parse` conserve sa projection publique de 13 champs. `ParseWithTemporalEvidence` et les consommateurs partagent sa logique de parsing. Le worker vérifie toujours son snapshot et sa révision. Si le titre relu diffère du titre qui a servi au routage, la lecture précédente ne peut pas être réutilisée. La projection TV qui retire une saison calendaire corroborée utilise une copie et préserve le parsing historique dans le contexte.

| Parcours | Lectures mutualisées | Lectures et règles conservées |
| --- | --- | --- |
| Vidéo, routage et génération | Le résolveur, la qualification, puis la collecte vidéo partagent le contexte lié au titre. La vérification Direct RSS, la génération et le contexte transmis au ranker réutilisent la même lecture catégorisée. | Le choix de la catégorie de parsing reste celui de V2. Une catégorie fonctionnelle et une catégorie de recherche distinctes justifient deux lectures. |
| TV et rejeu vidéo | La génération et l’enrichissement partagent les lectures série/émission. Une date de diffusion retenue suffit à sélectionner la lecture Émission, sans calculer aussi la lecture Série lorsque celle-ci est inutilisée. Le rejeu partage également la lecture entre génération, enrichissement et décision. | Le délai, les budgets, la collecte et l’ordre des variantes sont préservés. L’indice de délimitation d’année de V2 conserve exactement sa sémantique. Les rôles et contradictions M2-C demeurent disponibles indépendamment de cet indice. Une hypothèse conserve son statut. |
| Anime, jeux et imprimés | Jikan partage sa lecture après nettoyage des balises entre requêtes et structure. Le contexte de classement est construit une fois pour la collecte et la décision, dans le worker et le rejeu. Le parcours bande dessinée partage la lecture entre titre et année. L’inspection jeu réutilise la qualification d’édition de l’adaptateur sans générer de requêtes superflues. | Le texte Jikan nettoyé reste distinct du titre brut et les balises portent toujours leur provenance. Les règles auteur/ISBN, artiste, édition commerciale, DLC et variantes de distribution restent propres à leurs familles. Le chemin audio lit déjà le parsing une seule fois après extraction spécialisée. |
| Réutilisation locale et publication | Les protections et lectures transactionnelles sont conservées. | La comparaison de deux releases par P4 et les contrôles d’identité à écrire ont leurs propres entrées. Le partage par tentative ne transforme ni une requête ni une qualification en preuve de donneur. |

[Contexte et segments](../src/Feedarr.Api/Services/Title/TitleInterpretation.cs) · [Générateur](../src/Feedarr.Api/Services/Matching/SearchCandidateGenerator.cs) · [Lecture TV](../src/Feedarr.Api/Services/Matching/TelevisionSearchInput.cs) · [Routage](../src/Feedarr.Api/Services/Posters/PosterFetchService.RoutingQualification.cs)

## Rejeu et requêtes V2

Le binaire M2-D a été compilé et conservé avant les changements du moteur. Le même runner a ensuite évalué M2-D et M2-E sur les mêmes entrées. La comparaison englobe l’ordre, le titre, l’année, le niveau de preuve, la provenance et le suffixe de portée des propositions et des requêtes. Les routes comparées incluent les décisions de préservation. Les corpus figés fournissent des routes conditionnelles, avec les mêmes limites de métadonnées qu’en M2-D. La sélection des douze témoins utilise l’export ciblé de M2-D et aucune nouvelle lecture de l’instance active.

| Périmètre | Lignes | Requêtes de route comparées | Écarts de proposition, requête ou qualification de routage |
| --- | ---: | ---: | ---: |
| 1er décembre | 4 210 | 4 399 | 0 |
| 3 décembre | 4 410 | 4 558 | 0 |
| Témoins M2-D | 12 | 5 | 0 |

Les provenances primaire, numéro final ambigu, suffixe de distribution isolé, titre de programme hypothétique et suffixe de diffusion hypothétique coïncident. Dans les deux corpus, respectivement 625 et 651 requêtes de route portent une hypothèse d’année. Les corrections lexicales M2-B et les routes M2-D sont conservées, ainsi que les protections des témoins manuels et établis. Cette comparaison porte sur les propositions logiques. Elle ne contient aucune réponse fournisseur et ne mesure aucune décision d’identification nouvelle. Comparaison des requêtes (artefact local `tools/parser-benchmark/local/m2-e/query-stats.json`) · Synthèse du rejeu (artefact local `tools/parser-benchmark/local/m2-e/synthese.json`) · Témoins (artefact local `tools/parser-benchmark/local/m2-e/routing.jsonl`)

## Groupes de release

Les 444 suspicions se répartissent entre **133 locales terminales avec variante appariée**, **295 locales sans variante appariée** et **16 signatures terminales possibles sans groupe reconnu**. Les 428 locales appartiennent à la même source pseudonymisée, qui compte 430 signalements au total. Les variantes appariées étayent l’hypothèse d’un suffixe de distribution. Elles ne fournissent pas, à elles seules, un champ de provenance distinguant groupe et locale sur chaque release. Les 295 occurrences non appariées restent ambiguës. Les 16 signatures possibles demanderaient un groupe déclaré séparément ou une provenance qui identifie avec certitude le rôle du suffixe. Les composés légitimes comme `TEAM.ONE.FRENCH` restent protégés. Le champ `ReleaseGroup` est identique sur le rejeu. Qualification des 444 signalements (artefact local `tools/parser-benchmark/local/m2-e/groupes.json`)

## Dette des outils et validation

Le runner d’identification compile directement contre le code actuel. Il exécute la génération V2, les gardes d’identité et le classement sur les fixtures fournies. L’extraction de `GetTmdbCandidatesAsync` et la réflexion sur les helpers supprimés ont été retirées. L’ancien moteur est explicitement déclaré indisponible : aucune décision ni aucun plan historique n’est fabriqué, et les métriques historiques restent hors dénominateur. Les tests vérifient séparément les résultats V2 sur fixtures, la préservation des corrections manuelles et l’indisponibilité historique. Les comparaisons historiques archivées gardent leur provenance et leurs limites.

**1 184 tests .NET ciblés et 47 tests Python réussis.** Les empreintes de corpus, de projection et de qualification temporelle concordent avec M2-D, SDK `10.0.404`, base Git `c9993f4`. Empreinte du code du parseur `bccc1d3ee3480fa6258f3cb1ed9c534355d03185db6c9a27d019e6ae9536159d`. [Tests du contrat commun](../src/Feedarr.Api.Tests/SharedTitleInterpretationTests.cs)

Le stockage, les API, le scoring, les vetos et les budgets fournisseur sont inchangés. Aucun appel fournisseur, accès en écriture à la base originale, migration, rematching, commit ou push. M2-F reste à ouvrir.
