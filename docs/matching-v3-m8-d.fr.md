# M8-D — Contre-audit final V2/V3

Audit du 12 décembre 2026. La référence M8-C6 est figée après le correctif des années avant une saison. Les outils ont été recompilés en Release depuis les sources de travail actuelles. La référence V3 est reproduite à l’identifiant et au SHA-256 de l’affiche près, avec 223 publications transversales et 171 PC.

## Protocole et dénominateurs

Le runner d’identification rejoue le parcours V2 et le cœur V3 appelé par Development. Même parsing, mêmes bruts et catégories, mêmes claims RSS, même archive HTTP. Une base et un stockage temporaires vierges par release, sans identité historique ni association manuelle injectée. Le scénario d’instance passe en plus par `FetchPosterWithEngineAsync`, avec des copies SQLite indépendantes issues de la même sauvegarde et des copies des fichiers physiques. Les tentatives s’y enchaînent dans le même ordre et les caches vivent le temps d’un passage.

La sauvegarde SQLite utilise la connexion source en lecture seule et l’API de sauvegarde cohérente avec le WAL. Le corpus récent prend les 250 dernières dates de publication avec date d’insertion en secours, après exclusion des IDs et bruts normalisés des deux historiques. Le regroupement indicatif par catégorie, titre nettoyé actuel et année parsée sert à compter les variantes. Il reste sensible aux synonymes et aux millésimes de distribution. Une identité indépendante confirmée, lorsqu’elle existe, prévaut pour l’examen de l’œuvre. Il y a des recouvrements entre la cohorte sans affiche et les autres cohortes, donc les lignes des tableaux ne sont pas additionnées.

Un parcours couvert dispose de chaque réponse HTTP que son moteur a demandée. Les verdicts distinguent une couverture absente, une erreur réelle reçue, une preuve interne indisponible malgré des captures complètes, et une abstention de politique. Les labels sont repris des audits précédents et des vérifications par œuvre. Le rapport sépare les identités retenues, les identités corroborées et les posters effectivement écrits. La colonne « sans affiche » compte une identité retenue sans publication. Une absence de contradiction sur la partie étiquetée ne permet pas de déduire un taux d’erreur pour les décisions non vérifiées.

## Résultats globaux

Notation des cellules doubles **V2 / V3**. Les cohortes transversale et récente sont couvertes à 100 % dans les deux moteurs. La collecte récente a ajouté 1 516 clés uniques au journal partagé, dont 189 affiches, 1 315 réponses JSON HTTP 200 et 12 réponses 404. Le rejeu fermé reproduit toutes les décisions, images et requêtes de cette collecte. L’archive finale contient 4 367 clés.

| Corpus | Releases / groupes d’œuvre indicatifs | Couverts V2 / V3 | Identités corroborées | Fausses confirmées | Identités non vérifiées | Abstentions | Erreurs observées | Identité sans affiche | Posters |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Transversal historique | 281 / 174 | 281 / 281 | 173 / 160 | 0 / 0 | 70 / 63 | 37 / 58 | 1 / 0 | 0 / 0 | **243 / 223** |
| Jeux PC | 334 / 288 | 199 / 242 | 19 / 27 | 0 / 0 | 145 / 145 | 33 / 69 | 2 / 1 | 0 / 1 | **164 / 171** |
| Récent indépendant | 250 / 160 | 250 / 250 | 36 / 3 | 3 / 0 | 187 / 183 | 24 / 64 | 0 / 0 | 0 / 0 | **226 / 186** |
| Sans affiche, isolation | 637 / 356 | 101 / 120 | 20 / 4 | 3 / 0 | 68 / 50 | 26 / 66 | 1 / 0 | 0 / 1 | **91 / 53** |

