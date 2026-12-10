# Matching V3 — M4-D, contradictions graduées et années hypothétiques

Le runner hors ligne `exactComparison` ajoute une qualification `Contradictions` à la décision et au vecteur M4-B. Chaque constat indique le motif, la dimension, la portée, la provenance, la fiabilité et l’identité concernée quand elle existe. Les contrôles de famille restent conditionnés par la portée demandée. La qualification ne modifie aucun coefficient, seuil, score ni calcul de marge.

| Niveau | Interprétation et exemple |
| --- | --- |
| `Missing` | La preuve applicable manque. Une année fournisseur absente, une plateforme PC non renseignée ou un épisode sans preuve de portée restent distincts d’un refus. |
| `Uncertain` | La comparaison reste ouverte. Deux années proches sans explication documentée, une hypothèse non corroborée, des éditions liées ou une couverture non attestée ne suffisent pas à résoudre l’identité. |
| `Explained` | Les dates concernent des portées différentes, établies par M2-C. Une sortie locale ou une ressortie explicitement qualifiée ne concurrence pas automatiquement l’année d’œuvre. La qualification ne lève aucun veto du ranker ou de M3. |
| `Significant` | Une divergence porte sur une information comparable ou une preuve explicite contredit la cible. Exemples : première diffusion indépendante incompatible, saison ou épisode explicitement infirmé. |
| `Veto` | Un veto fort existant, une collision exacte ou une contradiction bloquante M3 continue d’interdire la sélection. Un constat d’évaluation par requête peut rester visible hors de l’évaluation retenue. |
| `NotApplicable` | La comparaison ne concerne pas la portée demandée. Par exemple, la date de diffusion n’est pas obligatoire si seule la saison et l’épisode sont demandés. |
| `Corroborated` | L’hypothèse reçoit une confirmation indépendante de même portée. Cette qualification conserve les protections, notamment les rivaux sans année. |

Le champ `Binding` signale un garde-fou applicable au candidat ou à la proposition. Une réserve bloquante comme une couverture non prouvée peut rester du niveau `Uncertain` puisqu’elle ne démontre aucune incompatibilité. Les constats venant d’une ligne ou d’une requête écartée restent traçables. Un constat de portée n’écrase jamais le veto existant dont dépend la décision.

## Temporalité et portée

Les rôles, spans et interprétations concurrentes viennent de `TitleInterpretation`. La comparaison distingue les années d’œuvre, sorties locales, ressorties, années d’édition, saisons calendaires et diffusion d’épisode. Une année proche du millésime demandé reste incertaine en l’absence de preuve de la même portée ou d’une divergence de portée documentée. Une hypothèse M2 reste visible lorsqu’une requête historique marque son année comme parsée.

La voie exacte et la qualification partagent la règle de corroboration de première diffusion. Une liaison intercatalogues qualifiée par `TelevisionEvidence` doit être accompagnée d’une observation indépendante de la première diffusion, rattachée aux deux identités typées. Le millésime du témoin doit coïncider exactement avec l’hypothèse et celui du candidat. Une date d’épisode, un ID externe seul, une seconde requête et une répétition du même relevé ne suffisent pas. Une preuve indépendante contradictoire reste significative, sans sélection automatique. Les homonymes plausibles restent dans le pool.

## Révision des exigences de famille

Un film sans millésime exploitable reste admissible lorsque l’identité de release est déjà vérifiée par le mécanisme de confiance existant et que les autres gardes passent. La contre-épreuve sans cette liaison reste en abstention. Aucun assouplissement général du contrôle film n’est justifié par les captures.

Le seul assouplissement d’admission concerne une proposition TV déjà autorisée par M3 et le scoring. Les indicateurs `SeasonExists` et `EpisodeExists` sont parfois absents du contrat de capture alors que celui-ci peut porter un `ProviderEpisodeIdentity` vérifié. Le contrôle de famille accepte cet identifiant positif comme preuve si le propriétaire typé, la saison et le numéro concordent exactement. Un indicateur explicitement faux, des identifiants incompatibles entre eux, un mauvais épisode ou un autre propriétaire continuent à retenir la proposition. Un simple numéro de saison ou d’épisode projeté ne suffit pas. Le ranker et les conditions d’admission de M3 restent inchangés.

| Contre-épreuve TV, identité de programme déjà vérifiée | Score V2 / brut V3 | M4-C → M4-D |
| --- | --- | --- |
| Saison et épisode numérotés sans preuve fournisseur | 1,00 / 1,00 | Abstention → abstention, portée absente |
| Même contexte, identifiant d’épisode vérifié et indicateurs absents | 1,00 / 1,00 | Abstention → acceptation, portée prouvée |
| Identifiant concordant, indicateur d’épisode explicitement faux | 1,00 / 1,00 | Abstention → abstention, incompatibilité significative |
| Identifiant rattaché à un autre programme | 1,00 / 1,00 | Abstention → abstention, preuve insuffisante |

Pour les jeux, une plateforme absente est qualifiée `Missing`, une plateforme incompatible ou une édition commerciale contradictoire conservent leur veto. Une relation de portage, de remake ou d’édition liée peut expliquer la portée de distribution ou indiquer un rival à conserver. Elle ne prouve ni le PC ni l’identité d’édition. Un contre-exemple synthétique conserve un rejet pour édition incompatible à un score brut supérieur à 1.

## Rejeu et témoins prioritaires

Les **18 références M4-A/B et 14 scénarios M4-C** conservent les scores, marges, classements et décisions V2/V3, l’identité sélectionnée et l’issue M3. Les preuves existantes du vecteur sont identiques. Quatre scénarios TV M4-C gagnent des faits de vérification séparés pour la saison et l’épisode. Leurs décisions et motifs restent identiques. Les 32 entrées donnent la même sortie après inversion des pools. Quatre contre-épreuves TV supplémentaires isolent le changement ci-dessus.

| Témoin ou projection | Qualification M4-D et décision |
| --- | --- |
| The Americans | Le rival sans année reste une preuve manquante. Les divergences sous hypothèse ne font pas disparaître les concurrents. Veto de collision conservé. |
| L’Impératrice et Mayans M.C. | Années hypothétiques non corroborées par les captures projetées disponibles. Abstentions conservées. |
| Deux sur la balançoire | Le candidat historique de 2007 reste exclu sur le contrôle isolé. L’année originale de 1962 et la sortie française de 1963 sont documentées séparément. Le test synthétique avec une sortie locale explicitement qualifiée démontre la divergence de portée, sans établir la cause de la publication historique. |
| Docteur | Les vetos de titre et d’année persistent sur l’ID historique isolé. L’origine de cette association reste inconnue. |
| Returnal et contre-exemples jeux | Couverture non démontrée pour Returnal malgré la ligne manuelle. Les fixtures isolent PC absent, PC incompatible, édition incompatible et relation à une autre édition. |

Les **196 tests ciblés** passent, ainsi que le build Release du runner et `git diff --check`. Les preuves complètes de première diffusion indépendante et les captures de portée ne sont pas disponibles pour tous les témoins historiques. Les contre-épreuves synthétiques démontrent le mécanisme d’admission sans mesurer un gain de rappel réel. Les résultats privés restent dans `tools/parser-benchmark/local/m4-d/`.

Aucun appel fournisseur, changement de politique active, migration, rematching, commit ou push. La hiérarchie des homonymes reste au lot M4-E.
