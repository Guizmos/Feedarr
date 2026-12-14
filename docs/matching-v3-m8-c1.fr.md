# Feedarr — M8-C1, recherche film ciblée sur l’année

## Verdict

**Chemin film progressif intégré à V3 isolée.** Le rejeu des 13 témoins publie six identités correctes, dont TÁR, Luck et Phantom, et conserve sept abstentions. Il consomme 52 opérations logiques de décision, contre 104 pour le premier prototype et 79 pour M6-C sur le corpus archivé. Le writer M6 a écrit les six posters sur SQLite et stockage temporaires. V2 reste le chemin actif par défaut.

## Comparaison des copies locales

Base `dev` à `f1e3901139aafd724f3fb48091d8438df9f2b6b7`. Les données repartent du [rapport M8-A](matching-v3-m8-a.fr.md). La nouvelle copie vient d’une sauvegarde SQLite en lecture seule avec WAL consolidé. `quick_check=ok`. La comparaison utilise l’ID, la source et le GUID. En dehors de la présence du fichier local, aucune lecture de données du serveur n’est utilisée pendant les rejeux.

| Copie | Releases totales | Actives | Actives sans référence poster |
|---|---:|---:|---:|
| M8-A | 5 376 | 3 954 | 58 |
| Après interventions | 5 419 | 3 997 | 23 |

Le chiffre de 56 signalé par l’utilisateur correspond à un autre relevé intermédiaire. Les deux états figés donnent **58 → 23**. Parmi les 58 anciennes manquantes, **28 ont une association manuelle nouvelle ou révisée et un fichier présent, 7 ont disparu, 23 sont encore sans poster**. Les sept disparitions sont exclues des corrections. Le snapshot ne permet pas d’attribuer individuellement ces disparitions à la rétention. Les 28 corrections couvrent 14 films, 6 jeux, 5 séries, 1 émission, 1 animation et 1 spectacle. Le fichier CSV conserve l’identité, la révision, le titre avant/après, la catégorie et le statut pour chaque release.

| Release renommée et associée | Titre avant → après | Identité sélectionnée |
|---|---|---|
| 78105 | La Fureur 2026 20261205 → La Fureur | TMDB 31886 |
| 117125 | [Jackie Chan] Armour Of God 2 : Opération Condor (Fei Ying Gai Wak) → Armour Of God 2 : Opération Condor | TMDB 10974 |
| 117935 | Christmas Across America 2 2026 Edition Collector FRENCH TRAD Simultanee → Christmas Across America 2 | IGDB 383278 |
| 117936 | Ellie s Farm 6 - Call of the Elements 2026 Edition Collector FRENCH TRAD Simultanee → Ellie s Farm 6 - Call of the Elements | IGDB 356102 |
| 118421 | Anna 2021 → Anna | TMDB 123925 |
| 122906 | Cyberpunk 2077 [Ultimate Edition] (64-bit) → Cyberpunk 2077 | IGDB 1877 |
| 122953 | Le Monde de Narnia - 1 à 3 → Le Monde de Narnia | TMDB 411 |
| 127511 | Jurassic World Saga 2015 → Jurassic World | TMDB 135397 |

TÁR, Men, Luck, les deux Smile, Retribution 127216 et 65 128531 reçoivent des choix manuels sans changement de leur titre nettoyé. Retribution 127261, les deux Plane, deux anciennes releases de 65 et Wish 127277 font partie des disparitions, tout comme une release Formula 1. L’autre Wish 40804, déjà illustrée avant M8-C1, ne compte pas comme correction. Phantom 134205 est nouvellement présent et déjà associé manuellement. Il est donc étudié séparément du différentiel des 58. Les choix manuels servent d’observations distinctes. Les titres de collection renommés vers un film, notamment Narnia et Jurassic World, ne constituent pas une preuve de bonne identification de tous les éléments du pack.

## Premier prototype et mesures de référence

