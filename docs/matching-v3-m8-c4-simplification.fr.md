# Feedarr — M8-C4, simplification après admission RSS

La collecte d’alias film est rétablie lorsqu’une recherche couverte ne fournit aucun exact officiel, que le classement brut ne retient personne et que les identités susceptibles de bénéficier d’un alias tiennent dans le budget restant. Le collecteur utilise l’endpoint existant, valide que chaque alias appartient à l’ID demandé et remet le pool entier au décideur. Un alias partagé reste une collision. La voie d’alias discriminant sur une collision déjà observée continue de suivre ses règles. [Collecteur](../src/Feedarr.Api/Services/Posters/MovieEvidenceCollector.cs) · [Titres fournisseur](../src/Feedarr.Api/Services/Matching/MovieTitleCandidates.cs)

## Référence et attribution des 86 sorties sans identité

Les 195 publications et les 1 646 réponses archivées après l’admission RSS sont figées dans `baseline-195.json`. Ce manifeste privé lie les entrées, l’archive, les binaires, les résultats et les labels existants. La comparaison repart du même parsing, du même corpus et d’une base et d’un stockage temporaires propres à chaque release.

| Étape ou cause | Releases | Ventilation |
|---|---:|---|
| Collision au collecteur film | 28 | Rivaux plausibles, refus avant le décideur central. |
| Collecte ou couverture | 22 | 8 budgets de recherche, 8 collectes invalides/incomplètes, 3 pages avec identité dupliquée, 2 changements fournisseur en pagination, 1 sonde terminale non vide. |
| Routage ou protection | 1 | Le statut agrégé du runner ne distingue pas ces deux motifs sur cette ligne. |
| Décision et preuve manquante | 34 | 18 liens de première diffusion indisponibles, 6 `capture-unavailable`, 4 sans enrichissement discriminant, 3 sans enrichissement pris en charge, 3 refus génériques. |
| Contradiction | 1 | Toutes les identités observées exclues. |
| Matérialisation | 0 | Les 195 identités sélectionnées ont publié. Aucune clé HTTP de la référence ne manque. |

Les 35 dernières lignes atteignent le décideur central. `capture-unavailable` peut signaler une preuve que le plan n’a pas consommée, même lorsque son corps figure dans l’archive. F9 en est la reproduction. Le détail par release et les codes existants de l’audit sont conservés dans `remaining-86.csv`.

## Contributions mesurées séparément

| Variante | Méthode et résultat | Suite |
|---|---|---|
| Scoring après exact non corroboré | Sur les 35 pools disponibles, transmettre uniquement le statut exact non résolu au ranker et à la famille propose **3 identités**. Lovers of Music, Juste nous deux et Connasse correspondent aux programmes attestés. Ce test n’exerce aucune publication et ne teste pas une propagation de ce repli dans tous les cas de contradiction RSS. | Conserver en expérimentation. Les trois gains recouvrent ceux de la variante année. |
| Année hypothétique | Rejouer le ranker sans transformer l’année hypothétique en exigence de première diffusion, avec titre officiel, structure vérifiée et filtre de contradiction du classement initial. **14 propositions** à l’échelle de six programmes, dont les trois précédentes. Les autres sont The Lowdown, Silent Night et Wild Cards. Leurs identités de programme sont recoupées par les diffuseurs et les fiches archivées. Ce test ne produit aucune preuve d’année de première diffusion, aucun jeton ni poster. | Contextualisation à poursuivre. La variante ne doit pas servir à écarter un remplaçant exact plausible ou une date contradictoire. |
| Œuvre parente TV | Retirer les coordonnées d’épisode du scoring expérimental avec un titre officiel unique, un lien externe ou une année concordante et sans contradiction forte initiale. **0 proposition supplémentaire** sur les 35 pools. Les sorties qui épuisent la collecte, dont des variantes de `12 12 12`, n’atteignent pas cette expérience. | Maintenir les gardes actuelles. |
| Alias film | Essai sur les 86 sorties avec les mêmes pages. **1 publication correcte**, F9 Extended Cut TMDB 385128. **4 parcours enrichis sans nouvelle sélection**, Valan et trois variantes d’Au nom d’un autre. Ces parcours consomment six lectures d’alias. Aucune réponse manquante dans cet essai. | Intégré, avec la vérification du rang brut avant de demander les alias. |
| Résolution RSS directe | Inventaire local des réponses directes V2. **157** claims TMDB non conflictuels ont publié sans recherche textuelle en V2. Sur **60** films également publiés en V3 avec la même identité, un titre strict concordant et le millésime concordent aussi dans la fiche directe archivée. Ces films ont déclenché **134 accès de recherche** en V3. Il s’agit du volume brut exposé et non d’une économie nette, car la voie directe doit établir sa couverture et les rivalités. | Aucune voie directe activée. Un claim et une fiche typée peuvent encore cacher un homonyme hors de la fiche consultée. |
| Mutualisation | Le sélecteur d’identités à enrichir accepte le classement brut déjà calculé pour cette décision. V2 conserve le classement par défaut. Les contrôles officiels d’appartenance de l’alias, de type, de couverture et d’adjudication restent communs. | Intégré dans les mécanismes existants, sans nouvelle couche. |

