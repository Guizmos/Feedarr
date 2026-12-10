# Matching V3 — M4-E, hiérarchie des preuves et homonymes

Le rejeu hors ligne `exactComparison` expose les identités comparées dans `Homonyms`. Chaque identité y est discriminée, favorisée, plausible ou exclue, avec les preuves disponibles et le motif. Une préférence sans exclusion suffisante conserve l’abstention M3. Les associations manuelles, les identités établies, la preuve de couverture et les conflits de propriété restent prioritaires. V2 ne fait appel à aucune de ces règles.

## Comparer les preuves entre identités

Le classement des preuves est explicatif. Il ne contribue à aucun score et ne décide pas par cumul. Les observations sont regroupées par identité canonique typée, comme dans M3. Un même alias, un doublon de réponse et plusieurs requêtes n’ajoutent aucun vote. Un lien partagé entre identités distinctes appelle une vérification d’identité et ne les fusionne pas.

| Niveau de preuve | Rôle dans la comparaison |
| --- | --- |
| Identité vérifiée de la release | Une identité de confiance dans un espace fournisseur et média donné peut exclure un autre ID attesté dans ce même espace. Une revendication externe partagée ou concurrente conserve le garde-fou de propriété. La concordance RSS existante est exposée comme corroboration, sans nouvelle règle d’exclusion RSS. |
| Première diffusion indépendante de même portée | Pour départager des séries, chaque date utilisée doit être rattachée à un lien intercatalogues qualifié. Le millésime doit être unique pour ce lien et compatible avec les observations disponibles sur son propre candidat. Une première diffusion indépendante qui confirme la cible et une autre qui la contredit autorisent une exclusion. |
| Année d’œuvre qualifiée | L’exclusion M3 d’un millésime incompatible et connu est conservée. Une année proche dans la tolérance existante ou une année absente garde son rival. Une année de sortie locale ou de ressortie ne vaut pas année d’œuvre. La voie d’hypothèse M4-D exige la première diffusion indépendante de même portée. |
| Titre officiel ou alias propriétaire | Le titre permet de reconnaître le candidat, même s’il est localisé. Un titre commun peut servir à plusieurs identités et ne les départage pas. |
| Portée spécialisée | Pour les jeux, une plateforme PC vérifiée ou une édition qualifiée peut s’opposer à une plateforme explicitement incompatible ou à une édition connue différente. Une édition inconnue reste plausible, y compris si le rival n’a qu’un titre de réponse. Une relation vers un jeu hors des rivaux observés empêche les nouvelles résolutions de collision de ce lot. En TV, une date peut discriminer deux homonymes seulement à l’échelle de la même saison et du même épisode, avec la portée vérifiée de part et d’autre et des dates cohérentes dans chaque dossier. |
| Indices faibles | Similarité, variantes lexicales et hypothèses non corroborées servent à exposer les rapprochements. Elles ne suffisent à exclure aucun rival. |

Une collision sort de l’abstention si une seule proposition est déjà admissible selon les gardes exactes de M3 et que chaque rival a une incompatibilité établie. Une identité mieux étayée reste seulement favorisée tant qu’un rival plausible subsiste. Les contrôles M4-C continuent de vérifier la proposition résultante. Les contradictions actives M4-D restent traçables. Un rival sans année reste plausible tant qu’aucune preuve de même portée ou preuve d’identité ne permet de l’exclure.

## Références M4-A à M4-D

Les 32 références M4-A/B/C et les quatre contre-épreuves M4-D conservent leurs scores bruts et affichés, marges, classements, preuves M4-B, grades M4-D, résultats V2 complets et décisions effectives V3. Les résultats restent identiques après inversion des pools. Les nouveautés sur ces entrées se limitent à l’explication des homonymes.

