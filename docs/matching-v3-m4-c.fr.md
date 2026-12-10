# Matching V3 — M4-C, politiques par famille de médias

Le runner hors ligne `exactComparison` ajoute une décision `Family` avec la portée, le motif et les contrôles d’admissibilité. Les candidats et leurs scores continuent de passer par le ranker commun. La politique de famille intervient quand M3 propose une identité exacte ou ouvre la voie au scoring et que celle-ci propose une identité. Elle peut retenir cette proposition, sans sélectionner la suivante. Une abstention, une collision ou une préservation M3 conserve sa priorité et son motif. Une identité exacte admissible reste la seule proposition examinée dans ce cas. V2 ne fait appel à aucune de ces règles.

## Contrôles communs

Les propositions exigent une couverture attestée, une identité canonique du type attendu et l’absence de veto fort dans le classement. En vidéo, une qualification de routage M2 jointe à la capture doit concorder avec la route de la proposition. Une route non résolue retient la proposition. Une simple catégorie indexeur ne remplace pas la qualification. Quand la capture ne fournit aucune qualification, le contexte de recherche typé et les preuves de portée de la famille restent les entrées utilisables.

Les contrôles interrogent le vecteur M4-B par identité et provenance. Une concordance qualifiée est distincte d’une observation, et les contrôles qui exigent une vérification s’appuient sur les faits vérifiés. Les sources ne sont ni comptées ni sommées. Les contrôles demandés peuvent être satisfaits, manquants, non résolus ou contradictoires. Les contrôles non pertinents pour la portée demandée sont déclarés `NotApplicable`. Si le ranker ou M3 s’abstient déjà, aucun contrôle d’admission n’est requis pour retenir la décision existante.

## Exigences par famille

| Famille | Minimum et preuves discriminantes | Preuves complémentaires, portées et cas manquants |
| --- | --- | --- |
| Film, animation traitée en film, spectacle unitaire | Titre comparé rattaché à l’ID fournisseur, avec année d’œuvre qualifiée par M2 concordant exactement. Une identité de release vérifiée permet d’établir cette liaison par la preuve d’identité. | Original, traduction et alias propriétaires contribuent au même ID. Une date locale, d’édition ou hypothétique ne certifie pas l’année originale. La corroboration RSS relève du contrôle existant ID et synopsis exact. Le spectacle unitaire suit la portée film. Une contradiction de type ou de route le bloque. |
| Série, émission, spectacle récurrent | Titre fournisseur et preuve de portée demandée, année d’œuvre concordante ou liaison catalogue vérifiée. Une identité de release vérifiée peut établir le programme. Une saison, un épisode ou une date demandés exigent chacun la vérification correspondante. | La première diffusion, la diffusion d’épisode et la saison sont des portées distinctes. Les liens intercatalogues sont complémentaires. Une preuve d’épisode ne transforme pas une hypothèse en première diffusion. Une saison ou date sans rapport avec la demande n’entre pas dans les contrôles. |
| Anime | Format pris en charge par l’adaptateur. Ordinal de saison et épisode vérifiés lorsqu’ils sont demandés. | Format et relations restent attachés à l’identité Jikan. Une relation ne prouve pas une identité équivalente. Les vetos existants de format, d’épisode hors plage et d’alternative non vérifiée restent appliqués. La saison ou l’épisode n’est pas requis pour un film d’anime. |
| Jeu vidéo | Plateforme PC vérifiée. L’édition ou le contenu demandé doit rester présent dans le contexte et concorder avec la projection de l’adaptateur. | Remake et remaster peuvent être établis par la nature observée selon la règle existante. DLC ou extension autonomes suivent la portée de contenu existante. Bundle et DLC inclus ne deviennent pas des DLC autonomes. Portage et recompilation renseignent la distribution. Ils ne prouvent ni le PC ni une identité différente. Les éditions apparentées restent des rivaux. |
| Audio | Artiste concordant et forme de publication vérifiable parmi les formes déjà prises en charge. L’édition est contrôlée quand elle est demandée. | Album, piste, single et EP gardent leurs portées. Le groupe de parution est une relation. Les contradictions d’artiste, de forme et d’édition gardent leur veto. |
| Imprimé et BD | Portée du catalogue connue, avec au moins une preuve demandée d’auteur, d’ISBN ou de numéro. Chaque preuve demandée doit concorder. L’ISBN exige une identité d’édition. | Œuvre, série, numéro et édition restent distingués. Langue et édition sont conditionnelles à la demande. Le numéro identifie la portée d’un fascicule. Une année ou un titre seuls ne remplacent pas le discriminant demandé. |

