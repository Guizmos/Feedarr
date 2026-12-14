# M8-C6 — Simplification et performances

Les références M8-C5 sont figées dans `tools/parser-benchmark/local/m8-c6/references.sha256`. Les rejeux utilisent les 281 releases transversales, les 334 releases PC et les archives HTTP existantes. Les méthodes de comparaison reprennent les corpus M2-F, les plans adaptatifs M5-E et les mesures appariées des lots M8-A, M8-C4 et M8-C5. Le décideur V3 reste l’unique autorité de matching. Le writer applique les protections de publication. V2 et le sélecteur Development sont maintenus jusqu’à M7.

## Modifications

- Une tentative V3 partage son `TitleInterpretation` entre routage, génération de requêtes, collecte et décision. La génération de requêtes PC réutilise la même interprétation et la portée de distribution déjà construite au routage. Les catégories gardent chacune leur projection de parsing.
- Le classement ne recalcule plus la variante sans apostrophe pour chaque alias lorsque les chaînes normalisées sont identiques ou que la similarité stricte atteint déjà 1. L’ordre de départage et le score restent identiques. Les évaluations de candidats restent mutualisées dans `OfflineCandidateEvaluations` au sein d’une passe. Le contrôle amont de l’arrêt IGDB et la décision V3 finale continuent de répondre à deux étapes distinctes.
- Les spans textuels servant aux audits restent disponibles dans les runners. La publication courante évite de les aligner et de les sérialiser, car le décideur et le planificateur n’en consomment pas les valeurs.
- Le contrôle des releases sœurs lit leur liste dans la requête de validation principale au lieu de lancer une requête séparée sur chaque cible. La liste capturée au départ est vérifiée à nouveau avant écriture et dans la transaction. Un test antérieur a reproduit une publication malgré l’ajout d’une sœur pendant la récupération. La validation finale conserve maintenant le refus dans ce cas.
- La recherche du donneur utilise les index existants de titre brut et de hash. Le chemin sans donneur évite les deux leases du stockage. Le chemin avec donneur vérifie toujours la preuve, le fichier et le donneur juste avant publication. Le cache fournisseur et les règles de déclenchement RAWG et Fanart restent les mêmes.
- Deux titres bruts vidéo distincts peuvent partager une affiche si le hash de torrent est valide et identique, la portée, le routage et les claims RSS concordent, et le donneur possède une preuve V3 versionnée encore valide. L’approbation du transfert porte sur la release cible. Les contrôles de modification d’une entité partagée restent indépendants et exigent une portée identique pour ses membres.

Le diff de production par rapport au snapshot M8-C5 contient **99 lignes ajoutées et 51 retirées, soit +48 lignes**, dans douze fichiers. L’essentiel du volume additionnel couvre l’attestation de la liste des sœurs et la réutilisation indexée entre variantes.

## Validation sur la copie locale

Les 228 cibles sans affiche partageant une entité ont 1 066 relations de voisinage. Pour 212 cibles, au moins une sœur a un titre brut différent, même si les titres propres et années stockés concordent. Les saisons diffèrent pour 46 cibles et les épisodes pour 98. Seize cibles gardent le même titre brut sur toutes leurs sœurs. Quatorze de ces seize échouent ensuite sur les identifiants de catégories, ce qui explique le résultat de deux au premier filtre. Les nombres de différences se recouvrent. Aucun couple préexistant avec des titres bruts différents et un hash partagé ne présentait une preuve de donneur V3 dans le périmètre vidéo observé.

La copie comptait 276 preuves V3, 13 réutilisations enregistrées, 2 053 références de fichier et 1 777 références du store. Le scénario de validation a repris 15 donneurs de l’instance, leurs preuves, entités et fichiers réels, puis créé des cibles de même hash avec une graphie technique différente dans une copie SQLite temporaire. M8-C5 refusait les quinze variantes. M8-C6 réutilise le fichier douze fois avec zéro recherche et zéro téléchargement, et s’abstient pour les trois autres donneurs. Après retrait du fichier de la copie, les douze cibles qualifiées conservent une identité et reçoivent un plan de réparation. Les quinze cibles protégées restent inadmissibles. La matérialisation de réparation avec un téléchargement est couverte par les tests d’intégration.

