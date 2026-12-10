# Matching V3 — M3, priorité stricte des identités exactes

La politique exacte tourne uniquement dans le runner local d’identification. V2 conserve les appels, les projections, la décision active et la publication. Le runner reçoit un même contexte et un même pool figés pour les deux politiques. Il affiche la décision du ranker V2, l’issue exacte, son motif, les identités rivales et la décision effective V3.

## Règles d’admission

| Issue | Effet dans le rejeu |
| --- | --- |
| `Admissible` | L’identité exacte admissible a priorité sur le score. |
| `ScoringAllowed` | En l’absence de titre officiel exact rattaché à une identité, la décision provient du ranker existant. |
| `Abstain` | Couverture non démontrée, collision, contradiction ou preuves insuffisantes pour une identité exacte. Aucun résultat du score ne lève l’abstention. |
| `PreserveExisting` | Identité établie, lock ou correction manuelle. Aucune sélection de remplacement. |

- La provenance des titres et la ponctuation numérique reprennent les contrôles P6C. Le titre officiel ou l’alias doit appartenir à l’ID typé. La normalisation accepte les variantes d’accent et d’apostrophe déjà prises en charge. Les compositions reconnues et les titres principaux sans provenance suffisante peuvent garder un rival dans le pool. Les observations et alias d’un même ID canonique ne créent qu’un rival. Un lien externe commun à deux identités exactes distinctes bloque la résolution.
- Le contexte partagé M2 qualifie la portée temporelle. Un millésime de diffusion, de sortie locale ou d’édition ne devient pas une année originale. Les années concurrentes restent bloquantes. La politique conserve les homonymes sans année et les voisins dont l’écart reste dans la tolérance existante. Une année nue hypothétique ne permet pas de départager ces homonymes.
- Pour appuyer une hypothèse TV, le lien typé vérifié par `TelevisionEvidence` doit être accompagné de l’année de première diffusion effectivement observée chez le témoin indépendant. L’année doit coïncider exactement avec l’hypothèse et celle de l’identité évaluée. La liaison V2 seule accepte des dates proches. Un second alias, une seconde requête, un identifiant externe seul ou deux copies du même relevé ne suffisent pas. Une preuve d’épisode apporte la portée de l’épisode.
- Les contradictions du ranker et les preuves de portée des adaptateurs sont réutilisées. Les décisions exactes ne dépendent pas du score ni de sa marge. Les contrôles portent notamment sur la structure TV/anime, la plateforme PC et l’édition de jeu, l’artiste et la forme audio, l’œuvre ou l’édition imprimée. Une portée sans preuve reste en abstention sur la voie exacte. Les revendications RSS d’identité sont conservées sous les garde-fous existants.
- La couverture doit être attestée à l’entrée pour le pool et les enrichissements pertinents. Le nombre de résultats et l’absence d’erreur HTTP ne démontrent pas cette couverture. Le principe P6A de priorité sur la marge est repris avec les vetos de P6C/P7. L’historique de sorties utilisé par `MovieExactYearPriority` reste propre au parcours V2 et n’est pas reconstitué à partir d’une date de recherche.

## Rejeu des témoins figés

Le ranker V2 et la voie exacte reçoivent les mêmes lignes dans chaque comparaison. Les cinq pools vidéo sont les projections `sameTitle` des collectes M0 et du rejeu `focus` antérieur pour *Mayans M.C.*. Le champ `Complete` historique qualifie la collecte. Les traces ne contiennent pas l’intégralité des objets enrichis ni leurs corps de réponse. Le tableau distingue le rejeu de cette projection des observations V2 historiques et des cas non évaluables au niveau du pipeline complet.