Aucun coefficient ou seuil nouveau. Les contrôles ne transforment pas l’absence de couverture en score, et les vetos forts du ranker et les collisions exactes restent bloquants. Les preuves proches ou concurrentes ne sont pas graduées ici. La hiérarchie des homonymes reste au lot prévu.

## Rejeux et écarts

Les **18 références M4-A/B** donnent exactement les mêmes scores V2, scores bruts et affichés V3, marges, classements, vecteurs, issues M3 et décisions effectives qu’en M4-B. L’inversion des pools produit une sortie identique. Les films et séries homonymes restent en abstention, les corrections manuelles sont préservées, les exclusions historiques sont conservées et Returnal reste bloqué sur la couverture. Cela couvre des projections réelles et des cas contrôlés. Les captures projetées ne permettent pas d’évaluer une amélioration de rappel sur les familles sans captures complètes.

Quatorze scénarios synthétiques supplémentaires comparent le score V2, le score brut V3 et la décision finale. Des scénarios équivalents sont versionnés dans les tests. Les pools d’une ligne n’ont pas de marge. Le tableau donne les changements intentionnels par rapport au scoring seul et les contre-exemples acceptés.

| Scénario synthétique | Score V2 → brut V3 | Décision V2 → V3 finale | Motif |
| --- | --- | --- | --- |
| Film, titre propriétaire et année d’œuvre | 1,00 → 1,00 | Acceptation → acceptation | Identité exacte admissible. |
| Film, titre de réponse seul sans preuve de liaison | 1,00 → 1,00 | Acceptation → abstention | Propriété du titre comparé ou liaison à la release non démontrée. |
| Spectacle unitaire | 1,00 → 1,00 | Acceptation → acceptation | Même minimum qu’un film. Un contre-exemple de route TV jointe retient la proposition. |
| Série, émission et spectacle récurrent, saison et épisode vérifiés | 1,00 → 1,00 | Acceptation → acceptation | Identité du programme et portée confirmées. La date n’est pas demandée. |
| Série, numéros présents sans enrichissement de portée | 1,00 → 1,00 | Acceptation → abstention | La projection des numéros ne vérifie pas la saison demandée. |
| Anime au format film | 1,00 → 1,00 | Acceptation → acceptation | Format connu. Les preuves épisodiques sont non applicables. |
| Jeu, remake attesté par sa nature et PC vérifié | 1,00 → 1,10 | Acceptation → acceptation | Portée et plateforme concordantes. |
| Jeu, édition Deluxe perdue dans le contexte | 1,00 → 1,10 | Acceptation → abstention | Le score porte sur le jeu sans vérifier l’édition demandée. |
| Audio, artiste et album concordants | 1,00 → 1,00 | Acceptation → acceptation | Artiste et forme confirmés. |
| Imprimé, ISBN d’édition vérifié | 1,00 → 1,10 | Acceptation → acceptation | Discriminant d’édition vérifié. |
| Imprimé, titre et date seuls | 1,00 → 1,00 | Acceptation → abstention | Absence de preuve discriminante d’auteur, d’ISBN ou de numéro. |
| BD, numéro de fascicule vérifié | 1,00 → 1,00 | Acceptation → acceptation | Numéro rattaché à une portée de fascicule. |

Les **218 tests ciblés** passent, ainsi que le build Release du runner et `git diff --check`. Les contre-exemples de plateforme manquante, de forme audio contradictoire, de format anime incompatible, d’ISBN attribué à une œuvre et de collision exacte continuent à bloquer une sélection. Le test de collision inverse également l’ordre du pool. Les artefacts de rejeu restent locaux dans `tools/parser-benchmark/local/m4-c/`.

## Limites

Les preuves de sortie originale, de catalogue indépendant, de routage et de relation entre éditions ne sont pas toujours intégralement projetées. La politique s’appuie sur les informations disponibles et expose l’abstention quand une exigence applicable reste non résolue. Les changements observés sur les synthétiques démontrent le fonctionnement des contrôles. Ils ne qualifient pas de nouvelles identités réelles.

Aucun nouvel appel fournisseur, changement actif, migration ou rematching. M4-D reste à ouvrir.