Le runner privé reprend la composition et le transport validé M8-A. Les trois parcours partent du même brut, du même parseur et d’un contexte film sans données d’association manuelle injectées. Il exécute la collecte, la projection, les alias et la priorité d’année originale pour V2, puis `MovieEvidenceCollector` et l’adjudication adaptative pour reproduire le chemin de décision V3 M6-C. Les scénarios réels restent au niveau de la décision et du téléchargement de l’image, sans publier d’identité. Les protections transactionnelles sont exercées séparément par les tests M6. La comparaison de décision est celle de cette branche film avec contexte vide de verrou, et pas celle des parcours de réutilisation ou de réparation d’une release déjà associée.

Le prototype démarre par le titre nettoyé, l’année de l’œuvre qualifiée et le type film, sur une interprétation sans édition ni requêtes concurrentes. Il réutilise `VideoSearchCollector.CollectYearsAsync` pour parcourir la fenêtre **année exacte, FR et EN**. Il garde les validations de pagination et de doublons, compare titre localisé et original avec `NormalizeTitleStrict`, puis déduplique par ID TMDB. La normalisation neutralise casse, accents et séparateurs reconnus tout en préservant les chiffres, notamment dans 65. Une observation incohérente sur le type ou l’année bloque la sélection. Une fenêtre incomplète n’atteste aucune unicité. Une seule identité dans une fenêtre fermée permet une sélection expérimentale sans historique ni lecture d’alias. Une collision ou une absence de résultat exact délègue à M6-C avec les pages déjà obtenues et un plafond de 12 unités uniques dans le prototype. Ce repli réutilise le plan complet existant. L’ordre d’un futur élargissement plus sélectif reste à qualifier.

Les appels se font en série avec une seconde entre transports, sans RAWG et sans relance automatique de la collecte. Le lot prioritaire a effectué **100 transports** et atteint son plafond. Le lot disjoint de deux films restants en a fait **14 sur 20 autorisés**. Au total, 110 transports API TMDB et 4 images, tous HTTP 200. Pour TÁR, quatre pages M8-A sont réutilisées au lieu d’être redemandées. Les comparaisons partagent le cache de pages et de réponses. Par conséquent, les transports réellement déclenchés et le temps mural d’une variante dépendent de son ordre d’exécution. Le CSV distingue lectures logiques, nouveaux transports, décompte des pages par plan, temps mural avec cache partagé, temps cumulé des nouveaux transports hors temporisation et vérification d’image hors décision. Les temps ne constituent pas un benchmark comparatif à froid. Lorsque l’enrichissement bénéficie du cache d’une variante précédente, son coût à froid est non mesuré.

| Film, ID attendu | V2, lectures | V3 M6-C, lectures | Chemin ciblé, lectures | Poster |
|---|---|---|---|---|
| TÁR, 817758 | Budget, 4 | Budget, 2 | **817758**, 10 | 44 049 octets décodés |
| Men, 780609 | Budget, 1 | Budget, 1 | Budget, 2 lectures dont 1 réutilisée | Fichier local après choix manuel |
| Luck, 585511 | Projection, 14 | Budget, 5 | **585511**, 6 | 65 785 octets décodés |
| Smile, 882598 | Ambiguïté, 12 | Collision, 12 | Collision, 16 lectures dont des pages réutilisées, 12 nouveaux transports | Fichier local après choix manuel |
| Retribution, 762430 | Ambiguïté, 6 | Collision, 11 | Collision, 13 lectures dont 2 réutilisées | Fichier local sur 127216 |
| Plane, 646389 | Budget, 5 | Budget, 3 | Deux exacts, puis budget, 11 lectures dont 2 réutilisées | Non testé |
| 65, 700391 | Ambiguïté, 6 | Collision, 8 | Collision, 10 lectures dont 2 réutilisées | Fichier local sur 128531 |
| Wish, 1022796 | Budget, 6 | Budget, 4 | Quatre exacts, puis budget, 10 lectures dont 2 réutilisées | Autre release déjà illustrée |
| Drop, 1249213 | Pagination incohérente, 7 | Pagination incohérente, 7 | Pagination incohérente, 10 lectures dont 3 réutilisées | Non testé |
| Phantom, 152259 | Ambiguïté, 6 | Collision, 8 | Collision, 10 lectures dont 2 réutilisées | Fichier local après choix manuel |
| Inception, 27205 | **27205**, 6 | **27205**, 6 | **27205**, 2 | Fichier local décodé. Téléchargement non évalué au plafond du premier lot. |
| Pulp Fiction, 680 | **680**, 6 | **680**, 6 | **680**, 2 | 129 031 octets décodés |
| The Godfather, 238 | **238**, 6 | **238**, 6 | **238**, 2 | 64 231 octets décodés |

