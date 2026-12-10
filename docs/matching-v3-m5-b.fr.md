# Matching V3 — M5-B, recherche exacte IGDB et couverture

Le plan expérimental cherche d’abord les noms et alias exacts dans IGDB. Sa fenêtre exacte fournit des observations distinctes de la couverture requise par la décision. Sur Returnal, elle retrouve le jeu PC et reste insuffisante pour accepter. Sur les pools M5-A inchangés, la correction des rivaux permet à V3 de proposer l’identité V2 d’Alan Wake 2 et conserve l’abstention pour Crimson Desert Deluxe.

## Collecte et règles de couverture

- Le chemin hors ligne réutilise le client IGDB et la projection existante. Il combine le nom officiel et les alias du jeu dans un filtre d’égalité insensible à la casse, trié par ID. Il garde plateformes, nature, édition, parent de version, remakes et remasters dans la projection. La recherche large conserve son tri de pertinence. Les caches des deux stratégies sont séparés et utilisent les mêmes règles d’expiration, de validation et de mutualisation. [Documentation IGDB, filtres et pagination](https://api-docs.igdb.com/#filters)
- Chaque fenêtre utilise la limite sentinelle de 101 pour un plafond de 100 identités. Une fenêtre vide est un résultat. Une fenêtre non vide exige une sonde terminale vide et une relecture identique. Un échec de transport, d’authentification, de quota ou de couverture de la fenêtre exacte arrête le plan. Le filtre manuel « avec image » et sa limite de 15 restent hors parcours.
- La preuve de complétude d’un filtre littéral est limitée à sa portée. Des variantes de ponctuation, des noms d’éditions ou des œuvres apparentées peuvent rester hors fenêtre. Le plan élargit tant que cette preuve est insuffisante. Le plafond de six POST catalogue par titre et la limite de 60 secondes sont conservés. Une fenêtre large stable est fusionnée avec les observations exactes. Tout dépassement du plafond de candidats, toute divergence sur un même ID ou toute relation déjà projetée d’un résultat exact dont la cible manque bloque l’utilisation du pool fusionné. Les formes exactes restent consultables après un refus de couverture large.
- Il n’existe pas encore de preuve générique permettant de dispenser un résultat exact de l’élargissement pour ces titres. L’étape exacte coûte donc des appels à froid tant que la portée requise doit être attestée par le plan large. Le résultat de couverture est une attestation du périmètre collecté. La voie exacte V3 applique ensuite ses propres protections et peut encore s’abstenir.

## Rivaux et décisions rejouées

La comparaison d’édition partage le prédicat du ranker, y compris pour un remake ou un remaster corroboré par la date. La décision V2 conserve son traitement habituel d’une édition absente. Pour écarter un rival en V3, la hiérarchie et le plan distinguent une incompatibilité établie sur les lignes rattachées à l’identité d’une donnée manquante. Les conflits entre observations, les liens d’identité, la couverture et les gardes manuels gardent leur priorité.

| Témoin | Preuve et portée | Résultat |
| --- | --- | --- |
| **Returnal** | Le filtre exact renvoie uniquement IGDB `134584`, plateformes PC `6` et PS5 `167`. La sonde à l’offset 1 est vide et la relecture est identique. La première fenêtre large M5-A contient aussi `194788` (*Returnal: Ascension*, type Update), absent du filtre exact. Sa sonde à l’offset 100 renvoie encore 100 lignes. | Fenêtre exacte vérifiée, couverture du pool automatique non démontrée. Abstention V3 conservée. Le contrôle utilise la capture large M5-A, sans nouvel appel large. |
| **Alan Wake 2** | Le pool stable de sept candidats contient `185246` (jeu PC) et les bundles Deluxe `250806`, `311975`, présentant le même alias et un lien de version vers `185246`. Leur édition est explicitement incompatible avec la portée de la requête. | Ancienne voie exacte V3 en collision. Nouvelle voie exacte V3 admissible pour `185246`, déjà proposé par V2. La hiérarchie exclut les deux bundles et le plan s’arrête sur l’identité résolue. Les contre-épreuves conservent le refus si une édition redevient inconnue, si deux observations se contredisent ou si la couverture est partielle. |
| **Crimson Desert Deluxe** | `396302` porte le nom commercial, `version_title = Deluxe Edition`, PC et `version_parent = 125633`. `125633` porte l’alias *Crimson Desert* et PC, avec une édition non renseignée malgré le nom *Crimson Desert Enhanced*. Le lien prouve deux portées apparentées. Une désignation standard explicite rattachée au rival, ou une correspondance vérifiée entre la distribution de cette release et la fiche Deluxe, permettrait de discriminer davantage. | V2 propose `396302`. V3 conserve l’abstention, avec le rival d’édition inconnue toujours plausible. L’appellation du jeu de base et le lien de parenté ne suffisent pas à exclure cette fiche. |
| **Dont Fret** | À filtre et projection constants, `Dont Fret` et `Don’t Fret` donnent zéro ligne. `Don't Fret` donne IGDB `289433` avec PC, sonde vide et relecture stable. Toutes les réponses sont HTTP 200. La requête large M5-A sans apostrophe était vide. | Présence catalogue et sensibilité à la ponctuation démontrées. Le titre brut local ne porte aucune apostrophe. Aucune insertion automatique d’apostrophe ni nouvelle variante de requête n’a été introduite. Le rejeu du pool automatique M5-A reste un rejet. |

Les quatre décisions utilisent le même contexte automatique et les mêmes pools M5-A pour la comparaison. Les probes exactes séparées qualifient la collecte et ne servent pas à étoffer rétroactivement ces pools avec des choix manuels. La proposition Alan Wake reste une décision hors ligne. La justesse des fichiers distribués et la publication n’ont pas été exercées.

## Coûts et validation

| Mesure | Appels catalogue | Somme des latences de transport |
| --- | ---: | ---: |
| Returnal large M5-A, capture réutilisée | 2 | 1,26 s |
| Returnal exact M5-B, mesuré | 3 | 2,93 s |
| Returnal exact puis large sur ces fenêtres, coût estimé à froid | 5 | 4,19 s |
| Dont Fret large M5-A, capture réutilisée | 1 | 0,17 s |
| Dont Fret, trois formes exactes M5-B | 5 | 5,07 s |

Latences hors attente volontaire et hors OAuth, une seule observation par fenêtre. Les probes ont été espacées d’au moins une seconde. Total M5-B de huit POST IGDB et deux OAuth, tous HTTP 200, zéro RAWG. Les deux appels OAuth correspondent aux deux sessions de preuve. Aucune collecte M5-A répétée. Les compteurs et projections réduites restent ignorés sous `tools/parser-benchmark/local/m5-b/`, sans jeton, credential ni copie SQLite persistante.

- 173 tests ciblés réussis avant la dernière extraction à l’identique du prédicat d’édition du ranker. La relance du runner après cette extraction a été refusée par le contrôle automatique d’autorisation en raison d’une limite d’usage. Le build Release final de la solution et du runner ainsi que `git diff --check` passent.
- Les 52 références M4-G avec P2 et les quatre cas jeux M5-A sont déterministes après inversion des pools. Les sorties M4-G, y compris les résultats V2, restent identiques. Les quatre sorties jeux sont identiques avant et après l’extraction finale. Comparées à M5-A, elles changent uniquement la décision V3 d’Alan Wake 2.
- Les contrôles IGDB simulés s’appuient sur le banc P3 et couvrent la priorité exacte, l’élargissement stable, le refus après sonde non vide, le conflit de projection, une relation manquante et la propagation de HTTP 429. Les contrôles actifs de V2 et la régression TV du correctif P2 passent dans la suite ciblée.

Le plan est disponible hors ligne sur `dev`. V2 demeure la politique active. Aucun changement de seuil, publication ou écriture dans la base active. Aucun passage à M5-C.

## Contre-revue du diff local

La fermeture des relations est vérifiée sur l’union des candidats exacts et larges. Un candidat découvert uniquement pendant l’élargissement avec un parent absent suffit à rendre le pool non utilisable. La fixture couvre cette provenance et le refus correspondant.

La fenêtre exacte coûte zéro nouvel appel en cas de réponse déjà en cache, un POST si vide, et trois si elle est non vide et stable. Tant qu’aucune preuve autonome ne couvre les rivaux, un élargissement est nécessaire. Le code actuel lance donc la recherche large après chaque fenêtre exacte valide, avec un maximum de trois POST supplémentaires. Sur les fenêtres capturées de Returnal, le plan coûte cinq POST à froid et s’arrête sur la sonde large non vide. Les captures n’établissent aucun plan réel plus étroit qui conserverait tous ses rivaux. Une contre-épreuve simulée avec les IDs observés montre l’acceptation de `134584` si la fenêtre incluant Ascension est fermée et stable, puis l’abstention si sa sonde signale des résultats supplémentaires.

La comparaison de l’ancien prédicat V2 avec `MatchesEdition()` a passé 6 804 combinaisons de preuve, édition, type et années. Elle couvre données absentes, casse, éditions composées, remakes et remasters, et la priorité de l’année confirmée. L’ancienne expression est exécutée comme oracle dans le test. La suite ciblée finale passe 131 tests.