L’échantillon étiqueté récent vise en priorité les divergences, avec seulement quelques contrôles communs. Les 3 fausses associations V2 représentent une œuvre, *J.E.*. Le claim RSS désigne TMDB 4230, *PB&J Otter*, et V2 l’utilise directement pour la fiche, les crédits et l’image. V3 consulte le catalogue et observe l’émission québécoise TMDB 77085, puis s’abstient. Ce comportement prévient l’erreur mais laisse une identité correcte non publiée. [Saison 34 de J.E.](https://www.journaldequebec.com/2026/08/29/tele-quebecoise-10-emissions-daffaires-publiques-et-de-service-ainsi-que-des-series-documentaires-a-ne-pas-manquer)

Sur les 42 publications récentes exclusives à V2, **35 sont corroborées** sur 15 identités, trois sont incorrectes et quatre restent sans verdict indépendant. Sur les 637 parcours isolés sans affiche, 83 sont entièrement couverts par les deux moteurs. V2 conserve 17 publications malgré une capture manquante sur une branche de recherche. Les taux de qualité de cette cohorte restent indéterminés. Les trois erreurs correspondent aux mêmes releases de *J.E.* déjà comptées dans le corpus récent.

Les quatre divergences récentes sans verdict sont deux variantes de *Star Academy, retour au château*, *Permafrost* et *Pitch*. La portée exacte du programme dérivé, la collision de millésime et l’absence d’indices pour un titre générique ont motivé cette réserve. Les deux exclusivités V3, *Soul* et *The Boy*, sont corroborées. L’ensemble récent compte 184 publications communes avec la même identité. La baisse est concentrée dans les séries, notamment 12 variantes d’*Alice*. [Soul, Disney](https://movies.disney.com/soul) · [The Boy, BBFC](https://www.bbfc.co.uk/release/the-boy-q29sbgvjdglvbjpwwc00mzi5mja) · [Alice, HBO Max](https://www.hbomax.com/fr/fr/show/a6aca974-ad0a-481e-a50b-415420aeb77f)

Sur l’historique transversal, V3 renonce à 18 publications V2 corroborées et en gagne cinq, parmi 27 sorties et sept entrées. Sur PC, V3 gagne douze publications dont onze ont une abstention V2 et une manque de capture côté V2. Quatre des cinq publications exclusives V2 sont corroborées. Les 159 images PC communes sont identiques à l’octet près. Pour la vidéo, 103 des 216 images communes historiques et 106 des 184 récentes ont le même SHA-256. Les identités communes concordent toutes. Les différences d’image restent distinctes des erreurs d’identité, et la préférence d’affiche n’a pas été qualifiée ligne par ligne.

### Publications et groupes par catégorie

| Cohorte | Catégorie | Releases / groupes | Posters V2 / V3 | Groupes avec poster V2 / V3 |
| --- | --- | ---: | ---: | ---: |
| Historique | Film | 183 / 125 | 154 / 141 | 104 / 99 |
| Historique | Série | 86 / 37 | 82 / 75 | 36 / 30 |
| Historique | Animation | 2 / 2 | 2 / 2 | 2 / 2 |
| Historique | Émission | 7 / 7 | 5 / 4 | 5 / 4 |
| Historique | Spectacle | 1 / 1 | 0 / 0 | 0 / 0 |
| Historique | Jeu Windows | 2 / 2 | 0 / 1 | 0 / 1 |
| PC | Jeu Windows | 334 / 288 | 164 / 171 | 135 / 142 |
| Récent | Film | 164 / 124 | 154 / 141 | 119 / 111 |
| Récent | Série | 65 / 24 | 53 / 27 | 24 / 15 |
| Récent | Animation | 5 / 5 | 3 / 4 | 3 / 4 |
| Récent | Émission | 16 / 7 | 16 / 14 | 7 / 5 |

Aucun jeu, anime routé Jikan, livre, BD ou audio dans le corpus récent. Le rapport détaillé par release contient la couverture, les labels, le statut, l’identité et le SHA-256. Le détail par catégorie se trouve dans `summary.txt`.

## Qualification en instance locale

La sauvegarde compte 5 433 releases. L’inventaire vérifie les fichiers plats ainsi que le fichier original du magasin canonique, pour la release et son entité. Il reste 637 absences physiques, dont **505 sur des sources actives** et 132 sur des sources inactives. Les 637 sont sans chemin de fichier renseigné sur la release et l’entité. Les 129 dernières tentatives enregistrées V2 concernent des sources inactives. Parmi les actives, 160 portent un diagnostic V3 et 345 n’ont pas de diagnostic attribuable. Trois diagnostics V3 supplémentaires concernent des sources actuellement inactives. La comparaison avec la sauvegarde pré-V3 retrouve 143 de ces releases déjà dépourvues de fichier renseigné à cette date, dont 129 avec diagnostic V2 actuel. Les deux exports Retro Fetch réels de la même période recensent chacun 206 refus, dont 124 `stale`. Leur recouvrement empêche de les additionner.

Sur la copie avec entités et fichiers, avec l’archive complétée, V2 rend une affiche physique disponible pour **97 des 505 actives**, V3 pour **2**. La couverture active est de 112 parcours V2 et 360 V3. Les arrêts protégés sont couverts dès le retour du writer. Pour les 132 inactives, la couverture est 47 et 132, avec une publication V2 et zéro V3. Avant les nouvelles captures, le même scénario donnait 26 et 2 publications actives. V2 atteint aussi une publication sur une source inactive lorsqu’on appelle directement l’entrée par ID. Ce passage hors ordonnanceur sert de diagnostic et ne caractérise pas le Retro Fetch normal. V3 rend 347 réponses 409 sur les actives, avec 346 refus `stale` de la réutilisation et une autre protection de routage. Les 132 inactives rendent 409 en V3. Les deux publications communes sont *The Lowdown* et *Pil*. La ventilation active V2 est de 50 séries, 45 films, une émission et une animation. V3 publie une série et un film. Dans le passage V2, 72 des 97 publications actives n’émettent aucune requête HTTP simulée. Le passage avant complément en comptait 20 sur 26, notamment des variantes de *Dexter Resurrection*, *Snake Eyes* et *Percy Jackson*. Ce résultat mesure l’effet cumulé de l’état SQLite et de la réutilisation, sans attribuer chaque économie à un cache particulier. La copie contient 13 reçus de réutilisation antérieurs. Aucun des 637 appels directs au chemin de réutilisation V3 ne trouve de donneur applicable.

**Le frein principal de l’instance se situe avant le score.** Sur 373 absences rattachées à une entité partagée, 373 présentent une fratrie parmi les refus `stale` du parcours direct. Le contrôle transactionnel exige qu’une écriture à portée d’entité reste compatible avec chaque release rattachée. Une amélioration doit distinguer l’utilisation d’une identité attestée au niveau de la release, la réparation d’une référence d’affiche et la modification de l’entité. Supprimer la validation de la fratrie exposerait les associations voisines. Un diagnostic de groupe incompatible aiderait à séparer ce cas d’une véritable modification concurrente. [Garde du writer](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.V3Publication.cs) · [Entrée de réutilisation](../src/Feedarr.Api/Services/Posters/PosterFetchService.V3Reuse.cs)

Deux cibles actives, deux variantes de *L’Arc* (2005), ont des titres bruts **et des hashes différents** du donneur V3 TMDB 1963. Le titre, le type et l’année concordent, et les claims TMDB et IMDb de chaque cible sont concordants avec le donneur. Les deux cibles appartiennent à une autre entité. C’est une exposition mesurée de **deux releases, une œuvre**, pour un futur transfert attesté limité à la release. L’économie maximale est une recherche et un téléchargement par cible si le donneur passe les autres gardes et que les octets sont encore valides. Une réutilisation effective n’a pas été démontrée sur ces deux cibles. [Recherche des donneurs](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.V3Reuse.cs)

## Freins prioritaires et gains potentiels

Les chiffres ci-dessous désignent les témoins exposés avant implémentation. Certaines entrées historiques représentent le même brut dans deux cohortes.

| Priorité | Preuve et cause | Expérience à faire avant intégration |
| --- | --- | --- |
| 1. Entités partagées | 346 actifs refusés dès la réutilisation. 95 publications actives de plus dans le rejeu V2 avec état. Le stock affecté et les 95 publications constituent deux dénominateurs distincts. | Valider une écriture circonscrite à une release et un diagnostic explicite. Reprendre les variantes à titre brut et hash différents avec un donneur attesté. Commencer par les deux variantes de *L’Arc*. Prouver l’innocuité vis-à-vis des voisines, des liens et des révisions. |
| 2. Jeux PC, couverture pertinente | *Until Dawn* voit le remake PC IGDB 284721 et le jeu PS4 7609, puis la recherche large atteint le plafond. *Dead Space Remake* voit IGDB 159119 dans la recherche directe, puis des résultats de sonde hors portée bloquent cinq releases. *God of War* 2018 19560, *Alan Wake Remastered* 167611 et *Dark Souls Remastered* 81085 sont visibles, avec arrêt sur sonde non vide. Les deux derniers apparaissent dans la réponse large. Cela expose **neuf releases, cinq œuvres**. | Arrêter lorsqu’un candidat officiel compatible PC est suffisamment soutenu et que les rivaux observés sont hors portée. Distinguer remake, remaster, mod et original. Vérifier les faux positifs avec le contrôle *Halloween* et avec plusieurs homonymes PC. |
| 3. Éditions commerciales et ports | *Red Dead Redemption II Ultimate* 103206 figure dans l’archive et V2 le publie. V3 renvoie `capture-unavailable` avec toutes les réponses HTTP présentes. *Red Dead Redemption* expose un port et un bundle PC concurrents. *God of War Ragnarök Deluxe* atteint RAWG après des réponses IGDB vides, alors que le jeu de base 112875 est publié séparément par les deux moteurs. | Distinguer édition identifiée, jeu parent et image compatible. Tester le chemin sur les quatre releases d’éditions déjà corroborées dans M8-C2. Réserver la relation parent à la corroboration ou au choix d’image lorsque l’édition reste distincte. |
| 4. Séries, fenêtres et rivaux | *H* 20169 est exact et visible dès la première page, dont TMDB annonce 500 pages. *12 12 12* 254630 est correctement transmis au fournisseur et visible dès la première page, mais la recherche large annonce dix pages par langue. *Silo* 125988 rencontre l’homonyme 256215 et une preuve discriminante insuffisamment exploitable. *Alice* 300398 est visible, puis la preuve de première diffusion du rival est indisponible. | Qualifier une couverture du titre exact et des rivaux pertinents au lieu d’exiger toutes les approximations. Autoriser une identité exacte de type compatible sans année quand aucun rival significatif ni contradiction ne subsiste. Pour les vrais homonymes, exploiter la langue, le diffuseur et la portée réellement observés. Conserver les contre-épreuves à plusieurs exacts. |
| 5. Films, fenêtres et collisions | Les deux variantes de *Sundays* voient TMDB 1443576 dans une fenêtre française cohérente. Un ID répété dans les pages anglaises annule le plan. Les deux lignes *Malignant* voient deux homonymes exacts de 2021, TMDB 619778 et 803405. Le suffixe de la release n’établit pas à lui seul l’identité du film. | Tester une fenêtre pertinente et stable avec contrôle des rivaux déjà observés pour *Sundays*. Préserver la protection sur les exacts de même année tant qu’une preuve exploitable manque, en particulier *Malignant*. |

Sources indépendantes pour les témoins. [H, CANAL+](https://www.canalplus.com/series/h-saison-1/h/107461_50016/saisons/) · [12 12 12, Apple TV](https://www.apple.com/uk/tv-pr/news/2026/08/apple-tv-unveils-first-look-at-12-12-12-new-heist-drama-starring-and-executive-produced-by-emmy-award-nominee-anthony-mackie-and-golden-globe-and-critics-choice-awards-nominee-jamie-dornan/) · [Silo, Apple TV](https://www.apple.com/tv-pr/news/2024/10/apple-tv-unveils-trailer-for-second-season-of-globally-acclaimed-hit-drama-silo/) · [Alice, HBO Max](https://www.hbomax.com/fr/fr/show/a6aca974-ad0a-481e-a50b-415420aeb77f) · [Sundays, ministère espagnol de la Culture](https://www.cultura.gob.es/cultura/areas/cine/mc/spanish-kaleidoscope/films/fall-25/sundays.html).

Sources indépendantes PC. [Until Dawn, PlayStation](https://blog.playstation.com/?p=394794) · [Dead Space, EA](https://news.ea.com/press-releases/press-releases-details/2023/Dead-Space-Remake-of-theSci-Fi-Survival-Horror-Classic-Now-Available-on-PlayStation-5-Xbox-Series-XS-and-PC/default.aspx) · [Alan Wake Remastered, Remedy](https://www.alanwake.com/remastered/) · [God of War, PlayStation](https://www.playstation.com/en-sg/god-of-war/) · [Red Dead Redemption PC, Rockstar](https://www.rockstargames.com/fr/newswire/article/akk517589a9779/red-dead-redemption-and-undead-nightmare-now-available-on-pc) · [Éditions PC vérifiées en M8-C2](matching-v3-m8-c2-finalisation.fr.md).

## Performance et maintenabilité

Trois passes appariées sur 80 releases sélectionnées de manière reproductible, moitié transversal et moitié PC, avec même décision et mêmes octets quand l’affiche existe. Le premier cas de chaque processus est écarté pour limiter l’effet de démarrage. Les chiffres ci-dessous sont les médianes des trois mesures par passe. Les temporisations des fournisseurs sont hors mesure.

| Mesure locale | V2 | V3 |
| --- | ---: | ---: |
| CPU médian / p95 | 57,98 / 134,77 ms | 14,04 / 30,92 ms |
| Durée médiane / p95 | 40,69 / 104,96 ms | 13,96 / 24,71 ms |
| Allocation médiane / p95 | 1 827 856 / 3 585 240 octets | 1 794 664 / 3 780 352 octets |
| Requêtes simulées sur les 80 cas, par passe | 415 | 465 |

V3 consomme moins de CPU local sur cet échantillon et davantage de requêtes simulées, avec une queue d’allocations plus élevée. Sur le corpus transversal complet, V2/V3 rejouent 1 773/1 825 requêtes, et sur les 250 indépendantes 2 060/2 039. Les compteurs de décision sont 711/1 244 sur l’historique et 831/1 523 sur le récent. En PC V3, les 2 187 opérations de budget incluent des réservations logiques et ne représentent pas 2 187 transports. La matérialisation V2 et V3 expose des compteurs différents, donc les requêtes observées au niveau HTTP sont le comparateur commun. Sur la copie d’instance avec archives complétées, les moteurs émettent respectivement 1 096 et 200 requêtes simulées, avec une différence importante de nombre d’arrêts et d’affiches produites.

Le parsing partagé a été chronométré à part sur 1 502 entrées et trois passes de 12 016 mesures. Médiane 83–85,5 µs, p95 300,1–312,2 µs et 53 560 octets par entrée médiane. Le profil de l’instance ne permet pas de convertir les hits de cache en économies à travail constant lorsque le writer V3 sort avant collecte, ni d’extrapoler les timings hors ligne en latence de production.

Une passe instrumentée dans une copie privée des sources trace les ouvertures logiques de connexion SQLite et les instructions hors PRAGMA. Les statuts, identités, images et appels reproduisent exactement la passe non instrumentée. Sur les **505 actives**, V2/V3 utilisent **5 953 / 2 303 ouvertures** et **13 733 / 5 534 instructions**. Ces totaux reflètent aussi les sorties V3 anticipées. Sur les deux publications communes, *Pil* et *The Lowdown*, V2/V3 totalisent respectivement **77 / 62 ouvertures** et **215 / 156 instructions**. Cet échantillon de deux publications est trop réduit pour extrapoler à toutes les catégories.

En production, la suspension RAWG est portée par l’état du fournisseur partagé. Elle coupe les transports suivants pour le même identifiant de configuration jusqu’à une réactivation explicite. Les tests de quota vérifient l’arrêt après une seule réponse et l’absence de relance automatique après une sonde ratée. L’historique des logs de cette instance contient toutefois **9 804 diagnostics V2 de quota pour 72 releases**. Ces traces établissent des tentatives logiques répétées, sans visibilité sur le nombre de transports RAWG de cette période. La sauvegarde récente garde trois diagnostics V3 de quota sur des releases sans affiche. M7 doit vérifier les compteurs par cycle et éviter le travail de secours déjà connu indisponible. Les 92 absences d’archive PC côté V3 restent séparées du quota effectivement rejoué.

Le noyau explicitement nommé V3 compte **1 060 lignes** dans les six fichiers d’intégration, matérialisation, publication, réutilisation et dépôt, et le fichier de preuve. Ce périmètre exclut le score, les politiques et collecteurs partagés. Le diff accumulé depuis M6-C touche 37 fichiers de production, **+873 / −263 lignes**, parsing compris. Trois fichiers de chemins V2 vidéo, jeux et anime représentent **594 lignes candidates à suppression** après qualification. Le comptage est un inventaire brut, dont il faut extraire les portions de secours encore nécessaires. Les 226 lignes des chemins audio/livres/BD n’entrent pas dans cette suppression avant validation de leurs parcours. Le sélecteur temporaire Development, la branche du rollback et les diagnostics devenus orphelins s’ajoutent au nettoyage M7. Les gardes transactionnelles, le writer, le rafraîchissement établi et les fournisseurs partagés restent requis.

## Complément — Millésime avant saison ou épisode

Le [CSV M8-C6](../tools/parser-benchmark/local/m8-c6/season-year/audit-saisons.csv) contient 482 lignes. Sur les **282 épisodes individuels**, **275** conservent un nombre à quatre chiffres en fin de titre nettoyé. Ils couvrent **41 couples littéraux titre/année, 40 après neutralisation de la casse** (*Alice*). Dans 271 lignes, le reçu temporel conserve à la fois un nombre du titre et une hypothèse d’année d’œuvre. Les quatre variantes de *12 12 12* relèvent d’un chevauchement avec une date calendaire non qualifiée. Ces 275 occurrences décrivent une ambiguïté de projection. Le CSV fournit aussi 193 saisons sans épisode avec une année extraite et hypothétique, sur 89 groupes normalisés. [Règle de parsing](../src/Feedarr.Api/Services/Title/TitleParser.Context.cs) · [Qualification temporelle](../src/Feedarr.Api/Services/Title/TitleParser.Temporal.cs)

| Comparaison dans le CSV | Saison seule | Épisode individuel |
| --- | --- | --- |
| Premier plan | Titre sans millésime, année hypothétique | Titre avec millésime, sans année de requête |
| Second plan | Ancienne graphie datée, sans année de requête | Titre sans millésime, année hypothétique |
| Contraintes | Saison ou plage de saisons | Saison et épisode |
| Intersection avec les rejeux historiques | 2 lignes, 2 publications V2 et V3 | 31 lignes, 30 bruts et 11 groupes. 29 publications V2 et 27 V3 |

Pour TMDB TV, le millésime hypothétique dans le candidat n’est pas envoyé comme filtre. Avec les deux graphies maintenues, inverser leur ordre ne fait pas mécaniquement économiser un appel. Le collecteur ouvre les plans et contrôle la pagination. Les deux refus historiques d’*Alice* concernent la preuve de première diffusion d’un rival. Les deux refus de *12 12 12* atteignent le budget de la recherche large. La graphie sans millésime est déjà transmise dans les deux cas. Aucun gain de publication n’est démontré par l’harmonisation seule. [Génération TV](../src/Feedarr.Api/Services/Matching/TelevisionSearchInput.cs) · [Collecte](../src/Feedarr.Api/Services/Posters/MovieYearSearchCollector.cs)

**Potentiel mesuré dans les réponses existantes.** Sur les 31 lignes d’épisodes historiques, V3 émet 62 recherches TMDB datées sur 140 recherches TMDB TV. Les 62 réponses sont vides, sur 22 clés distinctes. Les 29 recherches TVmaze datées sont aussi vides. En tout, 91 appels simulés représentent le plafond observé sur ce sous-ensemble si la graphie datée devient un secours conditionnel. V2 en émet 23 sur ces épisodes. Sur les deux saisons historiques, les six recherches datées V3 sont également vides, quatre côté TMDB et deux côté TVmaze. Les archives contiennent les deux graphies pour 12 des 40 groupes, dont 11 avec des pages complètes dans les deux langues. Aucune graphie datée n’y ajoute d’identité. La fenêtre propre de *12 12 12* reste incomplète à cause du budget. Les réponses manquent pour généraliser cette économie aux 275 épisodes. Sur les 17 épisodes encore sans affiche retrouvés à l’identique dans la copie M8-D, V3 s’arrête sur des captures manquantes dans tous les cas, dès la première recherche datée. Cela limite la comparaison hors ligne et ne démontre pas un échec du fournisseur.

**Regroupement et réutilisation.** Une projection commune rapproche 92 épisodes et 28 saisons sur 10 groupes titre/année. À saison égale, cela donne 87 épisodes sur neuf groupes-saisons et 192 paires épisode/saison. Dans la copie SQLite qui a servi au CSV, 176 de ces paires partagent déjà une entité. Aucun hash valide commun ni reçu V3 n’est observé parmi les paires, et 114 ont deux hashes valides différents. Le rapprochement peut servir à partager des résultats de recherche ou à présenter une identité parente attestée. Les portées épisode et saison, les preuves RSS, les révisions et le writer restent distincts. L’harmonisation de `TitleClean` ne rend aucun de ces transferts admissible avec les contrôles actuels. [Preuve de publication](../src/Feedarr.Api/Services/Matching/V3PublicationProof.cs) · [Recherche du donneur](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.V3Reuse.cs)

**Conclusion.** Prioriser une expérience de recherche TV commune pour Sxx et SxxExx, avec la graphie sans millésime en premier lorsqu’un millésime adjacent est suffisamment corroboré et la graphie complète en secours lorsque l’identité ou la couverture reste incertaine. Évaluer ce changement séparément d’une modification du titre stocké et de la réutilisation d’affiche. Conserver les deux lectures pour un nombre plausible du titre, un millésime de diffusion ou de saison et les dates compactes. Les contre-épreuves incluent les huit *Blade Runner 2099* du CSV, *Dexter Resurrection 2026* face à une première diffusion en 2025, ainsi que *1883*, *1923*, *24* et *12 12 12*. [Tests des titres numériques](../src/Feedarr.Api.Tests/TitleParserEpisodicIdentityYearTests.cs)

Ce complément réutilise le CSV, les traces et les captures M8-D. Le calcul privé est dans `season-complement.py` et `season-complement.txt`. Aucune expérience décisionnelle avec une politique modifiée n’a été exécutée.

## Correction prioritaire — Réutilisation et publication au niveau de la release

Le premier essai a utilisé les deux variantes de *L’Arc* sur la copie M8-D et les fichiers existants. L’itération a ensuite couvert les 505 releases actives sans affiche, depuis le même état initial, dans le même ordre et avec la même archive. Aucun complément fournisseur n’a été réalisé.

Quand la fratrie est incompatible, le writer existant peut retirer le lien à l’entité de la release cible à l’intérieur de sa transaction, puis utiliser ses écritures et références d’affiche habituelles. L’identité de la cible, la révision, le snapshot RSS, les protections manuelles et la stabilité de l’ensemble des voisines sont toujours contrôlés. L’entité partagée reste intacte lors de ce retrait. Le diagnostic `incompatible-siblings-release-only` documente la portée d’écriture. Un donneur devenu invalide laisse le matching reprendre si la cible est encore admissible. Une cible modifiée conserve le diagnostic `stale`. [Validation du writer](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.V3Publication.cs) · [Publication](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.VideoPublication.cs) · [Réutilisation](../src/Feedarr.Api/Services/Posters/PosterFetchService.V3Reuse.cs)

La réutilisation entre bruts et hashes différents est limitée aux identités TMDB attestées par le titre compatible, le type et les claims TMDB et IMDb corroborés localement. Les liens TVDB fournis et les éditions sont vérifiés. Une année de première diffusion explicitement contradictoire empêche le transfert. Une identité historique peut servir de donneur si son snapshot versionné, ses liens, son propriétaire d’image et sa référence de stockage concordent. Les octets de l’affiche sont vérifiés sous les verrous existants. Une cible réutilisée ne devient pas un nouveau donneur. [Recherche et validation des donneurs](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.V3Reuse.cs) · [Concordance des variantes](../src/Feedarr.Api/Services/Matching/LocalIdentityReuse.cs)

| 505 releases actives, copie avec état | V3 auditée | V3 corrigée |
| --- | ---: | ---: |
| Affiches publiées | 2 | **60** |
| Réutilisations sans recherche ni téléchargement | 0 | **30** |
| 409 | 347 | **1** |
| Parcours arrêtés sur une absence d’archive | 145 | **409** |
| Requêtes HTTP simulées | 200 | 603 |
| CPU total / médiane | 1,29 s / 1,40 ms | 2,17 s / 2,07 ms |
| Durée totale / médiane | 1,30 s / 1,40 ms | 2,21 s / 2,07 ms |
| Allocations totales / médiane | 208 Mo / 367 ko | 409 Mo / 473 ko |
| Instructions SQLite hors PRAGMA / ouvertures | 5 534 / 2 303 | 11 600 / 4 686 |

Les coûts de cette passe incluent le travail auquel les 409 mettaient fin auparavant. La hausse des absences d’archive s’explique par l’accès effectif à la collecte des releases jusque-là bloquées. Le 409 restant est un refus de routage sur un spectacle. Le comparatif V2 de 97 publications reste le point de comparaison M8-D pour cette copie, avec ses propres lacunes de couverture et les identités non vérifiées déjà signalées.

Les **58 publications récupérées** couvrent 12 identités corroborées au niveau de l’œuvre. *L’Arc* réutilise deux fois le même donneur V3. Pour *Fear the Walking Dead*, la première publication permet 16 réutilisations sur les variantes suivantes. Neuf variantes de *Percy Jackson* réutilisent des affiches historiques dont la référence et le SHA-256 sont vérifiés. Les autres reprises couvrent *The Roughneck*, *Sew Torn*, *Chloe*, *Jack Taylor*, *The Great Wall*, *Inferno*, *The Accountant*, *Cult of Chucky* et *Control Resonant*. Les tests identifient le jeu parent de la mise à jour, sans vérifier le contenu des fichiers distribués. *Dexter Resurrection* reste limité par les captures et l’absence de donneur attesté avec affiche réutilisable. *Titans* atteint la décision existante et s’abstient faute de preuve exploitable. [L’Arc, Festival de Cannes](https://www.festival-cannes.com/en/f/hwal/) · [Fear the Walking Dead, AMC](https://www.amc.com/blogs/how-to-watch-fear-the-walking-dead--1062796) · [Percy Jackson, Disney+](https://www.disneyplus.com/explore/articles/percy-jackson-season-3) · [The Roughneck, Voltage Pictures](https://www.youtube.com/watch?v=6tNJ_qBfKtg) · [Sew Torn, Vertigo](https://www.vertigoreleasing.com/movie/sew-torn-1) · [Chloe, Sony](https://www.sonypictures.com/movies/chloe) · [Jack Taylor, Acorn TV](https://acorn.tv/jacktaylor/) · [The Great Wall, Universal](https://www.universalpicturesathome.com/movies/the-great-wall) · [Inferno, Sony](https://www.sonypictures.com/movies/inferno?hs317=home_BB_inferno) · [The Accountant, Warner via Apple TV](https://tv.apple.com/us/movie/the-accountant/umc.cmc.6bgpmgz76x46tw3qd1jlsj1mm) · [Cult of Chucky, Universal](https://www.universalpicturesathome.com/movies/cult-of-chucky) · [Control Resonant, Remedy](https://www.remedygames.com/article/control-resonant-is-out-now)

Le diff SQLite contrôle les lignes complètes avant et après. **48 releases** ont été isolées de leur entité. Les **12 entités modifiées** ne regroupent à l’issue du rejeu que des releases publiées et compatibles. Les autres cibles n’ont changé que de diagnostic. Les releases hors cible et les références du magasin canonique sont identiques. Les contrôles SQLite d’intégrité et de clés étrangères passent. Les 30 réutilisations se répartissent en 21 reçus V3 et neuf donneurs historiques corroborés.

Les références **223 transversales, 171 PC, 186 récentes** conservent leur statut, leur identité et le SHA-256. Les trois releases de *J.E.* continuent de refuser le claim erroné. **163 tests ciblés passent**, dont les cas de modification concurrente du donneur, de protection de la cible, d’édition incompatible, d’année contradictoire et de fichier corrompu. Le [différentiel privé](../tools/parser-benchmark/local/m8-d/reuse-correction/actual-comparison.csv) détaille les appels, les diagnostics et les images par release.

## Intervention vidéo — Millésime avant saison ou épisode

Les 482 lignes du CSV initial ont été reparsées. Sur les 275 épisodes concernés, **255 changent uniquement de titre nettoyé et d’année**. La règle commune Sxx/SxxExx conserve les chiffres du titre, les dates de diffusion des épisodes et les marqueurs calendaires. Un épisode requiert une chaîne technique délimitée avec langue, résolution, source et codec. Un intercalage toléré pour nettoyer le suffixe ne suffit pas à lui seul pour extraire l’année. Le reçu temporel conserve le millésime comme hypothèse et la lecture comme nombre du titre. Les 20 autres épisodes gardent leur projection initiale, dont les huit *Blade Runner 2099*. [Reconnaissance du suffixe](../src/Feedarr.Api/Services/Title/TitleParser.Suffix.cs) · [Qualification temporelle](../src/Feedarr.Api/Services/Title/TitleParser.Temporal.cs)

V3 collecte d’abord le titre sans millésime lorsque cette lecture est qualifiée. Le décideur habituel peut conclure à l’issue du premier plan si l’identité admise a un titre officiel exact et une année de première diffusion concordante. Si le premier plan est couvert et que cette preuve manque, la seconde graphie est recherchée dans le budget restant. Les observations et le cache de preuves du premier passage sont réutilisés. Les arrêts de couverture et les gardes de collision sont maintenus. [Plans TV](../src/Feedarr.Api/Services/Matching/TelevisionSearchInput.cs) · [Exécution V3](../src/Feedarr.Api/Services/Posters/PosterFetchService.V3Integration.cs)

| Cohorte | Posters avant / après | Requêtes simulées évitées |
| --- | ---: | ---: |
| 281 transversales | 223 / 223 | 99 |
| 250 récentes | 186 / 186 | 30 |
| 334 jeux PC | 171 / 171 | 0 |
| 505 actives sans affiche, copie avec état | 60 / 60 | 1 |

Sur les **91 recherches datées vides** identifiées dans les épisodes historiques, **81 sont éliminées**, dont 54 TMDB et 27 TVmaze. Les 18 économies historiques supplémentaires concernent des lignes hors de ces 31 témoins. Les comparaisons utilisent un contrôle compilé depuis les mêmes sources, avec seulement cette intervention retirée. Ce contrôle isole notamment une capture film manquante sur *The Beast* qui existe déjà dans l’état courant. Aucune identité ni aucun SHA-256 publié ne change, et le claim erroné de *J.E.* reste refusé. La copie avec état conserve aussi les 30 réutilisations et son unique 409 de routage. Elle retire 22 requêtes et en ajoute 21, avec 13 premières clés manquantes différentes et 410 parcours incomplets dans chaque version. Aucun appel réseau fournisseur n’a été ajouté.

Les quatre bruts de *12 12 12* conservent le titre projeté `12 12 12 2026`, `Year=null`, `AirDate=null` et les deux lectures temporelles. Chacun rejoue les quatre mêmes requêtes et conserve le refus `not_evaluable_search_budget`. Le nombre du titre reste entier dans les requêtes. Le dépassement du budget de collecte explique l’abstention dans ces captures.

Les **87 rapprochements** ont été repassés par la recherche de donneurs sur la copie issue du correctif précédent. **70** cibles portent déjà une référence d’affiche et **13** sont absentes de cette copie récente. Les **quatre** restantes, des épisodes de *Percy Jackson*, n’ont aucun donneur qualifié parmi les saisons rapprochées. Le rapprochement du titre et de l’année ne fournit ni preuve RSS TMDB/IMDb ni preuve de portée transférable. Aucun nouveau transfert saison-épisode n’est démontré. Les fichiers de mesure sont dans `tools/parser-benchmark/local/m8-d/video-years/`. **1 127 tests ciblés passent.**

## Décision vidéo pragmatique — Admission des homonymes datés

Le témoin [159603, *Only for Love*](../tools/parser-benchmark/fixtures/m8-d-only-for-love.json) avait déjà un parsing correct. La copie de la release confirme `Only for Love`, 2023, S01, 1080p, WEB-DL, x264 et le groupe MrHulk. Le RSS désigne TMDB 233194. La collecte complète rapporte deux titres officiels anglais exacts. La fiche de 233194 confirme la première diffusion en 2023 et une saison 1 de 36 épisodes. Celle de 197526 donne 2022 et une saison 1 de six épisodes. L’ancien décideur émettait `rival-premiere-link-unavailable` parce qu’il attendait une preuve indépendante de première diffusion pour lever la collision. Les neuf réponses de décision étaient disponibles lors du rejeu initial. Le V3 corrigé publie TMDB 233194 sur SQLite temporaire en six lectures de décision et deux lectures de matérialisation. Onze clés ont été archivées exclusivement pour ce témoin, dont les deux lectures de matérialisation nécessaires à la vérification effective.

La politique exacte existante prend en compte un claim TMDB concordant quand le candidat est déjà admissible sur le titre officiel, le type et la portée vérifiée et que sa première diffusion concorde avec le millésime hypothétique. Un IMDb fourni doit aussi être vérifié. Chaque rival exact doit posséder un millésime observé différent. Une preuve de première diffusion concomitante ou un lien partagé conserve le refus. Une approximation sans épisode vérifié ne force plus à rechercher une preuve indépendante à son sujet dans ce cas. Le classement contextuel épisodique conserve sa branche existante. [Politique exacte](../src/Feedarr.Api/Services/Matching/ExactIdentityPolicy.cs)

| Cohorte | Publications avant → après | Variation des requêtes simulées |
| --- | ---: | ---: |
| 281 transversales | 223 → 224 | +2 |
| 250 récentes | 186 → 198 | −6 |
| 334 jeux PC | 171 → 171 | 0 |
| 505 actives sans affiche, copie avec état | 60 → 60 | 0 |

Les identités et SHA-256 des publications de référence restent identiques. Les 12 gains récents sont les variantes déjà corroborées d’*Alice*, toutes TMDB 300398. Une autre ligne d’*Alice* est récupérée dans le transversal. Le témoin 159603 est mesuré séparément. Le refus du claim RSS incorrect de *J.E.* et les 30 réutilisations locales sont préservés. L’harmonisation Sxx/SxxExx reste à **81 recherches vides évitées sur 91**.

| Témoin prioritaire restant | Cause observée avec les captures existantes |
| --- | --- |
| *H* et *12 12 12* | L’exact est visible mais la fenêtre pertinente reste insuffisamment établie lorsque le plan atteint le budget. Les quatre variantes calendaires numériques conservent leurs requêtes et leur refus. |
| *Silo* et *Titans* | L’identité plausible est visible. Les observations disponibles ne démontrent pas un arbitrage générique sûr sur la portée ou l’homonymie. |
| *Dexter Resurrection* | Sur la copie locale, les variantes concernées atteignent la lecture d’épisodes qui manque dans l’archive. |
| *Sundays* | L’identité attendue figure dans le plan français. Le doublon de pagination anglais échoue au contrôle de couverture actuel. La qualification d’une fenêtre pertinente indépendante reste ouverte. |

### Titres multilingues et réutilisation

Le rejeu du témoin illustre les données disponibles à la collecte. Pour TMDB 233194, les réponses portent le titre original chinois et le titre officiel anglais. Pour TMDB 197526, elles portent aussi *L’Inspiration du cœur* côté français. Les projections de candidats savent porter une langue, mais le snapshot persistant release/entité conserve un seul `ext_title` sans indication de locale. Les 847 lignes ARR de la copie contiennent 679 titres originaux renseignés et 760 listes d’alias. Les alias ARR sont des chaînes sans langue déclarée.

Sur les 505 actives, le croisement des titres ARR avec les cibles dotées de claims TMDB et IMDb et un type compatible laisse une cible à examiner. Aucun couple donneur/cible supplémentaire n’est qualifié par un titre ARR absent des titres déjà vérifiés dans la réutilisation. La réutilisation bilingue attestée par le correctif précédent reste disponible. La couverture ARR ne justifie pas une extension des gardes. L’affichage dynamique reste ouvert. Il requiert des titres effectivement rattachés à l’identité et à leur locale pour appliquer le fallback langue souhaitée → original → `TitleClean` après redémarrage. Cette intervention n’infère aucune langue à partir d’un alias non qualifié.

Le comparatif et les réponses HTTP privées du témoin se trouvent dans `tools/parser-benchmark/local/m8-d/video-decision/`. **237 tests ciblés passent.** Aucune écriture en base active ni activation supplémentaire.

### Qualification finale du parseur

Le correctif manuel de reconnaissance contextuelle après l’année et ses 13 cas permanents sont conservés. Les deux échecs signalés, *The Lowdown* et *Fear the Walking Dead*, ne se reproduisent plus avec la projection Sxx/SxxExx qualifiée. Le premier plan utilise le titre sans millésime et garde l’année comme hypothèse. La graphie complète reste disponible pour la recherche conditionnelle.

La recompilation actuelle reproduit tous les champs parsés et reçus temporels de la référence sur **1 502 lignes M8-D** et **482 lignes de l’audit des saisons**. Les quatre variantes calendaires de *12 12 12* conservent leurs requêtes et leur refus au budget. Les rejeux sur archive conservent exactement les identités, images et requêtes des références **224 transversales, 198 récentes, 171 PC et 60 sur la copie locale**, ainsi que l’affiche de *Only for Love* (TMDB 233194). Les **81 recherches vides évitées sur 91** restent acquises.

Le filtre `TitleParser` actuel donne **909 réussites sur 909**. Le filtre combinant parsing, décision vidéo et publication donne **1 122 réussites sur 1 122**. Les empreintes et les résultats de qualification sont dans `tools/parser-benchmark/local/m8-d/parser-final/`. Cette validation réutilise les captures existantes et n’a déclenché aucun appel fournisseur.

Les **909 tests réussis**, dont les **13 cas permanents de `TitleParserSuffixSequenceTests.cs`**, constituent la référence acquise pour la suite de M8-D. Le correctif manuel de `TitleParser.Suffix.cs` fait partie de cette référence. Les travaux restants portent sur les fenêtres vidéo résiduelles et la proposition d’architecture multilingue. Les corrections lexicales, les audits RERip et les captures fournisseurs ne sont à rouvrir que si un nouveau défaut est démontré.

## Fenêtres vidéo résiduelles

Les quatre jeux de résultats figés sont la source du [CSV privé des refus](../tools/parser-benchmark/local/m8-d/finalization/residual.csv). Chaque ligne reçoit le premier obstacle observable. Un appel dont la réponse manque à l’archive prend la catégorie « archive », indépendamment du statut générique du moteur. `capture-unavailable` avec archive complète désigne une preuve interne indisponible. `proof-unavailable-or-attempt-exhausted` reste classé avec l’enrichissement tant que la trace ne permet pas de départager les deux branches. Les cohortes se recouvrent et leurs refus ne s’additionnent pas.

| Cohorte | Vidéo sans affiche | Archive | Couverture | Budget | Enrichissement | Décision | Routage ou garde | Affiche seule |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Historique, 279 vidéos sur 281 | 56 | 0 | 3 | 6 | 18 | 28 | 1 | 0 |
| Récent, 250 vidéos | 52 | 1 | 1 | 3 | 31 | 16 | 0 | 0 |
| Copie locale, 492 vidéos sur 505 actives | 436 | 402 | 0 | 3 | 18 | 11 | 2 | 0 |

Les 402 arrêts vidéo locaux sur archive représentent **209 premières clés TMDB distinctes**. Avec les neuf jeux PC sans affiche, le total local est de 445 releases sans publication. Huit de ces jeux s’arrêtent faute de capture, sept sur IGDB et un sur RAWG. Sur les **334 jeux PC** du corpus dédié, les 163 refus se répartissent en 92 réponses RAWG manquantes, 24 couvertures insuffisantes, 2 budgets, 21 preuves indisponibles, 22 exclusions décisionnelles, un 401 RAWG archivé signalant un quota épuisé et une identité retenue sans affiche. L’état présent du fournisseur ne peut pas se déduire d’un 401 archivé.

Un contrôle lexical des seules pages TMDB déjà lues trouve au moins deux IDs de film dont le titre affiché ou original concorde avec la requête et dont le millésime catalogue est celui du parsing, sur **26 des 28 collisions historiques** et **12 des 15 collisions récentes**. Ce décompte décrit les candidats visibles. Le millésime catalogue peut désigner une distribution et ne garantit pas une même année de première sortie. Il justifie de conserver les protections de collision pendant les essais de couverture.

### Causes établies et ordre d’expérimentation

| Axe | Preuve dans le rejeu | Correction générique à qualifier |
| --- | --- | --- |
| Réconciliation de couverture | Deux *Sundays* disposent de 81 identités distinctes sur les cinq pages FR. Le plan EN compte 39 identités sur 40 positions au bout de deux pages et contient déjà l’exact 2025, TMDB 1443576. *Dune* garde deux plans incomplets, dont un doublon dès la troisième page FR. | Tester un plan linguistique complet comme fenêtre pertinente seulement si l’union des candidats déjà vus ne contient aucune contradiction et qu’un titre officiel et un millésime suffisamment étayé distinguent l’identité. Préserver le refus lorsque les deux plans sont incomplets ou qu’un rival reste plausible. Potentiel directement illustré par deux releases d’une œuvre. |
| Filtre pertinent et plafond | *H* a un exact visible dès la première page, sur 500 pages annoncées. *12 12 12* a un exact 2026 dans les deux premières pages linguistiques, mais 10 pages annoncées par langue. *La Plage* associe TMDB 1907 à 2000 dans les deux langues et continue à demander une attestation de couverture. | Tester une fenêtre orientée vers le titre ou l’année avec critères de pertinence vérifiables. La présence d’un résultat exact en tête d’un préfixe reste insuffisante pour garantir la couverture des homonymes. Conserver les contre-épreuves de mêmes titres et millésimes. |
| Preuve de première diffusion | Les 12 *Alice* récentes munies d’un claim TMDB concordant publient. Les dix variantes récentes restantes ont le même titre et la même année hypothétique sans claim TMDB et voient six exacts aux premières diffusions observées différentes. *Silo* reste un vrai homonyme. | Tester une corroboration de première diffusion positive et de portée vérifiée, indépendante d’un claim, quand les rivaux ont des dates observées éloignées. Préserver les années de sortie locale, les premières diffusions contradictoires et les rivaux dont l’identité ou la date reste réellement plausible. |
| Parsing et routage | Les quatre témoins calendaires *12 12 12* transmettent le nombre entier. *The Beast* demande une clé film absente de l’archive actuelle. *Running Man* est arrêté par le filtre de forme de requête à cause d’un `@` dans son brut technique. Deux spectacles rencontrent un refus de routage, dans des cohortes distinctes. | Aucun faux parsing causal confirmé dans ces refus. Tester séparément la possibilité de limiter le filtre aux chaînes effectivement envoyées tout en conservant les protections contre les URL et les secrets. Compléter uniquement les captures nécessaires à une hypothèse déjà isolée. |
| Matérialisation | Aucune identité vidéo retenue sans affiche parmi les refus complètement rejoués. Le seul cas vu dans ces cohortes est PC. | Éviter de traiter le déficit vidéo actuel comme un problème d’image. |

Le tableau décrit des cas exposés et des contre-épreuves, sans promettre de publications. Aucune règle d’admission et aucun budget n’a changé dans cette passe. [Collecte et couverture](../src/Feedarr.Api/Services/Posters/VideoSearchCollector.cs) · [Enrichissement](../src/Feedarr.Api/Services/Matching/AdaptiveEnrichmentExecutor.cs) · [Décision exacte](../src/Feedarr.Api/Services/Matching/ExactIdentityPolicy.cs)

## Intervention ciblée sur les abstentions V3

### A — Réconciliation des fenêtres linguistiques

Les deux variantes historiques de *Sundays* reproduisent le refus `not_evaluable_duplicate_page_identity`. L’essai utilise la pagination FR complète et exige que les deux plans annoncent le même nombre de résultats et que tous les IDs déjà observés en EN soient compris dans les 81 IDs FR. Les 39 IDs EN distincts et leurs fiches observées sont conservés. Le doublon de la deuxième page EN ne bloque alors plus l’évaluation. *Dune* reste refusé au doublon, faute d’un autre plan complet. Une première page ne suffit pas à réconcilier la couverture.

La décision de *Sundays* atteint ensuite une clé absente, commune aux deux variantes. Pour qualifier l’essai, la première capture utile est **`GET /3/movie/1443576?append_to_response=alternative_titles%2Crelease_dates&language=fr-FR`**. Elle doit attester le titre, la nature de l’œuvre et la chronologie de distribution déjà suggérée par la recherche. Un rejeu décidera ensuite si une clé d’affiche est réellement nécessaire. Le changement de collecte reste expérimental et a été retiré du code de production. Aucun appel n’a été réalisé.

### B — Première diffusion d’une série sans claim RSS

Les dix variantes récentes d’*Alice* sans claim TMDB s’arrêtaient avec `rival-premiere-link-unavailable`. Les archives couvrent les six homonymes exacts et attestent les premières diffusions de 1976, 2008, 2009, 2020, 2022 et 2026. La première saison et, sur les releases épisodiques, l’épisode demandé sont vérifiés pour TMDB 300398. Le label existant identifie la série 2026 consacrée à Alice Guy à partir de la fiche du diffuseur. Les différentes releases ne constituent pas dix œuvres indépendantes.

La décision exacte peut désormais départager les homonymes sans claim si l’année hypothétique est unique, la saison 1 et l’épisode demandé sont vérifiés, et chaque rival exact non exclu a un millésime observé au-delà de la tolérance existante. Les observations contradictoires, les liens partagés, les rivaux approchants ayant un épisode vérifié et les claims présents conservent leurs protections. Un rival exact d’année inconnue, identique ou adjacente reste plausible. L’enrichissement existant s’arrête lorsque cette décision est acquise.

*Only for Love* reste associé à TMDB 233194. *Silo* reste ambigu sur les deux variantes historiques malgré des fenêtres complètes. Les quatre *Undercover* locales s’arrêtent sur la même clé absente, `GET /3/search/tv?include_adult=false&language=fr-FR&page=1&query=Undercover`. Cette clé serait le premier périmètre utile pour reproduire leur décision, sans présumer des pages requises ensuite. Aucun témoin *Amok* n’a été retrouvé dans les quatre entrées de rejeu figées. Les trois variantes de *J.E.* conservent leur refus.

### C — Collisions de films

Les 43 refus avec recherche film et statut `plausible-identity-collision` sont inventoriés dans le [CSV privé](../tools/parser-benchmark/local/m8-d/windows/collisions.csv), soit 28 historiques et 15 récents. Les 1 708 observations dédupliquées par release, titre et date portent 556 IDs TMDB distincts. Le champ « exact lexical » signale la comparaison exploratoire des titres exposés. Le décideur contrôle également la provenance officielle et la ponctuation. Le CSV distingue le millésime de catalogue des dates typées par pays et le synopsis fournisseur des indices présents dans le brut. La durée est disponible pour 30 IDs et les dates de distribution typées pour 26. Les valeurs absentes restent vides.

| Cas | IDs et obstacle restant |
| --- | --- |
| *Arrival*, *Annihilation*, *Hell or High Water* | 329865 / 472349, 300668 / 883188, 338766 / 641185. Deux titres exacts de même millésime. La qualité vidéo et la langue ne prouvent pas la durée ni la portée du fichier. |
| *CODA*, *Plane*, *Smile*, *Wish* | Respectivement 776503 / 813242 / 1016458, 646389 / 1538713, 882598 / 1051335 / 1150450 / 959205 / 959282, et 1022796 / 1136496 / 1257708 / 1260407. L’original ou le titre localisé resserre la comparaison mais laisse des exacts du même millésime. |
| *The Tourist* | 37710 concorde avec 2010. Parmi les autres exacts, 1187354 est non daté. Le catalogue ne fournit pas de contradiction temporelle pour ce rival. |
| *Cash*, *Frankenstein* | 1140056 / 1522376 pour 2023 et 1062722 / 1550678 / 1561850 pour 2025. Les variantes de titre et de distribution de la release ne suffisent pas à exclure les autres exacts. |

La comparaison lexicale retrouve au moins deux IDs du même millésime pour **38 collisions sur 43**. Dans les cinq autres, un ou plusieurs exacts restent sans date catalogue. Il s’agit de *The Witches of Eastwick* (865383), *The Tourist* (1187354), de deux variantes de *Chloe* (486540, 1242009, 454352 et 1450431) et de *Night of the Living Dead* (980179 et 1040589). Parmi les archives de portée disponibles, *CODA* oppose 111 minutes à 11 et 15, *Annihilation* 115 à 5 et *Frankenstein* 150 à 4 et 7. *Cash* oppose deux longs métrages distincts de 95 et 89 minutes. Les dates typées montrent par exemple la distribution numérique française de *Cash* 1140056 en 2023 et une diffusion ultérieure en 2026. La date de catégorie `1` signale une première dans un territoire donné. Une première mondiale reste non établie lorsque la chronologie archivée est partielle.

Le parcours d’enrichissement film compare déjà les années originales lorsqu’un écart observable ou une édition le justifie. Un ex æquo de millésime ne suffit pas à déclencher cet enrichissement. Lorsque la portée ou la durée n’est connue que du côté fournisseur, elle décrit le candidat sans établir sa concordance avec la release. Une correction réutilisable demanderait une preuve positive du côté release, telle qu’une durée réellement déclarée ou un alias officiel attesté, puis la comparaison des rivaux déjà découverts. Aucun filtre de popularité ou changement global de politique film n’a été intégré.

### D — Couverture pertinente et budget

| Témoin | Rejeu et prochaine preuve utile |
| --- | --- |
| *H* | Le plan FR annonce 500 pages et 10 000 résultats. Le titre exact visible ne qualifie pas les homonymes. La release n’a pas d’année vérifiée à transmettre. Une recherche fournisseur à égalité stricte de titre ou un identifiant externe corroboré serait discriminant, avec contre-épreuve de deux exacts sans année. |
| *12 12 12* | Les quatre témoins calendaires gardent le titre numérique complet et l’ambiguïté autour de 2026. Le plan court annonce 198 résultats et 10 pages par langue. Un essai avec `first_air_date_year=2026` mesurerait le resserrement, avec maintien de la graphie littérale et contrôle d’une série dont la saison est sortie après sa première diffusion. Une année hypothétique seule ne prouve pas l’exhaustivité de cette fenêtre. |
| *La Plage* | Les douze pages sont présentes et totalisent 109 IDs distincts. TMDB 1907 concorde dans les deux locales. Le parcours remonte `candidate-coverage-required` après projection, au-delà de la limite de 100 candidats. Un essai `primary_release_year=2000` permettrait de comparer les exacts d’une fenêtre datée avec les observations générales. Préserver les années de sortie locale et les rivaux d’année inconnue. |

Les essais de filtrage temporel restent des hypothèses de collecte. Aucun nouvel appel et aucun ajustement global de budget.

### Rejeu final à observations identiques

| Cohorte | Référence V3 → V3 corrigée | Appels logiques avant → après | Parcours avec clé absente |
| --- | ---: | ---: | ---: |
| Historique, 281 | 224 → **225** | 1 728 → 1 730 | 0 |
| Récente, 250 | 198 → **208** | 2 002 → 1 992 | 1 |
| PC, 334 | 171 → **171** | 1 576 → 1 576 | 92 |
| Copie locale, 505 | 60 → **60** | 601 → 601 | 410 |

Les onze nouvelles publications regroupent une seule œuvre, *Alice* (TMDB 300398). Les preuves de l’œuvre dans le label diffuseur existant ont été rapprochées des saisons et épisodes vérifiés de ces variantes. V2 ne les publie pas. Sur les **41 releases récentes déjà étiquetées indépendamment dans le fichier de revue**, V2 a 36 associations concordantes, trois publications discordantes et deux abstentions. V3 corrigée en a 15 concordantes, 25 abstentions et une clé manquante. Les dix variantes nouvellement publiées sont hors de ces 41 labels par release. Le gain sur *Alice* ne résorbe donc pas le déficit sur le sous-ensemble étiqueté.

Toutes les identités et empreintes d’affiche acquises sont conservées. Les 30 réutilisations locales restent sans transport ni recherche fournisseur. Les **81 recherches datées vides évitées sur 91** sont reproduites, dont 54 TMDB et 27 TVmaze. Le témoin *Only for Love* et les quatre variantes calendaires de *12 12 12* conservent leurs décisions et leurs requêtes. Les rejeux utilisent zéro transport réseau. **1 080 tests ciblés** et **3 597 tests backend** passent. [Vérification privée](../tools/parser-benchmark/local/m8-d/windows/verification.txt)

## Finalisation du matching vidéo

Le parcours film applique la sélection par incompatibilité temporelle déjà utilisée dans la projection V2 avant d’évaluer le plafond de candidats. Seuls les IDs dont toutes les observations établissent une incompatibilité sont retirés. Les années inconnues, les dates contradictoires et les homonymes compatibles restent dans la décision. Une fenêtre linguistique stable peut également couvrir un chevauchement de pagination quand les deux plans annoncent la même population et que tous les IDs observés dans la fenêtre dégradée figurent dans la fenêtre complète. Les titres et dates observés dans les deux langues restent disponibles. Les doublons dans une même page et le cas de deux fenêtres incomplètes restent bloquants.

Pour la télévision, une identité officielle exacte et unique dans une fenêtre couverte peut être admise sans millésime ni lien secondaire lorsque la release ne demande aucune portée plus précise. La politique familiale conserve ses contrôles de saison, d’épisode et de date de diffusion et réutilise la décision exacte pour l’identité du programme. Une date hypothétique concurrente ou un claim discordant reste soumis aux contrôles existants.

| Corpus | Publications avant → après | Appels logiques avant → après | Rejeux avec réponse absente |
| --- | ---: | ---: | ---: |
| Historique, 281 | 225 → 225 | 1 730 → 1 732 | 0 → 2 |
| Récent, 250 | 208 → **209** | 1 992 → 1 995 | 1 → 1 |
| PC, 334 | 171 → 171 | 1 576 → 1 576 | 92 → 92 |
| Copie locale, 505 | 60 → 60 | 601 → 601 | 410 → 410 |

La seule publication supplémentaire est *La Plage* (release 156601, TMDB 1907). V2 choisissait déjà cet ID. Le détail archivé confirme le titre français, l’original *The Beach*, l’année 2000 et IMDb tt0163978. Une seule nouvelle capture a été nécessaire, le JPEG public TMDB, conservé dans le supplément privé. Aucune identité ni empreinte publiée n’a changé. Les 30 réutilisations locales, les 81 recherches datées vides évitées, *Only for Love* (TMDB 233194) et les refus *J.E.* sont préservés.

Les deux *Sundays* atteignent le même détail TMDB 1443576 manquant. Cette réponse doit documenter les titres alternatifs et les dates de distribution avant de départager le rival de 2026. *Dune* reste refusé au doublon. *H* et les quatre variantes de *12 12 12* restent limités par la couverture ou le budget. Le test d’admission sans millésime qualifie la décision lorsque la couverture existe. La recherche d’*Undercover* manque toujours côté archive et *Amok* 1934 est absent des cohortes figées. Aucun autre gain n’est démontré sur ces témoins.

**224 tests ciblés et 3 603 tests backend réussis.** Le parseur et le writer n’ont pas été modifiés dans ce lot. [Rejeu final privé](../tools/parser-benchmark/local/m8-d/video-final/verification.txt)

## Finalisation fonctionnelle vidéo, PC et réutilisation

V3 privilégie l’identité exacte à l’année de l’œuvre qualifiée devant les homonymes datés d’un autre millésime. Les dates absentes restent plausibles et les éditions, ressorties et premières contradictoires conservent leurs contrôles. En télévision, une saison explicitement absente d’un catalogue de saisons complet pour une série terminée ou annulée peut exclure un rival. Pour un millésime hypothétique, le candidat retenu doit encore vérifier la portée et les preuves temporelles applicables. Un claim discordant reste bloquant.

La collecte réconcilie le chevauchement d’une fenêtre linguistique avec une autre fenêtre complète, indépendamment de l’ordre des locales. Les fiches observées sont conservées et les deux fenêtres incomplètes restent insuffisantes. Lorsqu’une recherche TV complète dépasse le plafond, une identité officiellement exacte permet d’écarter du pool les résultats textuellement incompatibles avant l’enrichissement, en conservant les exacts d’année inconnue. Les budgets configurés restent inchangés.

IGDB peut s’arrêter à une identité exacte de portée PC lorsqu’un rival observé est incompatible avec la plateforme ou la nature demandée. Un alias seul conserve l’élargissement pour protéger le cas *Halloween*. Le remaster explicitement demandé peut utiliser la recherche native par slug qualifié. Un mod ou une mise à jour cataloguée ne peut pas se substituer à un jeu autonome ou à un remaster. Une édition commerciale couverte peut reprendre la graphie de son parent vérifié pour la comparaison. Elle conserve son propre identifiant et son périmètre.

La réutilisation étend la recherche de donneurs aux variantes datées dont la métadonnée de sortie corrobore le titre et la portée de la release. Elle utilise aussi les correspondances ARR typées et non ambiguës, y compris les titres originaux et alias déjà présents. Un alias ARR reste sans langue déclarée. Les millésimes incompatibles, les éditions distinctes, les protections manuelles et la vérification des reçus et des affiches restent en vigueur. Le parseur, l’affichage multilingue et le writer restent inchangés.

| Corpus | Publications avant → après | Appels logiques avant → après | Parcours avec capture manquante |
| --- | ---: | ---: | ---: |
| Historique, 281 | 225 → **227** | 1 732 → 1 723 | 2 → 1 |
| Récent, 250 | 209 → **209** | 1 995 → 1 996 | 1 → 2 |
| PC, 334 | 171 → **182** | 1 576 → 1 540 | 92 → 102 |
| Copie locale, 505 | 60 → **63** | 601 → 615 | 410 → 407 |

Toutes les identités et images acquises sont préservées. Les réutilisations locales sans appel passent de 30 à 38 et les 81 recherches datées vides évitées sur 91 sont reproduites. *Only for Love*, *Alice*, *La Plage* et les refus *J.E.* sont préservés. Le trajet historique de *Dune* atteint une page anglaise absente de l’archive et s’abstient toujours.

*Undercover* TMDB 86942 apporte trois publications sur la copie figée et publie sur chacun des témoins ciblés S01, S02 et S03. Le diagnostic historique d’*Amok* correspondait au plafond de candidats. Le nouvel essai ciblé utilise la fenêtre film 1934 déjà prévue par le moteur et publie TMDB 170608. Les deux *Sundays* rejoignent V2 sur TMDB 1443576. Les onze gains PC couvrent *Until Dawn*, *Dead Space Remake*, *God of War*, *Alan Wake Remastered*, *Dark Souls Remastered*, deux variantes de *Clair Obscur Deluxe*, *Red Dead Redemption II Ultimate* et *Star Wars Galactic Racer Deluxe*. Quatre de ces releases PC retrouvent un ID déjà publié par V2. Les preuves éditeur et les labels des éditions vérifiées sont ceux des audits M8-D et M8-C2.

Les 23 variantes ciblées de *Jane Austen*, *Dexter Resurrection* et *Fear the Walking Dead* réutilisent leurs affiches sans appel sur la copie récente dans les deux versions. Ce sondage démontre la préservation du comportement, sans attribuer ces 23 cas au nouveau chemin. Le gain de huit réutilisations est mesuré sur la cohorte figée. La copie récente ne contient qu’une release *His Dark Materials / À la Croisée des Mondes*, déjà illustrée. Aucun rapprochement supplémentaire n’y est mesurable.

*H* et les quatre variantes calendaires de *12 12 12* restent au budget. *Silo* reste ambigu et les quatre *Titans* ciblés sur la copie figée manquent d’une réponse archivée. *God of War Ragnarök Deluxe* conserve un parcours IGDB vide puis un refus RAWG sur quota. Au total, 53 réponses ciblées ont été archivées, dont un 401 RAWG. Les rejeux comparatifs restent hors ligne.

**Validation.** 198 tests ciblés et une suite backend de 3 607 tests ont réussi. Cette suite précède la dernière restauration de la garde IGDB du titre principal, déclenchée par le contre-exemple *Halloween*. Après cette restauration, 921 tests ciblés, dont les 909 du parseur, et 45 parcours PC affectés ont été rejoués. *Halloween* s’abstient et les onze gains PC sont conservés. [Artefacts privés](../.tmp/tests/m8-d-functional/verification.txt)

## Priorité du titre officiel et de la fenêtre temporelle

Les trois refus automatiques ont été reproduits avec le titre brut, la catégorie et le payload RSS des releases locales. Le nouveau parcours a ensuite écrit les trois reçus et affiches sur une copie SQLite et un stockage temporaires.

| Release | Cause du refus avant correction | Résultat et appels logiques avant → après |
| --- | --- | --- |
| 172605, *Primate* | Collision avec un homonyme non daté, TMDB 1730561. TMDB 114409 est daté de 1974 et hors fenêtre. Le claim 1315303 renforce un titre officiel de 2026 déjà concordant. | **TMDB 1315303**, 2026, affiche publiée. 4 → 7, matérialisation comprise. |
| 173104, *The Incredible Hulk* | La recherche secondaire de réseau pour « The Incredible » arrivait avant la décision et épuisait le budget de preuves. La première fenêtre complète expose les titres exacts de 1977, 1982 et 1996. | **TMDB 648**, 1977, affiche publiée. 8 → 5. |
| 173506, *Mensonges* | TMDB 64767 et TVmaze 57738 partageaient TVDB 279757 mais décrivaient des œuvres datées respectivement de 2014 et 2018 avec des IMDb différents. | **TMDB 64767**, saison 1 vérifiée, affiche publiée. 9 → 11, matérialisation comprise. Le lien TVDB contesté est écarté et les deux œuvres restent distinctes. |

La réutilisation garde la priorité. La décision exacte distingue la concordance du millésime de l’œuvre de la fenêtre secondaire à ±1 an. La famille film accepte la preuve temporelle de cette seconde fenêtre lorsque la décision exacte l’a qualifiée. Une année confirmée garde sa tolérance stricte. La présence de plusieurs identités encore plausibles dans la fenêtre secondaire bloque l’admission. L’année d’origine documentée, la portée, les collisions du même millésime et les contradictions fortes continuent de s’appliquer.

Pour une intégrale TV datée sans saison, épisode ou date de diffusion à vérifier, un titre officiel exact dans une première fenêtre complète peut suffire si une seule identité est compatible avec le millésime. La graphie de réseau reste une recherche conditionnelle. Les titres officiels originaux et localisés sont évalués à partir des mêmes observations rattachées à l’ID fournisseur. Le cas *Proxies* illustre cette égalité dans le rejeu, avec le titre anglais, le titre original *En nombre de otro* et le français *Au nom d’un autre*. Le parseur, les protections manuelles et le writer restent inchangés.

**Validation ciblée.** 191 tests passent, dont les contre-épreuves de priorité du millésime, tolérance unique ou multiple, titre officiel localisé, collision de même année et contradiction de fiches pour un même ID. Le journal privé contient 29 captures ciblées, dont trois affiches. Les corpus figés sont rejoués hors ligne.

| Corpus | Publications avant → après | Appels logiques avant → après | Parcours avec capture manquante |
| --- | ---: | ---: | ---: |
| Historique, 281 | 227 → **229** | 1 723 → 1 728 | 1 → 2 |
| Récent, 250 | 209 → **211** | 1 996 → 2 005 | 2 → 3 |
| PC, 334 | 182 → **182** | 1 540 → 1 540 | 102 → 102 |
| Copie locale, 505 | 63 → **65** | 615 → 622 | 407 → 408 |

Toutes les identités et empreintes d’affiche acquises, les 38 réutilisations locales sans appel et les 81 recherches datées vides évitées sur 91 sont conservées. *Only for Love* publie toujours sous TMDB 233194. *Halloween* et les trois *J.E.* restent refusés. Les trois nouveaux témoins sont mesurés séparément des cohortes figées.

Sur les 43 collisions de films déjà inventoriées, trois parcours publient désormais, *The Tourist* et deux variantes de *Chloe*. Deux autres atteignent une affiche absente de l’archive, *The Witches of Eastwick* et *Night of the Living Dead*. Les 38 autres conservent leur collision. Hors de cet inventaire, le chemin ±1 an publie *Deux sur la balançoire* (TMDB 76344) et *Proxies* (TMDB 1623160). Les cohortes se recouvrent, notamment pour *Chloe*. L’interruption SQLite par manque d’espace a été récupérée en reprenant uniquement les IDs encore sans résultat. [Rejeu final privé](../.tmp/tests/m8-d-video-priority/verification.txt)

## Admission vidéo positive commune

Pour les cinq catégories vidéo, `ExactIdentityPolicy` évalue le titre officiel, le millésime et la portée avant la comparaison approfondie des homonymes. Le millésime exact est prioritaire. La fenêtre ±1 an s’ouvre en l’absence de candidat exact dans le millésime. Une traduction officielle vaut au même titre que l’original. La décision utilise l’identité fournisseur dédupliquée et les observations de chaque locale. Un rival non daté reste pertinent s’il possède une preuve positive de portée ou d’identité. Il peut être écarté lorsque la portée du candidat daté est vérifiée ou que son titre exact concorde dans deux locales fournisseur. Un claim RSS concordant reste un autre indice disponible. Les liens partagés, les claims discordants et les collisions de candidats compatibles du même millésime restent contrôlés.

L’admission directe conserve les vérifications de couverture, de type et de routage. Elle utilise les preuves déjà examinées par la décision exacte et évite de refaire une comparaison de score entre identités. L’enrichissement avancé conserve le chemin existant lorsque la preuve directe manque. En télévision, une recherche complète dépassant le plafond d’enrichissement peut consacrer les appels de portée aux identités exactes proches du millésime, tout en conservant les observations initiales pour la décision. Le correctif Alice conserve la lecture temporelle alternative lorsqu’elle est unique et corroborée par la saison et l’épisode.

Sur les 43 collisions de films précédemment inventoriées, le cas d’un long métrage avec distribution physique documentée face à des courts métrages a été qualifié sans utiliser la popularité. Le brut doit annoncer un support physique et le catalogue doit fournir deux indices concordants de portée et de distribution. La langue originale et les synopsis servent à déterminer si cette comparaison mérite d’être tentée. Un long métrage concurrent, une durée inconnue ou une distribution physique corroborée du rival garde la collision. Les alias et chronologies officielles suivent la politique existante. *CODA* et *Frankenstein* publient sur cette base. Les neuf nouvelles captures sont limitées à leurs détails, crédits et affiches, ainsi qu’à trois images déjà sélectionnées lors de la passe précédente. Trois autres collisions atteignent une clé de preuve absente de l’archive, sans acquisition supplémentaire.

### Validation par catégorie

Les lignes représentent les entrées des cohortes, dont certaines se recouvrent. « Exact éligible » compte les décisions de l’étage direct exact daté et typé. Le sondage séparé des pages archivées identifie les correspondances lexicales ponctuelles dont la décision appartient à un autre étage ou dont la portée reste à établir. Quatre correspondances apparemment uniques ont été publiées par cet autre chemin. Une réponse manquante ou un arrêt de routage ne permet pas de déduire une identité éligible.

| Catégorie | Lignes | Exact éligible | Exact publié | Releases sans publication | Causes principales |
| --- | ---: | ---: | ---: | ---: | --- |
| Film | 547 | 297 | 297 | 223 | 163 réponses HTTP absentes, 41 collisions, 6 arrêts au budget, 13 autres refus ou preuves insuffisantes |
| Serie | 421 | 71 | 71 | 264 | 223 réponses HTTP absentes, 6 arrêts au budget, 35 preuves ou désambiguïsations insuffisantes |
| Animation | 14 | 7 | 7 | 7 | 5 réponses HTTP absentes et 2 preuves de décision indisponibles |
| Emission | 29 | 3 | 3 | 10 | 5 réponses HTTP absentes et 5 preuves de décision insuffisantes |
| Spectacle | 10 | 0 | 0 | 10 | 8 réponses HTTP absentes et 2 arrêts de routage ou de protection |

Les **378 admissions exactes établies publient**. Pour *Spectacle*, le corpus réel ne présente aucune admission exacte observable. La publication sur cette route est couverte par les fixtures existantes. Le CSV privé donne pour chaque refus le motif précis, l’éventuelle clé manquante et les IDs correspondant au titre et au millésime sur les pages rejouées. [CSV des refus](../.tmp/tests/m8-d-positive/residual.csv)

| Corpus | Publications avant → après | Appels logiques avant → après |
| --- | ---: | ---: |
| Historique | 229 → **232** | 1 728 → 1 746 |
| Récent | 211 → **213** | 2 005 → 2 005 |
| PC | 182 → **182** | 1 540 → 1 540 |
| Copie locale | 65 → **67** | 622 → 622 |

L’ensemble des identités et images acquises est préservé. Les 38 réutilisations locales restent sans appel et les 81 recherches datées vides évitées sur 91 restent acquises. *Primate*, *The Incredible Hulk* et *Mensonges* republient sur les mêmes IDs dans leurs essais isolés. *Halloween* et *J.E.* restent refusés. **210 tests ciblés** passent. Les quatre cohortes ont été rejouées une fois, puis les 14 lignes concernées par la lecture temporelle alternative ou les nouvelles captures ont été vérifiées de nouveau. [Rejeu final privé](../.tmp/tests/m8-d-positive/verification.txt)

## Validation sur la bibliothèque locale récente

Le Retro Fetch réel signalé après redémarrage avait ramené les absences de 330 à 323. La validation précédente mesurait la matérialisation des décisions déjà prises. Cette passe fixe indépendamment le résultat attendu à partir des réponses TMDB par titre, type et millésime, puis des fiches de saison lorsque la release comporte une portée. Le corpus comprend les 312 releases vidéo sans affiche sur source active de la copie SQLite. Les 11 jeux restent hors intervention. Les 157 groupes de titre, millésime et type mutualisent les observations.

La cause dominante était l’arrêt sur la pagination générale, alors que le filtre TMDB de première diffusion fournit une fenêtre courte sur la même œuvre. V3 utilise désormais cette fenêtre dans le collecteur existant lorsque la collecte générale ne suffit pas. Pour une série datée, une fiche de programme avec saison confirmée et numéro d’épisode compatible avec le compte officiel permet de publier l’identité parente. Le parcours garde la preuve épisodique détaillée pour les cas où elle peut changer la décision. Les contradictions de titre, type ou identifiant et les ambiguïtés calendaires restent bloquantes. La décision et le jeton de publication restent issus de l’autorité V3 existante. Pour les films, le millésime primaire déjà qualifié par le générateur est repris lorsque le relevé temporel est vide. Une édition technique explicitement indiquée ne bloque plus à elle seule une identité exacte de l’œuvre.

| Catégorie | Sans affiche au départ | Exactes vérifiées indépendamment | Exactes publiées sous l’ID attendu | Publications totales |
| --- | ---: | ---: | ---: | ---: |
| Film | 98 | 12 | 12 | 12 |
| Serie | 169 | 102 | 102 | 107 |
| Animation | 19 | 1 | 1 | 1 |
| Emission | 11 | 0 | 0 | 0 |
| Spectacle | 15 | 0 | 0 | 0 |
| **Vidéo** | **312** | **115** | **115** | **120** |

La copie isolée passe de **323 à 203 absences**, toutes catégories confondues. Parmi les 115 identités vérifiées, 27 releases n’ont aucun identifiant RSS. Quarante-six nouvelles publications utilisent la réutilisation locale sans lecture fournisseur. Les cinq autres publications concernent *Friends* et *Devils*, hors du dénominateur indépendant. Le rejeu détecte 157 parcours avec une réponse absente de l’archive. Parmi les 197 lignes en dehors du dénominateur, 98 manquent de requête datée, 67 n’exposent pas de titre officiel exact au millésime, 28 présentent des homonymes, trois ont une portée à établir et une conserve une fenêtre ouverte. L’objectif de zéro refus injustifié est vérifié sur les 115 identités établies. La cohorte ne permet pas de le mesurer sur une identité réelle exacte d’*Emission* ou de *Spectacle*.

Les 362 nouvelles captures sont dédupliquées, dont 21 affiches. Les 21 témoins de non-régression préservent notamment *Alice*, *Primate*, *Hulk*, *Mensonges*, *La Plage* et les refus *J.E.* et *Halloween*. Les 2 454 releases déjà publiées ou avec titre manuel contrôlées gardent leurs références et leurs reçus. Les contrôles SQLite d’intégrité et de clés étrangères passent. Les artefacts sont privés. [Comparatif par release](../.tmp/tests/m8-d-library/comparison.csv) · [Vérification](../.tmp/tests/m8-d-library/verification.txt)

## Proposition — Titres associés à l’identité canonique

### Existant

Les résultats TMDB portent déjà le titre de réponse, l’original, la langue originale et la locale de requête. Le matching les représente dans `OfficialProviderTitle` avec propriétaire, rôle et provenance. Les titres alternatifs ARR sont des chaînes non localisées. SQLite conserve un seul `ext_title` par release et entité avec les champs de métadonnées associés. Cette valeur n’encode ni la langue, ni le rôle, ni la provenance de chaque traduction. L’API et l’interface utilisent largement `TitleClean` pour présenter la release et initialiser les recherches. Le frontend connaît déjà le changement de `uiLanguage`. [Adaptateur TMDB](../src/Feedarr.Api/Services/Matching/TmdbShadowCandidateAdapter.cs) · [Métadonnées persistées](../src/Feedarr.Api/Data/Repositories/ReleaseRepository.cs) · [Titres ARR](../src/Feedarr.Api/Data/Repositories/ArrLibraryRepository.cs) · [Langue de l’interface](../src/Feedarr.Web/feedarr-web/src/app/locale.js)

### Architecture recommandée

1. **Stockage SQLite.** Une table dédiée aux titres du catalogue, indexée par `(provider, media_type, provider_id)`. Une ligne associe ce propriétaire à un texte, un rôle `original`, `localized` ou `alias`, une locale optionnelle, une provenance et une date d’observation. Dédupliquer les observations compatibles et sélectionner une seule valeur d’affichage par rôle et locale avec une priorité déterministe. Une réponse partielle conserve les valeurs connues. Une correction documentée de la source remplace uniquement la variante concernée. La clé typée reste stable quand une release change d’entité ou que plusieurs entités partagent une identité. Un JSON sur les entités dupliquerait les titres et créerait des divergences au détachement, à la fusion et à la réutilisation. La migration proposée est additive et le lecteur garde le comportement actuel lorsqu’aucune variante est présente.
2. **Alimentation.** Réutiliser les observations déjà obtenues pour l’identité acceptée, dans la transaction de publication existante. Distinguer une traduction explicitement étiquetée d’un titre renvoyé pour une locale demandée, car le fournisseur peut retourner un fallback. Un original explicitement fourni peut être persisté avec sa langue d’origine si elle est connue. Les alias ARR restent sans langue. Une importation historique éventuelle utilise une identité typée déjà attestée et des champs dont la provenance est connue, sans réinterpréter le `ext_title` hérité comme traduction ni modifier le reçu d’identification. Aucun travail fournisseur programmé par cette fonctionnalité.
3. **API et cache.** Ajouter à la lecture des releases une projection facultative contenant l’original et les traductions qualifiées. Conserver `TitleRaw`, `TitleClean`, les identifiants et les valeurs manuelles. Pour les listes et le top, résoudre une fois les variantes de toutes les identités typées de la page, avec une lecture indexée par lot et sans multiplier les lignes de résultat. Cacher le profil de titres, indépendant de la locale d’affichage. Invalider les entrées concernées uniquement après publication ou correction du profil. Le cache de recherche et les clés d’affiche gardent leurs propres contrats. Le rollback V2 lit ses champs habituels.
4. **Frontend.** Centraliser la résolution du libellé et écouter l’événement de langue déjà disponible. Un titre corrigé manuellement prime sur la cascade. Autrement, choisir la traduction de la langue souhaitée, puis l’original, puis `TitleClean`. Une correspondance par langue de base n’est autorisée que si la provenance est explicite et qu’une variante régionale ambiguë n’est pas choisie arbitrairement. Le changement de langue recalcule le libellé avec le profil déjà chargé. Les filtres, recherches manuelles, saisies, identifiants et URLs d’affiche restent basés sur leurs propres données.
5. **Application à la réutilisation.** Une lecture ultérieure peut fournir les titres du propriétaire déjà candidat comme preuves de titre. Elle doit conserver les gardes de type, de portée, de claim et de fichier, ainsi que l’interdiction de fusionner des identités sur un alias partagé. Qualifier les mêmes releases qu’en M8-D et mesurer le rendement avant d’activer ce chemin. Le sondage actuel des titres ARR n’a trouvé aucun donneur supplémentaire qualifié.

Préparer un essai SQLite et API sur copie, puis tester le changement FR/EN à chaud, la persistance après redémarrage, un alias non étiqueté, les namespaces TMDB film/série distincts, un rebind, une correction manuelle, l’absence d’original et les variantes contradictoires. Les tests devront vérifier qu’un changement de locale déclenche zéro requête de matching ou d’image. L’architecture est validée sur le principe. Son implémentation en SQLite, dans l’API et dans le frontend est reportée.

## Vérifications backend

La première suite complète a détecté trois écarts. Le raccordement du moteur avait supprimé l’événement `posters.release.missing` sur les recherches individuelles. Le réglage `logSingle` atteint de nouveau le chemin commun et l’événement historique est rétabli. Deux tests de génération de requêtes attendaient encore la graphie datée en tête malgré le suffixe corroboré. Les assertions vérifient désormais les deux graphies et leurs niveaux de preuve, avec une contre-épreuve où le suffixe insuffisant laisse le titre littéral en premier. Ces corrections ne modifient aucune décision de matching ni la publication.

Après correction, **1 156 tests ciblés** et **3 591 tests de la suite backend complète** passent. Les artefacts de rejeu figés conservent **224 transversales, 198 récentes, 171 PC et 60 sur la copie locale**. Les corrections de journalisation et de test conservent le comportement des décisions et des budgets.

## Verdict

**NO-GO pour retirer V2 ou élargir le déploiement en l’état.** V3 reste le candidat à conserver comme autorité décisionnelle. Il préserve les images et les identités de M8-C6, publie davantage de jeux sur le périmètre observé et bloque une erreur RSS démontrée. Les 155 tests ciblés d’intégrité, de protections manuelles, de concurrence, de réutilisation et de quotas passent. Le bénéfice CPU local n’annule pas les **35 abstentions récentes à identité corroborée** ni la différence de réutilisation constatée sur la copie locale.

La correction prioritaire de réutilisation et d’écriture à la release a franchi le rejeu hors ligne. La couverture pertinente PC et la gestion des rivaux TV ont été qualifiées sur plusieurs témoins. Les limites concernant H, 12 12 12, Titans, Silo et les secours RAWG demeurent documentées. Rejouer les quatre cohortes et vérifier l’absence de propagation aux voisines, le maintien du refus de *J.E.* avec le claim erroné, et les contre-épreuves d’homonymes. Mesurer les gains sur les labels et les images, sans objectif de couverture artificielle. Retenir la politique V3 si ce rejeu réduit le déficit récent et local tout en conservant les bénéfices PC et les protections du writer.

Les artefacts privés de l’audit sont sous `tools/parser-benchmark/local/m8-d/`. Ils comprennent les empreintes des sources et corpus, la copie SQLite, le journal HTTP complet, l’inventaire, les JSONL, les résultats par release, les divergences et les témoins prioritaires. La phase initiale d’audit n’a modifié aucun code de production. La correction suivante a été intégrée sans changement de moteur local, sans écriture en base active et sans rematching global.

## Reprise après clôture du parseur P5

P5 reste la référence du parseur. Le sondage M8-D réutilise les réponses archivées et lit la bibliothèque locale en lecture seule. Des 192 refus du dernier comparatif, 153 releases sont encore présentes et 16 ont désormais une référence d’affiche. Les 137 restantes comprennent notamment 61 décisions sans enrichissement discriminant pris en charge, 29 arrêts de preuve ou captures indisponibles et 14 collisions au collecteur. Le relevé par release sépare le dernier diagnostic local du verdict indépendant de l’archive. Aucune identité historiquement associée n’a été comptée comme une validation indépendante. [État local des refus archivés](../.tmp/tests/m8-d-p5/refus-etat-local.csv)

| Témoin | Preuve et requête | Résultat du rejeu |
| --- | --- | --- |
| Silo 2023 | Hypothèse d’année d’œuvre. La proposition porte 2023, les deux recherches TMDB sont sans paramètre d’année. | Publication TMDB 125988 confirmée en isolation, avant et après. Deux lectures de décision et deux lectures de métadonnées ou d’image. |
| The Walking Dead 2010 | L’année après l’épisode porte une lecture diffusion et une lecture œuvre concurrente. Le titre seul part en recherche. | Réponse TMDB initiale absente. La lecture concurrente est conservée dans les diagnostics sans déclencher une vérification de première diffusion. |
| Échappées belles 2006 | 2006 reste une hypothèse d’œuvre. Le 12 décembre 2026 qualifie l’épisode. La requête reste sans année. | Réponse TMDB initiale absente. |
| L’amour est dans le pré 2005 | 2005 reste une hypothèse d’œuvre. La date de décembre 2026 qualifie l’épisode. La requête reste sans année. | Réponse TMDB initiale absente. |
| The Ministry of Time | Le Ministère du Temps reste un segment alternatif. La requête principale conserve The Ministry of Time. | Réponse TMDB initiale absente. L’instance possède déjà une référence d’affiche pour cette release. |

Sur un pool TV couvert, les tests démontrent qu’une année d’œuvre absente de la requête peut départager deux homonymes lorsque leurs premières diffusions sont vérifiées par des liens indépendants. Une hypothèse seule ne suffit pas à écarter un rival et une incompatibilité avec cette hypothèse ne fait pas échouer un candidat unique admissible dans la contre-épreuve. Le segment alternatif privilégie un candidat **déjà observé** dans le repli existant de deux lectures de détails, sans lancer de recherche supplémentaire. Si le catalogue confirme aussi le titre principal et la portée, l’alternative officielle compte comme preuve positive. Son absence chez un rival TV ne vaut pas exclusion. Les mêmes clés ont été lues avant et après sur les cinq parcours. Aucun transport réel n’a été effectué. **117 tests ciblés** passent. [Rejeu comparatif](../.tmp/tests/m8-d-p5/replay-comparatif.csv) · [Preuves temporelles](../.tmp/tests/m8-d-p5/parser-results.json) · [Tests](../.tmp/tests/m8-d-p5/tests.log)