| Témoin | V2 sur l’entrée commune | Politique exacte V3 | Portée de la preuve |
| --- | --- | --- | --- |
| Normal | Ambigu | Abstention, six IDs exacts | Collision démontrée. La correction manuelle reste protégée dans le contrôle séparé. |
| Annihilation | Ambigu | Abstention, deux IDs exacts | Collision démontrée. La correction manuelle reste protégée dans le contrôle séparé. |
| The Americans | Ambigu | Abstention, trois IDs exacts, dont `82553` sans année | Le rival sans année reste plausible. L’hypothèse 2013 ne suffit pas. |
| L’Impératrice | Ambigu | Abstention, titre exact de `131488`, corroboration temporelle absente | Accents et apostrophe reconnus. La projection ne conserve pas de millésime indépendant vérifié. |
| Mayans M.C. | Ambigu | Abstention, titre exact de `76231`, corroboration temporelle absente | Le rejeu antérieur retrouve le faux négatif. La trace M0 s’arrête avant l’enrichissement. |
| Cash | Rejet | Rejet après évaluation V2, aucun titre officiel exact | Test isolé de l’ID historique. *Tango et Cash* et 1989 contredisent la cible de 2023. |
| Deux sur la balançoire | Rejet | Abstention et exclusion de `486310`, année de l’œuvre incompatible | Test isolé. Le titre concorde, l’ID observé date de 2007. L’œuvre de 1962 et la sortie française de 1963 restent distinctes. |
| Docteur | Rejet | Rejet après évaluation V2, aucun titre officiel exact | Test isolé de `935`. *Docteur Folamour* (1964) contredit *Docteur* (2019). |
| Kokoriko | Rejet | Rejet après évaluation V2, aucun titre officiel exact | Test isolé de `227640`. *Mingus in Greenwich Village* (2005) contredit *Kokoriko* (2023). La portée historique reste inconnue. |
| Returnal | Acceptation par le ranker sur la ligne manuelle isolée | Abstention, couverture incomplète | Contre-épreuve. L’acceptation du ranker sur une ligne n’est pas le résultat du parcours automatique V2, qui s’était déjà abstenu sur la couverture. |

Les quatre exclusions contrôlent les associations discordantes observées. L’origine de leur publication reste inconnue. Elles ne mesurent pas la capacité à retrouver le bon ID. Pour Returnal, le refus automatique suit un probe terminal non vide. La ligne manuelle ne reconstitue pas le pool IGDB.

Les tests synthétiques vérifient les acceptations sous preuve complète, dont la corroboration TV à année identique, la priorité sur un rival flou, les collisions malgré un score V2 acceptant, les alias propriétaires, la déduplication, l’indépendance des témoins, les contradictions de type, d’édition et de plateforme, les années inconnues, la sortie locale, le titre numérique et les protections manuelles. Aucun nouveau gain de couverture ou rappel sur les témoins historiques n’est établi.

## Reproduire hors ligne

Construire `tools/parser-benchmark/IdentificationRunner/IdentificationRunner.csproj` en Release. Exécuter le binaire du runner avec le chemin d’un JSON local contenant le tableau racine `exactComparison`. Chaque entrée porte `Id`, `Raw`, `Context`, `Candidates` et `Complete`, avec `Policy` facultative. `Premieres` accepte les relevés `Identity`, `Witness`, `Year` issus des preuves figées. Les types des candidats et du contexte sont ceux déjà utilisés par les captures de ranking. Le runner ne contacte aucun fournisseur.

Les **218 tests backend ciblés** passent, incluant la politique exacte, les suites P6A/P6C/P7, le ranker, les corrections Jeux V2 et le contrat M2. Le build Release du runner et `git diff --check` passent.

Les projections du rejeu et les sorties locales sont dans `tools/parser-benchmark/local/m3/`. Deux exécutions du même fichier ont produit la même sortie, et un test inverse l’ordre du pool. Les témoins synthétiques sont versionnés dans [ExactIdentityPolicyTests](../src/Feedarr.Api.Tests/ExactIdentityPolicyTests.cs). Les captures privées et le script local de projection restent ignorés.

## Limites

La preuve de couverture reste externe à la politique. Les projections historiques ne permettent pas de mesurer sur tous les témoins une décision V3 avec la totalité des enrichissements. Les adaptateurs qui ne projettent pas de nom officiel qualifié ou de preuve de portée ne permettent pas de démontrer l’admission exacte sur leurs captures actuelles. Les 444 groupes suspects et l’absence du snapshot exact du 10 décembre restent documentés. P0-B IGDB demeure en observation. Aucun appel fournisseur, changement de seuil, migration, rematching ou changement de publication n’entre dans M3.