`EXPLAIN QUERY PLAN` confirme l’utilisation de `idx_releases_reuse_title` et `idx_releases_reuse_hash`. Le parcours de publication reste borné à 32 donneurs, avec refus au-delà. Les suites SQL et les fichiers de validation ont utilisé la copie et le stockage temporaires.

Les trois donneurs refusés ont chacun une sœur au titre brut distinct. Le transfert laisse en place le contrôle de portée sur l’entité du donneur.

## Source du surcoût M8-C5

Le rejeu du même travail sur 218 releases PC reproduit le surcoût de C5. La médiane passe de 1 712 812 à 1 930 268 octets alloués, soit +12,7 % dans cette mesure, proche des +12,4 % de la qualification initiale.

| Variante isolée de M8-C5 | Octets médians | Variation face à C5 |
| --- | ---: | ---: |
| Retour aux règles PC précédant les ajouts C5 dans le parseur | 1 745 580 | −184 688 |
| Retrait de la requête SQLite distincte de vérification des sœurs | 1 919 960 | −10 308 |

La principale source est le bloc de reconnaissance des suffixes PC dans `GameCategoryParser.CleanTitle`, complété par `FindGameMetadataStart` et le vocabulaire C5. L’ablation retire environ 85 % de l’écart reproduit. Les scans de préfixe, mise à jour et métadonnées terminales sont exécutés même quand ils ne changent aucun champ, puis répétés si plusieurs interprétations du même titre sont construites. La seconde ablation localise environ 5 % de l’écart dans la nouvelle lecture SQLite des sœurs. Les différences de médianes de ces variantes ne sont pas additives. Le reliquat n’a pas été attribué appel par appel.

## Travail évité

| Compteurs instrumentés sur les 218 parcours PC | M8-C5 | M8-C6 |
| --- | ---: | ---: |
| Constructions de `TitleInterpretation` | 1 372 | 740 |
| Lectures de parsing pour ces interprétations | 1 242 | 740 |
| Normalisations strictes | 15 734 | 10 534 |
| Normalisations de variantes d’apostrophe | 7 854 | 2 654 |
| Calculs de similarité | 4 610 | 2 334 |
| Évaluations de candidats | 1 077 | 1 077 |
| Validations SQLite de publication | 675 | 675 |
| Lectures SQLite distinctes des sœurs | 675 | 0 |

Les compteurs proviennent d’une compilation de mesure privée. Les temps et allocations proviennent des binaires sans instrumentation. Les validations de publication et les évaluations des candidats sont conservées. Les comparaisons lexicales redondantes et les appels SQL séparés sont retirés. Les deux corpus rejouent les mêmes séquences de requêtes fournisseurs, sans transport réseau.

## Mesures appariées

Les trois passes PC utilisent les mêmes 218 releases, états, couvertures, requêtes et images. Le tableau prend d’abord la médiane des trois mesures de chaque release, puis la médiane et le p95 entre releases. La première série alternait l’ordre des moteurs. Les trois mesures M8-C6 ont été répétées après les derniers contrôles du donneur.

| Mesure PC | Médiane C5 | Médiane C6 | p95 C5 | p95 C6 |
| --- | ---: | ---: | ---: | ---: |
| CPU, ms | 11,651 | 11,122 | 22,255 | 20,832 |
| Durée, ms | 11,187 | 10,649 | 15,325 | 14,254 |
| Allocations, octets | 1 932 776 | 1 639 752 | 3 153 576 | 2 696 216 |

La médiane des allocations PC baisse de 15,2 % et le p95 de 14,5 %. À la passe transversale complète depuis les mêmes entrées, la médiane passe de 2 277 240 à 1 961 456 octets, le p95 de 4 463 248 à 3 768 824, et le CPU médian de 14,49 à 12,88 ms. La baisse d’allocations se retrouve sur chaque passe. Les mesures CPU et de durée restent plus sensibles à la charge de l’hôte et ne mesurent pas la latence réseau.