| Témoin | Résultat et portée de la preuve |
| --- | --- |
| The Americans | Collision inchangée. Le rival `82553` sans année reste plausible. Les trois titres ne suffisent pas à établir une incompatibilité. |
| L’Impératrice et Mayans M.C. | Années hypothétiques sans corroboration suffisante dans les projections disponibles. Abstentions inchangées. |
| Normal, Annihilation, The Running Man et Silent Night | Collisions inchangées. Les preuves figées ne séparent pas les homonymes encore plausibles. Les associations manuelles contrôlées restent protégées. |
| Cash, Deux sur la balançoire, Docteur et Kokoriko | Les contrôles isolés conservent les exclusions. Aucune cause de publication historique et aucune nouvelle identité positive ne sont attribuées. |
| Returnal et jeu au rival sans année | Refus de couverture maintenu pour Returnal. Le jeu synthétique au rival sans année peut être favorisé, avec une marge de 0,10, et reste en collision. |

## Témoins locaux V et Frankenstein

La lecture seule de l’instance locale a confirmé les deux associations manuelles. Aucun pool complet ni relevé de preuves ayant précédé le choix n’a été retrouvé. Le rejeu teste les protections manuelles avec un pool vide et une couverture non attestée. Ces deux cas restent non évaluables pour la résolution automatique d’homonymes.

| Release | Données observées | Contrôle |
| --- | --- | --- |
| `116003`, V | Le titre brut stocké est `V` et le champ année de la release est vide. L’association manuelle est TMDB TV `14141`, *V : Les Visiteurs*, datée du 1er mai 1983. | Identité existante préservée. La date de la fiche associée reste distincte d’une année parsée. |
| `115119`, Frankenstein | Le titre brut commence par `Frankenstein.2025` et le champ année contient 2025. L’association manuelle est TMDB film `1062722`, datée du 17 octobre 2025. | Identité existante préservée. Le titre brut complet est conservé dans la preuve locale. |

## Contre-épreuves et écarts intentionnels

Les scénarios suivants sont synthétiques. Le score seul et la hiérarchie sont visibles séparément dans le runner. Les identités et relevés synthétiques ne sont pas imputés aux témoins réels.

| Cas | Avant M4-E → après | Justification |
| --- | --- | --- |
| Deux séries proches et deux premières diffusions indépendantes, date d’œuvre qualifiée | Collision → admission | Le relevé indépendant de chaque identité rend la comparaison de première diffusion probante. Les scores restent ambigus. |
| Année hypothétique, deux premières diffusions indépendantes | Collision → admission | La cible et le désaccord du rival sont corroborés à la même portée. |
| Même hypothèse, duplicata du relevé de la cible ou troisième rival sans année | Collision → collision, identité favorisée | La répétition ne confirme pas la date de l’autre identité. Un rival sans date ne devient pas incompatible. |
| Film, année d’œuvre connue et rival éloigné | Admission → admission | Exclusion temporelle M3 existante. Le nouveau rapport en montre le motif. |
| Identité de release vérifiée et rival attesté dans le même espace fournisseur | Collision → admission | L’ID différent est une incompatibilité de cet espace. Un rival uniquement dans un autre espace reste plausible. |
| Édition de jeu explicite contre édition différente ou plateforme incompatible | Collision → admission | Les données fournisseur couvrent cette portée pour chaque rivale. Une relation ne sert pas de preuve supplémentaire. |
| Rival de jeu au titre de réponse et à l’édition inconnue | Admission → collision | La règle ancienne pouvait écarter un titre de réponse sur un veto d’édition alors que l’édition manquait. Le rival demeure plausible. |
| Jeu lié hors des rivaux observés | Collision → collision | L’ensemble apparenté reste insuffisamment couvert. |
| Date d’épisode discordante | Collision → admission uniquement sous preuve de la même saison et du même épisode | Un numéro plaqué ou une date sans portée vérifiée garde l’abstention. |

Les **217 tests ciblés** passent, ainsi que le build Release du runner et `git diff --check`. Les tests couvrent aussi les aliases communs, preuves dupliquées, millésimes incompatibles ou contradictoires, liens partagés, couverture incomplète et inversion de l’ordre des pools. Les captures historiques ne contiennent pas l’historique original complet des sorties film exploité par P6A. La règle préexistante reste en place et aucune exclusion supplémentaire sur un millésime film proche n’est inférée de ce manque.

Les sorties détaillées restent dans `tools/parser-benchmark/local/m4-e/`. Aucun appel fournisseur, changement actif, migration, rematching, commit ou push. M4-F reste à ouvrir.