Les 3 et 14 propositions de recherche sont des mesures sur pool fixe. Elles n’annulent aucun des 28 arrêts de collision et ne s’additionnent pas entre elles. Le lien officiel de F9 rattache les deux montages au même film. Les sources de validation des programmes attestent le programme et parfois la saison, avec des niveaux de couverture différents pour les épisodes. [Universal F9](https://www.universalpicturesathome.com/movies/f9-the-fast-saga) · [KBS Lovers of Music](https://kbsworld.kbs.co.kr/program/view.php?pg_seq=828) · [HG Distribution Juste nous deux](https://hgagnondistribution.com/fr/titre/juste-nous-deux/) · [Silex Films Connasse](https://www.silexfilms.com/television/fiction/connasse/) · [Disney The Lowdown](https://www.disneyplus.com/explore/articles/the-lowdown-season-2) · [Apple Silent Night](https://tv.apple.com/fr/show/silent-night/umc.cmc.6f2ulqjvsb1cw1ehxetq8wrz6?l=en) · [The CW Wild Cards](https://www.cwtvpr.com/the-cw/shows/wild-cards/episodes)

## Rejeu complet et coût à travail équivalent

| Parcours sur 281 | Posters | Identités corroborées | Sans verdict indépendant | Fausses vérifiées | Sans identité | Accès au transport simulé |
|---|---:|---:|---:|---:|---:|---:|
| V2 | 243 | 171 | 72 | 0 | 38 | 1 773 |
| V3 RSS figée | 195 | 136 | 59 | 0 | 86 | 1 760 |
| V3 avec enrichissement conditionnel | 196 | 137 | 59 | 0 | 85 | 1 770 |

F9 est la seule identité ajoutée. Les 195 publications précédentes gardent leur identité et le SHA-256 du poster. Les 28 refus de collision du collecteur restent identiques. Les étiquettes indépendantes ont le même périmètre que lors du lot RSS. L’absence d’erreur démontrée se rapporte aux identités étiquetées. Les 1 646 réponses archivées suffisent et zéro transport réseau a été exécuté.

Sur les **276 parcours à travail équivalent** selon le statut, l’identité, la matérialisation, le nombre d’opérations et la liste exacte des accès simulés, le CPU médian passe de **13,17 à 12,49 ms** et les allocations médianes de **2 190 160 à 2 194 972 octets**. Une seule passe par moteur ne permet pas de conclure à un gain de CPU. Sur les **5** parcours où les lectures changent, le coût de décision passe de **20 à 27 opérations logiques**, la matérialisation de **0 à 2**, les allocations de **8,50 à 12,06 Mo** et le CPU total de **29,3 à 51,4 ms**. Le rejeu complet passe de 1 235 à 1 242 opérations logiques de décision, et de 390 à 392 opérations logiques de matérialisation.

Le diff du moteur pour ce lot compte **13 lignes ajoutées et 4 retirées dans trois fichiers**. Il ajoute un embranchement conditionnel au collecteur et réutilise le sélecteur d’alias existant. Aucun changement de seuil, de shortlist, de politique de collision ou de writer. Les **84 tests ciblés** incluent le chemin normal V3 et les cas où un alias partagé ne permet pas de départager deux identités.

Les sorties détaillées, les résultats des sondes, le manifeste de référence et le CSV du rejeu sont conservés dans le dossier privé ignoré par Git `tools/parser-benchmark/local/m8-c3/c4-simplification/`. Le corpus et l’archive ont été réutilisés sans collecte fournisseur supplémentaire. Aucun rematching, aucune écriture en base active, aucun commit ni push.

M8-C2 est rétabli dans son périmètre jeux PC. Les identifiants M8-C5 et M8-D sont réinscrits. Leur libellé et leur périmètre d’origine ne figurent pas dans les versions de la roadmap accessibles dans le dépôt.