Le parsing PC seul a été rejoué en trois passes de 3 340 mesures par variante. Chaque champ parsé et chaque qualification temporelle concordent. Les allocations sont identiques, à 142 643 168 octets par passe. Selon les passes, la médiane varie de 70,0 à 91,8 µs avant et de 69,7 à 83,9 µs après. Les p95 varient respectivement de 344,5 à 418,0 µs et de 342,5 à 414,8 µs. Le gain mesuré se situe dans la suppression des appels de parsing répétés au cours du matching.

## Non-régression et périmètre M8-D

| Corpus | Releases | Publications avant et après | Appels HTTP rejoués avant et après | Lectures d’affiche avant et après |
| --- | ---: | ---: | ---: | ---: |
| Transversal | 281 | 223 | 1 825 | 445 |
| PC | 334 | 171 | 1 576 | 171 |

Le dernier binaire conserve les états, identités sélectionnées et persistées, images SHA-256, compteurs de décision et séquences HTTP ligne par ligne. Les 92 parcours PC incomplets ont les mêmes clés RAWG manquantes. La réponse RAWG réelle de quota et la release identifiée sans affiche restent présentes. Le contre-audit M8-D doit conserver ces limites de qualification et les refus de portée entre variantes de la même entité parmi ses témoins.

Les 1 071 tests ciblés de matching, de parsing et de protections passent. La dernière vérification, après resserrement des critères temporels et l’arrêt immédiat sans donneur, passe 85 tests de réutilisation, concurrence et contrat V2.

## Correctif ciblé des années avant une saison

Le parseur protégeait un millésime isolé avant tout marqueur d’épisode ou de saison. Dans une saison complète, cette protection laissait `2015` dans le titre de *Fear the Walking Dead*. La règle distingue désormais un marqueur ordinal de saison sans épisode ni disque. Elle exige un millésime adjacent, un titre contenant des lettres et un suffixe technique corroboré, une mention de saison complète ou une plage ordinale. Un millésime après l’année civile suivante conserve sa lecture de nombre dans le titre sur cette voie. Les marqueurs `SxxExx` gardent leur politique précédente.

La projection du témoin donne `Fear the Walking Dead`, année 2015 et saison 8. La qualification temporelle conserve `WorkYearHypothesis / BeforeSeason`. Le parcours TV transmet d’abord `Fear the Walking Dead`, puis garde `Fear the Walking Dead 2015` comme graphie possible. Le millésime ne devient pas un filtre fournisseur obligatoire. Les contre-épreuves couvrent `COMPLETE`, `INTEGRALE`, `S08-S09`, les séparateurs, les épisodes numérotés et les titres 1883, 1923, 24, 12 12 12 et *Blade Runner 2099*.

La copie SQLite contenait 2 247 lignes des catégories demandées, dont 1 646 séries et 601 animations. Le filtre lexical repère 481 séries et une animation avec un millésime suivi d’un marqueur de saison. Parmi les séries, les 282 lignes avec épisode gardent leurs champs. Le correctif modifie uniquement le titre propre et l’année sur 193 lignes de série, couvrant 89 couples titre et année distincts. Les 193 qualifications temporelles correspondantes évoluent. Sur les 482 témoins de routage, les propositions effectives changent pour 194 lignes sans changer leur route. L’occurrence *Albator84* garde sa projection de catégorie Animation et bénéficie de la correction dans sa requête TV. Le corpus de parsing cumulé de 14 287 occurrences, incluant M2, présente 614 changements de projection et de qualification temporelle, tous sur des séries.

Sur le témoin ajouté au rejeu, les dix réponses nécessaires ont été capturées puis réutilisées hors ligne. Les deux versions publient TMDB 62286 avec le même SHA-256 d’affiche. Les requêtes automatiques observées utilisent d’abord la graphie datée avant le correctif, puis la graphie sans année après le correctif. Le nombre d’appels est identique. Sur les 281 releases transversales et les 334 PC, les 223 et 171 publications, les identités et les fichiers sont conservés. Cinq releases transversales changent d’ordre de requêtes en conservant exactement les mêmes requêtes. Les 92 lacunes RAWG restent identiques. Les CSV par release et les traces du témoin sont dans `tools/parser-benchmark/local/m8-c6/season-year/`.
