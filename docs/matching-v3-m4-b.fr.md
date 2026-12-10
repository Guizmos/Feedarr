# Matching V3 — M4-B, vecteur de preuves et provenance

Le runner hors ligne `exactComparison` ajoute un champ `Evidence` à chaque comparaison. Le collecteur est créé par tentative. Il reçoit les faits et les contrôles du ranker commun avant l’agrégation numérique, puis la décision exacte M3 et les contradictions détectées entre enregistrements. Le ranker actif V2 ne crée aucun vecteur. Les scores, marges, seuils et décisions M3 et M4-A sont conservés.

## Lecture du vecteur

Chaque fait porte une dimension, une portée, une valeur structurée, l’identité typée à laquelle il se rapporte, un champ de provenance, une source et un niveau de fiabilité. L’identité d’un fait relatif à la release ou à l’ensemble du pool reste vide. La source d’un lien intercatalogues désigne le catalogue témoin, tandis que l’identité du fait reste celle du candidat. L’identité d’indexeur n’est pas détaillée dans les captures actuelles.

| État | Sens |
| --- | --- |
| `Absent` | La projection attendue ne contient pas la donnée. |
| `Observed` | Une valeur est disponible avec sa provenance. La comparaison ne conclut pas à une concordance. |
| `Concordant` | Un contrôle ou une comparaison applicable converge. |
| `Contradictory` | Une valeur ou un contrôle contredit la cible, ou des preuves entrent en conflit. Le caractère bloquant reste celui du veto existant. |
| `NotEvaluable` | Le contexte, la couverture ou la corroboration disponible ne permettent pas de conclure. Une hypothèse temporelle peut rester dans cet état même si le millésime coïncide. |

Les niveaux `Unestablished`, `Hypothetical`, `Observed`, `Qualified` et `Verified` décrivent le statut de la source ou du contrôle. Ils ne sont convertis en aucun poids. Un titre officiel vérifié est un titre attribué à l’ID concerné. Cette provenance ne certifie pas à elle seule l’identité de la release.

## Dimensions et sources disponibles

| Dimension et portée | Sources et limites |
| --- | --- |
| Identité d’œuvre, liens externes et relations | Clé canonique du ranker, identifiants externes projetés, identité de confiance du contexte, relations d’épisode, de jeu, d’anime et de groupe audio. Un lien déclaré reste observé tant que le contrôle intercatalogues ou l’identité de confiance ne l’a pas vérifié. |
| Titre, alias et similarité | Segments M2-E, requêtes et origines, titre de réponse, titres originaux, localisés et alternatifs rattachés à l’ID. Le contrôle conserve la similarité calculée, le titre comparé et, le cas échéant, la composition de titres. Un alias libre garde une provenance non qualifiée. |
| Temporalité | Occurrences M2-C avec valeur, span, interprétations concurrentes, confiance et ambiguïtés. Année demandée et année du candidat restent distinguées, avec la date d’épisode et les relevés de première diffusion lorsqu’ils existent. Un relevé de capture reste une observation. M3 décide si le lien et le millésime corroborent effectivement l’hypothèse. |
| Famille, type et structure | Catégorie de classement, type parsé, type attendu et type candidat. La qualification de routage M2-D peut accompagner la capture via le champ facultatif `Routing`. Le runner conserve son absence quand les métadonnées de routage manquent. Saisons, épisodes, format anime, forme audio, numéro et portée imprimés gardent leurs contextes respectifs. |
| Édition, plateforme, contributeurs | Édition du titre brut et des adaptateurs, PC, éditions liées, artiste, auteur, ISBN et langue. Les preuves spécialisées sont rattachées à l’ID projeté par l’adaptateur. |
| Corroboration | Liaison TV typée vérifiée par le ranker, RSS contrôlé par ID et synopsis officiel. Le vecteur conserve le résultat du contrôle RSS et la présence du texte. Il n’exporte pas le synopsis. |
| Couverture, enrichissement et contradictions | Attestation reçue du runner, présence des observations spécialisées, codes et force des contradictions du ranker, conflits entre enregistrements et issue M3. L’historique de sorties film de P6A est absent du contrat de cette capture. |

Les observations strictement identiques sont dédupliquées, y compris les copies de réponses et de requêtes. Les variantes conservent leurs valeurs et leur provenance, tout en partageant la même source catalogue quand elles reposent sur le même enregistrement. L’indépendance d’une corroboration n’est jamais déduite du nombre de lignes du vecteur. Un relevé TV et son lien vérifié partagent l’identité du catalogue témoin. Les deux enregistrements de deux homonymes restent distincts. L’ordre du vecteur est canonique.

## Vérification hors ligne

Les 18 entrées M4-A ont été rejouées sur les mêmes pools. Hors ajout du vecteur, les sorties sont identiques champ par champ aux références M4-A, y compris les scores bruts et affichés, les marges, le classement, le résultat V2 complet et les quatre issues M3. L’inversion des pools donne une sortie identique, vecteur compris.

| Témoin | Ce que le vecteur distingue |
| --- | --- |
| Normal et Annihilation | Titres détenus par des identités distinctes. Les années concordent sur plusieurs rivaux et l’issue exacte conserve la collision. |
| The Americans | Année hypothétique 2013, rival sans année `82553`, millésime différent chez l’autre homonyme. La capture projetée ne prouve pas une concordance indépendante de première diffusion. |
| L’Impératrice et Mayans M.C. | Titre rattaché à l’ID, hypothèse temporelle conservée et corroboration non démontrée par les entrées figées. |
| Returnal | Plateforme PC concordante dans la ligne isolée. Couverture non évaluable pour le pool automatique et veto M3 conservé. |
| Jeux, audio, imprimé, anime et RSS synthétiques | Édition et plateforme contradictoires, plateforme absente, auteur ou artiste concordants, ISBN d’édition, format anime incompatible et corroboration RSS distinguée de la source catalogue. |

Les **144 tests backend ciblés** passent, ainsi que le build Release du runner et `git diff --check`. Les sorties privées restent dans `tools/parser-benchmark/local/m4-b/`. Les captures historiques projetées restent incomplètes pour l’évaluation de la couverture et des preuves indépendantes du pipeline complet. Les niveaux de fiabilité servent à décrire la provenance et ne fixent aucune politique par famille. Aucun appel fournisseur, changement de seuil, migration ou rematching n’a été effectué. M4-C reste à ouvrir.