Les identités attendues dans le tableau utilisent les œuvres et les IDs de référence disponibles. La sélection manuelle seule ne valide pas les cas encore refusés. Les deux gains ont une concordance indépendante sur titre original et millésime. Les fichiers téléchargés sont obtenus via le lien de la fiche sélectionnée, puis décodés avec `PosterImageWriter.Validate`. Une image décodée ici n’équivaut pas à une publication dans SQLite ni à une réponse de la route HTTP du service. [TÁR, Biennale de Venise](https://www.labiennale.org/en/cinema/2022/venezia-79-competition/t%C3%A1r) · [Luck, Apple](https://www.apple.com/fr/tv-pr/originals/luck/) · [Plane, Lionsgate](https://www.lionsgate.com/movies) · [Wish, Disney](https://movies.disney.com/wish)

Les releases apparentées ont des projections de requête identiques dans M8-A pour Smile, Plane, Retribution et 65. Le CSV par release référence leur témoin commun, sans compter une exécution indépendante pour chacune. Les temps muraux de décision enregistrés sur le chemin direct sont 7,88 s pour TÁR, 6,00 s pour Luck, et 1,19 à 2,00 s pour les trois contrôles. Ces durées incluent la temporisation. Pour TÁR, 8 des 10 lectures de recherche nécessitaient un nouveau transport. L’image a nécessité 3 transports supplémentaires, incluant la lecture matérialisée de la fiche, et Luck a nécessité un seul GET image supplémentaire. Sur les contrôles à résultat équivalent, la baisse mesurée porte sur **12 pages de recherche évitées sur 18**, sans conclure sur l’accélération globale du service.

## Phantom et contre-épreuves

`Phantom (2013) MULTi BRrip 1080p x264 AC3-JiHeff (À la poursuite du Phantom).FRENCH` donne `Phantom`, année de l’œuvre 2013, une requête. Dans les deux fenêtres complètes, **TMDB 152259 et 264512** répondent exactement au titre et à l’année. Le premier refus reproduit V2 est `close-competing-identities`. V3 et le prototype se terminent en `plausible-identity-collision`. Les deux appels supplémentaires du chemin V3 dans le banc ne résolvent pas le conflit. Le diagnostic historique précis n’est plus disponible dans la ligne actuelle et aucun événement correspondant n’a été retrouvé dans la copie. Le motif ci-dessus est celui reproduit en conditions isolées.

Le film attendu est celui de Todd Robinson avec Ed Harris et David Duchovny, TMDB 152259. Le fragment secondaire « À la poursuite du Phantom » désigne cette œuvre chez le distributeur. Il ne fait pas partie de la requête automatique actuelle et n’a été ni imposé comme label de décision ni promu en règle générique de parsing. Ce fragment est une piste de corroboration à comparer aux alias **des deux** identités. [Apple, titre français de distribution](https://tv.apple.com/ca/movie/a-la-poursuite-du-phantom/umc.cmc.6o7exrjvnnoguelq41ws7a2ke?l=fr) · [AFI, fiche du film](https://catalog.afi.com/Film/69284-PHANTOM?cxt=filmography) · [Observatoire européen de l’audiovisuel, identifiants](https://lumiere.obs.coe.int/movie/43706)

- **Frankenstein et Normal.** Les pools archivés M8-A conservent respectivement trois et six exacts de même millésime. L’exercice de la règle dans les projections archivées conserve la collision. Aucun nouvel appel.
- **Annihilation.** Deux exacts, 300668 et 883188. Dans l’archive, l’exactitude du deuxième sous le nom anglais est portée par le titre localisé EN, alors que le titre original et le titre FR sont `Анігіляція`. Enlever EN rendrait la seule comparaison textuelle trompeuse. Cette contre-épreuve interdit de déduire une réduction globale à une locale à partir des trois films simples.
- **Cash, Deux sur la balançoire, Docteur et Kokoriko.** Les projections négatives M8-A continuent à exclure les associations historiques discordantes dans les références. Ces projections ne sont pas des fenêtres fournisseurs complètes pour le prototype. Elles ne démontrent ni innocuité générale du chemin direct ni cause de l’ancienne publication.
- **Drop.** Le diagnostic M8-A est une collision sur son pool archivé. Le nouveau rejeu montre un arrêt plus tôt, sur métadonnées de pagination incohérentes, sans confondre ce nouveau refus avec un candidat manquant. Aucune sélection à partir des pages partielles.

## Qualification sur archives avant intégration

Le rejeu relit les sorties de décision M8-C1 et reprend les pages de TÁR déjà incorporées à M8-C1. Les autres corps de recherche du premier prototype vivaient en mémoire. Les fichiers `case-*.json` en conservent les IDs exacts, la conclusion et les compteurs. Les journaux de transport conservent les chemins et les statuts HTTP. Le rejeu utilise donc les synthèses des fenêtres fermées, et la vérification ligne à ligne des pages se limite à celles effectivement archivées. Aucun lot de recherche, téléchargement d’image, audit des snapshots ou rematching n’a été relancé.

### Portée du chemin court

La condition d’entrée est une release film sans verrou, correction manuelle, identité établie, édition ou scope concurrent, avec un titre propre, une seule requête et une année d’œuvre qualifiée cohérente avec l’année parsée. La fenêtre porte sur **la recherche TMDB film par ce titre, filtre `primary_release_year=Y`, adultes exclus, en FR et EN**. L’unicité s’applique aux IDs qui présentent un titre localisé ou original strictement exact dans ces réponses, après validation de la couverture, du type et de la cohérence du millésime. L’alias éventuellement indexé par TMDB peut faire remonter une fiche sans apparaître dans les champs comparés. La sélection conserve son statut expérimental lorsque les rivaux hors filtre ne sont pas observables.

- **TÁR.** Le rejeu applique le normaliseur du moteur aux deux premières pages 2021 archivées, une par locale. Zéro exact sur 40 observations, avec recouvrement possible entre locales. Chaque locale annonce 86 résultats sur cinq pages. Les huit autres pages 2021, 2023 et une recherche sans filtre restent inconnues. L’exact 817758 reste le seul de la fenêtre complète 2022.
- **Luck et les trois contrôles.** Les résumés attestent l’exact unique dans leur fenêtre complète. Les réponses détaillées des années voisines et de la recherche sans filtre sont indisponibles. Le rejeu conserve les décisions et marque cette absence de couverture. Les conséquences d’une année primaire absente ou d’un alias invisible restent indéterminées.
- **Phantom.** Les fiches 2013 archivées à la finalisation contiennent aussi des dates locales 2014, et une date numérique FR en 2020 pour 152259. Pour 264512, la sortie cinéma GB de 2014 illustre qu’un titre et une année locale peuvent désigner une fiche dont l’année primaire est hors fenêtre. Les deux sorties cinéma observées en 2013 et les deux dates primaires 2013 laissent la collision initiale entière.
- **Élargissement conditionnel.** Un rival déjà observé hors filtre, avec année primaire absente ou différente, doit rester dans l’adjudication si une année d’origine, un alias ou une autre preuve qualifiée peut le rendre compatible. Réutiliser la ligne et cibler son ID si une preuve côté release permet réellement de décider. Pour une fenêtre vide ou incomplète, conserver le motif et s’abstenir tant que le budget restant et une preuve précise ne justifient pas un plan supplémentaire. Une incohérence de pagination invalide la fenêtre.

### Collision et alias

Après une fenêtre complète avec plusieurs exacts, le rejeu garde les IDs trouvés. Il s’abstient sans nouvelle lecture si les releases n’offrent aucune preuve discriminante. Le seul complément appelé compare les fiches TMDB 152259 et 264512, avec `alternative_titles,release_dates` dans chaque réponse. Les deux GET aboutissent en HTTP 200 après une tentative locale bloquée avant transport. Les deux corps réduits aux champs de preuve sont conservés dans le banc.

Pour chercher un fragment candidat, le prototype vérifie une parenthèse terminale, éventuellement suivie d’un tag de langue. Il reparse le préfixe et exige un groupe, une résolution et un codec, avec conservation du titre propre et de l’année. Le fragment doit ensuite correspondre strictement à un titre vérifié d’une seule identité, après lecture des titres de tous les rivaux dans le budget existant. Cette règle expérimentale évite de promouvoir l’année, un qualificatif d’édition ou une parenthèse du titre principal en requête. Le rejeu contrôle aussi l’absence de verdict avec une fiche rivale manquante, un titre partagé ou un fragment détaché du suffixe technique. Le titre principal reste `Phantom`.

| ID | Fiche | Comparaison avec le fragment |
|---|---|---|
| 152259 | `Phantom`, 2013-01-03, 97 min, langue originale EN | Cinq alias, dont `A la poursuite du phantom` (CA), concordance stricte après normalisation |
| 264512 | `Phantom`, 2013-07-01, 76 min, langue originale EN | Liste d’alias présente et vide. Titres original et affiché `Phantom`. |

La durée et la langue ne départagent pas cette release. Le brut désigne le premier ID via son alias. Le résultat vaut pour ces deux identités observées et ne crée aucun titre nettoyé de remplacement.

### Homonymes restants

| Film | Exact(s) dans la fenêtre | Preuves disponibles et décision |
|---|---|---|
| Smile | 882598, 959205, 959282, 1051335, 1150450 | Le snapshot après intervention donne 115 min pour 882598. Le brut porte le millésime 2022 et une signature BluRay MULTi/VFF. Les durées, formes d’œuvre et alias des quatre rivaux ne sont pas archivés. Le brut ne donne ni durée ni titre secondaire. Abstention. |
| Retribution | 762430, 1099461, 1279143 | Le snapshot donne 90 min pour 762430. Les journaux attestent cinq lectures de fiches sur le parcours historique, avec deux IDs hors du groupe exact, 1381310 et 1731222. Les corps ne sont pas archivés. Ces appels ne prouvent ni un alias, ni le millésime ou la portée des deux autres œuvres. Le brut donne BluRay et MULTi/VFI. Abstention. |
| 65 | 700391, 1260955 | 93 min pour 700391 après intervention. Les deux fiches ont été lues, mais les corps ne sont pas conservés. Le titre numérique est préservé. WEBRip et MULTi/VFQ décrivent cet encodage, sans corroboration d’une durée ou d’un titre secondaire. Abstention. |
| Plane | 646389, 1538713 | Les deux releases archivées ont la même projection 2023 et des tailles différentes, 9,86 et 4,45 Gio. La fenêtre tranche le type film au sens TMDB, sans établir la distinction long/court. Aucun rapprochement de durée ou d’alias n’est vérifiable. Abstention. |
| Wish | 1022796, 1136496, 1257708, 1260407 | Une autre release déjà illustrée porte 1022796 et 95 min dans les snapshots. Cette durée est attachée à la fiche, et ne décrit pas le fichier de la release étudiée. Le brut 2023, BluRay MULTi/VFF, ne précise ni forme, ni durée, ni alias. Abstention. |

La catégorie film et l’absence de saison ou d’édition réduisent le périmètre, mais TMDB peut classer plusieurs formes d’œuvres sous `movie`. Les marqueurs vidéo/audio décrivent l’encodage. La taille ne donne pas une durée à débit inconnu. Les contrôles RSS disponibles pour Smile, Retribution et 65 sont dépourvus de synopsis et d’IDs corroborants. Les durées après intervention sont des observations de fiche, avec la même dépendance à l’association que le poster. Aucune exclusion par popularité. Lire davantage de fiches sans signal discriminant dans la release n’améliorerait pas cette décision.

### Coûts et contre-épreuves

Les lectures du premier prototype sont observées. Les lectures du chemin progressif sont reconstruites depuis les compteurs du rejeu initial, en retranchant le parcours M6-C rejoué après la première fenêtre et en ajoutant les deux fiches de Phantom. Les clés uniques comptent les pages et fiches nécessaires à une décision, avec déduplication. Elles ne mesurent ni un temps à froid ni des transports effectivement lancés pendant cette finalisation.

| Collision | V2 | M6-C | Prototype initial | Progressif | Clés uniques évitées vs prototype |
|---|---:|---:|---:|---:|---:|
| Smile | 12 | 12 | 16 | 4 | 8 |
| Retribution | 6 | 11 | 13 | 2 | 9 |
| 65 | 6 | 8 | 10 | 2 | 6 |
| Plane | 5 | 3 | 11 | 8 | 1 |
| Wish | 6 | 4 | 10 | 6 | 2 |
| Phantom | 6 | 8 | 10 | 4 | 4 |
| **Six collisions** | **41** | **46** | **70** | **26** | **30** |

Sur les 13 témoins, le total passe de **104 à 52 lectures** et **34 clés de décision sont évitées** par rapport au premier prototype, Men et Drop compris. V2 et M6-C cumulent 85 et 79 lectures, avec trois identités correctes chacun. Le progressif en retrouve six, contre cinq pour le prototype initial. Plane et Wish gardent respectivement un surcoût de cinq et deux lectures par rapport à M6-C, qui abandonne avant de couvrir leur fenêtre exacte. Men s’arrête à une lecture, Drop à trois. Aucun témoin précédemment accepté ne change d’ID et aucun nouveau poster n’a été demandé.

Frankenstein, Normal et Annihilation conservent les collisions observées dans les projections archivées, avec les deux locales nécessaires dans le dernier cas. Cash, Deux sur la balançoire, Docteur et Kokoriko conservent leurs exclusions historiques. Le comparatif garde ces résultats et leur type de preuve. Les projections négatives ne peuvent pas servir de fenêtres complètes pour certifier le chemin court.

### Code concerné et contrat M6

- `MovieYearSearchCollector.CollectAsync` construit aujourd’hui les trois années via `ParsedYearTolerance`, puis les croise avec les deux locales dans `VideoSearchCollector.CollectYearsAsync`. Dans le chemin film expérimental, transmettre d’abord `[year]`. Rendre le bloc des années adjacentes et le bloc `General` conditionnels à une preuve ou une insuffisance de couverture précise. Lors d’un élargissement, reprendre les observations existantes et déduire les pages déjà consommées du budget. Garder la validation de plan dans `VideoSearchCollector`.
- `MovieEvidenceCollector.CollectAsync` commence aujourd’hui par rappeler `MovieYearSearchCollector.CollectAsync`. C’est cet appel systématique que la branche « collision après fenêtre fermée » peut éviter. Projeter les observations déjà chargées, puis utiliser les identités rivales courantes et une lecture combinée par ID si utile. La boucle `historyIds` et le repli `aliases` restent conditionnels à une preuve exploitable et au budget. Réutiliser `MovieTitleCandidates.EnrichAsync`, `MovieExactYearPriority.Aliases` et le cache `GetMoviePriorityEvidenceAsync`. Le doublon de collecte dans le premier banc est supprimable dès que ce chemin dispose de sa fenêtre. Les appels actifs V2 et M6-C sont conservés.
- `QualifiedV3Publication.AdjudicateAsync` délègue à l’adjudication M6-C. Sur les deux candidats Phantom enrichis et le brut intact, `ExactIdentityPolicy.Evaluate` conclut encore `plausible-identity-collision`. Retirer le rival de l’entrée de M6, remplacer le titre propre par l’alias ou déclarer la fenêtre exhaustive masquerait les preuves soumises au writer. À ce stade du premier banc, ces décisions ne pouvaient pas être soumises à une publication. Les tests existants du writer couvrent séparément SQLite et stockage temporaires, notamment le refus avant matérialisation, l’idempotence et les courses de publication.

**Validation de la qualification.** Rejeu Release du banc privé et 85 tests ciblés de collecte, décision exacte et publication réussis. Les fichiers `comparatif.csv` et `comparatif-releases.csv` contiennent les lignes `progressive-replay`, les coûts reconstruits et les deux transports supplémentaires comptés une seule fois. `contre-epreuves.csv` est préservé. Les preuves et le rejeu sont sous `tools/parser-benchmark/local/m8-c1/final-harness/`. À ce stade, le moteur et la base active étaient intacts.


## Intégration dans V3 isolée

Le collecteur film appelle d’abord `VideoSearchCollector.CollectYearsAsync` avec la seule année d’œuvre qualifiée. Une fenêtre fermée avec exacts passe à l’adjudication ou s’arrête sur une collision. Une fenêtre fermée sans exact peut ouvrir les années adjacentes, puis la recherche générale si aucun exact n’est apparu. Les pages, résultats et compteurs précédents sont conservés. Une entrée sans année d’œuvre qualifiée utilise le plan général dans le budget existant. Une page invalide ou un exact discordant renvoyé dans la fenêtre filtrée interrompt la tentative. Un rival proche ou à année inconnue effectivement observé pendant un élargissement reste dans la comparaison.

`ExactIdentityPolicy` garde la vérification des titres, du type, de l’année et des contradictions. Un titre numérique film strictement exact, avec année d’œuvre parsée et concordante, peut franchir le veto souple d’identité indépendante dans l’adjudication vidéo contextuelle. Les contradictions de chiffres et de ponctuation restent en vigueur. `HomonymPolicy` compare l’alias terminal présent dans le brut aux titres vérifiés de tous les rivaux pertinents. Cette comparaison exige des fiches propriétaires complètes et des années compatibles. Un alias partagé ne suffit pas à départager. Si un alias exclusif pointe vers une identité dont l’année d’origine vérifiée contredit la release, la politique s’abstient au lieu de choisir l’autre identité. Le titre propre et les rivaux restent intacts.

`MatchingFamilyPolicy` conserve ses contrôles de route, de titre officiel, d’année et d’identité. Le verdict passe par `QualifiedV3Publication.AdjudicateAsync` et le writer M6 existants. La capture de l’état de la release, les protections manuelles, le contrôle du matériel, le digest du fichier, la preuve de publication et la transaction sont conservés.

Le collecteur film V3 ne rappelle plus `MovieYearSearchCollector`, ne requiert plus les alias de candidats sans signal discriminant et ne retente plus le point d’accès séparé des alias. L’exécuteur adaptatif ne reçoit plus de fonction de lecture pour cette branche. Une collision peut demander une fiche combinée par rival, dans le budget commun de 12, si le brut apporte un alias exploitable ou si la chronologie est pertinente. Le plan trois années de V2 et les capacités de rejeu historique restent en place. Le diff du moteur retire 87 lignes et en ajoute 143, dont la qualification du suffixe, la comparaison des alias et l’agrégation des fenêtres. La simplification porte sur les parcours et les appels redondants.

### Rejeu et publication

Le banc exerce l’entrée normale de V3 isolée avec un transport en mémoire et une base SQLite migrée par témoin. Il relit les deux pages exactes brutes de TÁR disponibles, les résumés des autres fenêtres, les deux fiches d’alias Phantom et les fichiers d’affiche locaux des six positifs. Les pages dont le corps n’a pas été conservé sont reconstruites avec les exacts et les coûts archivés, des entrées neutres pour remplir les pages et des métadonnées cohérentes avec le motif observé. Les réponses de matérialisation sont reconstruites depuis les métadonnées du snapshot, avec des crédits vides pour le banc. Les octets d’affiche sont ceux du stockage local. Les compteurs ci-dessous mesurent les opérations du moteur sur ce rejeu, pas la latence ni l’état courant de TMDB.

| Mesure sur 13 témoins | V2 archivée | M6-C archivé | Premier prototype | V3 progressive isolée |
|---|---:|---:|---:|---:|
| Identités correctes | 3 | 3 | 5 | 6 |
| Identités erronées | 0 | 0 | 0 | 0 |
| Abstentions | 10 | 10 | 8 | 7 |
| Opérations logiques de décision | 85 | 79 | 104 | 52 |

- **TÁR 817758, Luck 585511, Phantom 152259.** Publications effectives après respectivement 10, 6 et 4 opérations de décision. Les 4 opérations de Phantom comprennent les deux lectures de fiches rejouées. Le banc vérifie l’ID dans SQLite, le titre propre, la preuve M6, le fichier unique, son digest et son décodage. Chaque publication utilise deux lectures logiques de matérialisation, comptées à part.
- **Inception 27205, Pulp Fiction 680 et The Godfather 238.** Publications conservées, deux lectures de décision chacune. Smile, Retribution, 65, Plane et Wish gardent le motif de collision. Plane et Wish consomment encore cinq et deux lectures de plus que M6-C. Men s’arrête à une lecture par budget, Drop à trois par incohérence de pagination. Les sept refus ne sollicitent aucun poster.
- **Contre-épreuves.** Frankenstein, Normal et Annihilation restent des collisions sur leurs pools archivés. Cash, Deux sur la balançoire, Docteur et Kokoriko ne sélectionnent aucune identité sur les projections négatives historiques. Les tests ciblés couvrent aussi le rival exact à année absente ou discordante, le rival hors fenêtre réellement observé, la pagination invalide, les alias partagés ou indisponibles, la contradiction d’année d’origine avec l’alias et les conflits de propriété. Les tests M6 continuent de vérifier les changements manuels, l’idempotence, la concurrence et les échecs transactionnels.
- **Validation.** 200 tests ciblés réussis, dont le rejeu privé des 13 témoins, plus les sept contre-épreuves rejouées séparément. Les deux comparatifs locaux contiennent les lignes `v3-progressive-isolated`. Les résultats, le test branché au banc existant et le diff complet sont archivés sous `tools/parser-benchmark/local/m8-c1/final-harness/`. Aucun appel fournisseur, aucune écriture en base active, aucun commit, push, rematching global, activation V3 ou démarrage de M8-C2.


### Contrôle de l’année originale après le premier essai local

L’ancien cas `AdaptiveHistoryUsesOnlyTheRemainingMovieBudget` obtenait l’ID 100 avec dix lectures de décision. Les deux exacts avaient le même titre et la même année primaire visible. Leur différence de première sortie n’apparaissait que dans les fiches détaillées. La variante historique lisait aussi l’alias puis l’historique de l’ID 102, initialement sans rapport avec le titre. Dans le chemin progressif, le brut historique intact reste une collision en deux pages, faute d’indice permettant de justifier ces lectures.

Le scénario positif est rejoué sur les mêmes deux homonymes et les mêmes années originales, avec un marqueur d’édition effectivement reconnu dans le brut. La branche de chronologie réutilise la politique existante. Avec une année d’œuvre qualifiée, elle autorise les fiches ciblées lorsque la release signale une édition ou une date de ressortie, ou lorsque le pool couvert présente déjà un écart d’année entre rivaux aux années connues. Elle s’appuie sur les dates originales vérifiées de chaque rival. Le test publie **100 en quatre lectures**, deux pages et deux fiches, sans lire l’ID 102. À douze lectures de recherche, le test ne consulte aucune fiche et ne publie rien. Les 13 témoins M8-C1 gardent leurs résultats et leurs 52 opérations de décision. **29 tests ciblés** passent pour cette validation complémentaire.
