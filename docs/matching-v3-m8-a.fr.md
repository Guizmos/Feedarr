# Feedarr — M8-A, audit transversal du matching

## 1. Synthèse et verdict provisoire

**NO-GO pour remplacer V2 par V3.** Le parseur amélioré est déjà utilisé par V2. Face à V2 aujourd’hui, V3 ne démontre aucun gain d’identité sur le corpus indépendant couvert et perd deux acceptations sur dix. Les deux abstentions restent explicables sur les preuves gelées. Le parcours complet isolé reproduit en revanche deux pertes de poster à cause de secours non raccordés. La première priorité est de qualifier la disponibilité finale et la couverture sur des échecs réels récents. La vitesse d’une abstention ne mesure pas un gain à résultat équivalent.

La publication V3 apporte un contrat utile de preuve liée au snapshot, revalidation et réversibilité. Il faut le garder. La décision et les diagnostics se chevauchent encore. Les assouplissements contrefactuels rendent visibles de vrais risques d’identité, notamment sur les rivaux de jeux à édition inconnue. Les avantages du score brut et de l’adaptation sont établis sur des périmètres précis, sans bénéfice uniforme.

## 2. Flux effectivement exécutés

```mermaid
flowchart TD
    I["RSS / indexeur"] --> U["UpsertMany · catégorie · TitleParser · entité"]
    U --> L["SQLite releases et media_entities"]
    L --> F["V2 actif · FetchPosterAsync"]
    F --> G["Snapshot, révision, identité protégée"]
    G --> R["P4 · réutilisation et validation historique"]
    R -- "pas de réutilisation" --> O["Orchestrateur · ResolveVideoType · branches spécialisées"]
    O --> P["TitleInterpretation · requêtes · collecteurs actifs"]
    P --> D["Ranker V2 · politiques et enrichisseurs V2"]
    D --> A["Détails de l’ID · image · secours fournisseur"]
    A --> W["Writer V2 · métadonnées · fichier et stores suivant branche"]
    R -- "réutilisation" --> W
    W --> X["Release / entité / références · lecture HTTP · stats · rétention"]
```

```mermaid
flowchart TD
    L["SQLite initial identique"] --> F["Entrée interne FetchIsolatedMatchingAsync · opt-in de composition"]
    F --> S["CaptureV3Publication · garde · route · contexte"]
    S --> R["M6-B · donneur qualifié · scope · liens secondaires"]
    R -- "image valide" --> W["Writer M6-A"]
    R -- "image à réparer · TMDB/TVMaze" --> A["Matérialisation de l’ID qualifié"]
    R -- "aucun donneur" --> P["Collecte spécialisée · registre des opérations"]
    P --> D["Ranker brut · voie exacte · famille · adaptation"]
    D -- "admissible" --> A
    P -- "couverture insuffisante" --> Z["Arrêt sans publication"]
    D -- "abstention / veto" --> Z
    A --> W
    W --> X["Revalidation transactionnelle · SQLite et fichier · cache et lecture existants"]
```

L’entrée V2 protégée se trouve dans `PosterFetchService.FetchPosterCoreAsync` et dans les branches spécialisées appelées par `PosterMatchingOrchestrator`. Les films V2 possèdent leur propre qualification d’année originale. La matrice hors ligne du runner mesure le ranker V2 sur le pool commun. Elle ne représente donc pas automatiquement toutes les décisions du service V2. Cette distinction compte notamment pour les films. Le banc de bout en bout délègue réellement à `FetchPosterAsync` côté V2.

V3 compose les collecteurs existants depuis `ExecuteIsolatedV3Async`. `QualifiedV3Publication.AdjudicateAsync` couvre la décision, M6-A la publication. Le fichier plat est lisible via `PostersController.GetPoster`. Les miniatures passent par `GetReleasePosterThumb` et la chaîne store, original, fichier selon disponibilité. Le store dérivé n’est pas créé de la même façon à la publication V3. Les références en release et en entité restent consommées par la rétention. Les chemins P4 historiques, le secours RAWG, les replis d’image supplémentaires et certaines projections de stores demeurent propres à V2. « Même orchestrateur » signifie ici une entrée commune et un branchement distinct en aval.

**Chevauchements observables sur le code livré.** Un `TitleInterpretation` est construit pour le contexte, un autre pendant l’intégration et un troisième en adjudication V3. Le cache d’évaluation M5-E mutualise ranker et voie exacte au sein d’une passe. Il ne rend pas ces trois objets interchangeables sans vérifier catégories, options et portée. `MatchingContradictionPolicy.Qualify` est consommé par le runner et les tests. Les vetos opérationnels résident dans le ranker, la voie exacte et la politique familiale. La sortie diagnostique n’est donc pas une seconde politique appliquée au writer. Le statut `routing-or-protection-refused` agrège plusieurs arrêts dont une relance sur une publication déjà lisible. Le résultat isolé V2 ne retourne que le statut, tandis que le résultat V3 expose identité et opérations. Un comparatif fiable doit relire les deux bases et fichiers.

## 3. Méthode, corpus et traçabilité

- Branche `dev`, HEAD et ref distante `f1e3901139aafd724f3fb48091d8438df9f2b6b7`. M6-B `ab89f4b`, M6-A `d10f64e`, M5-E `b130ed9`. SDK 10.0.404, runtime .NET 10.0.15, macOS Arm64. [CI M6-C verte](https://github.com/Guizmos/Feedarr/actions/runs/48761772743)
- Deux corpus figés M2-A, **8 620 occurrences et 5 782 releases distinctes**. Empreintes du 1er et du 3 décembre, respectivement `60fbdca936b35977728cdb9f2b3f3ef15ca4f0e7c4a8b073c42c7fc271aef731` et `3af12cfb46395b0b362c7bae4508529945353d56003c6a47d13e2f4556568606`. Baseline parser `c9993f49d1dcd1436df8420cf1bcfb0dda0ef9c3`.
- SQLite local copié avec l’API de sauvegarde depuis une connexion `mode=ro`, WAL inclus dans le snapshot logique. `quick_check=ok`, 5 376 releases, 3 954 actives, 1 422 désactivées. Empreinte `669c76c81e0bb1a5bdfbb4592c29387f9c1277b4a4414d970f686220ce203555`. Le relevé du stockage lit seulement la présence des fichiers à l’instant du scan. Il ne certifie ni leur contenu ni l’identité représentée. Le snapshot local ne correspond pas au snapshot historique de 5 504 releases. Aucune copie bêta récente identifiable dans les archives accessibles et aucun accès SSH exploitable établi dans cette session.
- **77 références rejouées** et bit à bit identiques au dernier contrôle M6-C. Les 52 références M4-G mêlent simulations et projections historiques. Les 15 entrées M5-D représentent 11 releases, avec quatre plans alternatifs sur les mêmes films. Dix releases et dix œuvres indépendantes M5-E constituent le corpus disjoint de validation, toutes déjà vérifiées dans M5-E par l’œuvre, la structure, les dates ou les liens intercatalogues. Empreintes des entrées respectivement `127f7511bb9bc33a58bfde3801d76f3806f7c7fe4b5aedc42a53547c3ae16fa8`, `f9428f1563578598aa4e17b68e23a6618976bab979cdddb13663467b70dd594d` et `22313b7e2e7a84aac548af7ad658bcde45e3fc25c195e73757d529eb03011b03`.
- Les associations manuelles, identités établies ou anciens fichiers du snapshot sont observés séparément. 170 releases actives ont une correction de titre ou d’identité signalée par la requête d’audit. Aucune n’est utilisée comme vérité automatique. Un ID d’archive n’est une référence que dans son espace fournisseur et média documenté. Les couples release–plan sont conservés dans le CSV, et les résultats de même œuvre ou de même release ne sont pas cumulés comme de nouvelles identités.
- Publication comparée sur 10 fixtures à transports simulés, état initial indépendant par moteur, huit répétitions de chaque condition après une chauffe, et répétition à chaud sur la même release. Les preuves catalogues gelées utilisées pour les 77 références n’incluent pas un enregistrement réexécutable du parcours entier, notamment images, état base avant tentative et sorties des détails nécessaires. Les publications synthétiques et les décisions sur captures réelles ont donc des dénominateurs séparés.
- Les œuvres des nouveaux témoins peuvent être vérifiées sans utiliser les associations locales comme labels. Exemples documentés par les distributeurs. La correspondance avec un ID de pool et la nature de la release restent à qualifier. [TÁR, Biennale](https://www.labiennale.org/en/cinema/2022/venezia-79-competition/t%C3%A1r) · [Luck, Apple](https://www.apple.com/fr/tv-pr/originals/luck/) · [The Little Mermaid, Disney](https://movies.disney.com/the-little-mermaid-2023) · [Retribution, Lionsgate](https://roadsideattractionspublicity.com/strapi/uploads/Press_Notes_Retribution_FINAL_082223_1e8f9b2f73.pdf) · [Men, A24](https://production.a24films.com/films/men) · [Wish, Disney](https://movies.disney.com/wish) · [Stargate SG-1, MGM](https://tv.apple.com/ca/show/stargate-sg-1/umc.cmc.10dkkj9ftj6k72vr4i76ogknm)

Les CSV, le script d’export, le banc temporaire, les captures et la copie SQLite sont ignorés sous `tools/parser-benchmark/local/m8-a/`. Le CSV releases contient le brut retrouvé, la projection actuelle, les requêtes diagnostiques, les marqueurs historiques, et distingue absence d’évaluation et abstention. Une requête diagnostique ne retire aucun verrou en production. `transitions.csv` contient les 77 plans archivés et le rejeu TÁR. Les agrégats sont dans `matrice.csv`, les phases dans `causes.csv`, les mesures dans `metriques.csv`, `pipeline-repetitions.csv` et `reutilisation.csv`. Les fichiers `ablation*.csv` détaillent les variantes. `parsing-ecarts.csv` contient les écarts champ par champ. Le seul rejeu fournisseur de M8-A concerne TÁR. Quatre requêtes TMDB sur une copie SQLite, avec un plafond de 12 transports, délai d’au moins une seconde et arrêt sur 401/403/429. Les réponses déjà obtenues servent au second moteur. Aucun appel RAWG, téléchargement d’image ou publication pour ce témoin. Les pages éditoriales vérifient des œuvres, sans mesurer les pools.

## 4. Parsing et impact sur les requêtes

Le parseur historique M2-A et le parseur actuel diffèrent sur 63 releases distinctes, soit 105 occurrences dans les deux exports. **Aucun des 112 060 champs projetés ne diffère de la sortie M2-F.** Les 12 corrections démontrées en M2 restent la borne vérifiée. Le corpus entier n’a pas d’oracle de vérité par champ. Une divergence historique est une observation, pas une erreur.

| Champ | Écarts vs M2-A, occurrences |
|---|---:|
| Sujet d’épisode | 55 |
| Édition | 41 |
| Titre nettoyé | 15 |
| Année | 7 |
| Groupe | 3 |
| Résolution | 2 |
| Saison, épisode, date, année de diffusion, type, source, codec | 0 chacun |

Les résolutions Light contextualisées, éditions commerciales et sujets d’épisode restent disponibles. Les langues, l’audio et HDR ne sont pas des champs projetés indépendants parmi les 13. Leur reconnaissance lexicale influe sur la frontière titre/technique. Aucune exactitude exhaustive n’est calculable pour eux. Les 444 groupes suspects de M2 restent une limite de provenance. Le rejeu enrichi confirme l’égalité de projection, tout en conservant positions, rôles temporels et hypothèses.

Sur la copie locale, les 5 376 titres ont été repassés au parseur et au générateur actuels. TÁR/Luck/Men/Plane/Wish gardent un titre et une année exploitables. Retribution et The Little Mermaid aussi. Le préfixe de diagnostic V2 des premiers va de la collecte au ranking. Cela écarte une cause générique par absence d’année. Pour `2.Freres.1999.iNTEGRALE…` le titre actuel conserve `1999` dans le titre nettoyé, mais propose `2 Freres`, 1999 hypothétique. `Stargate.SG1.1997.iNTEGRALE…` propose `Stargate SG1` avec 1997 hypothétique. Il reste à comparer les rivaux et les requêtes effectivement envoyées sur ces deux cas.

**Défaut lexical actuel reproduit**, `Professor.Layton.and.the.New.World.of.Steam-RUNE` donne `Professor Layton and the New World of`. Les règles jeu traitent Steam comme signal technique et la fin du titre est perdue. Le titre éditeur conserve Steam. C’est une erreur de parsing indépendante de la disponibilité du catalogue et du quota RAWG, sans preuve qu’une correction suffit à publier. [LEVEL5, titre officiel](https://www.level5.co.jp/tgs2025/en/report/)

**Forme temporelle actuelle non reconnue**, `La.Fureur.2026.20261205.VFQ.720p.WEB.H264-CaptQC.FRENCH` donne `La Fureur 2026 20261205`, `AirDate=null`. Le bloc calendaire compact n’est pas reconnu par `FindAirDates`. Le diagnostic V2 est « no_candidates ». La valeur calendaire est plausible. Son rôle de date de diffusion et l’effet d’une meilleure requête restent à corroborer. Les lots, collections et sous-titres ne doivent pas être réduits à une œuvre unique pour fabriquer un résultat.

Pour **V (1983)**, l’archive M4-G conserve la correction manuelle vers TMDB TV 14141 et les variantes synthétiques. `V 1983` reproduit le titre observé avant correction, et une variante avec S/E crée une requête hypothétique. Le brut initial complet reste inconnu. Pour Docteur, Cash, Kokoriko et Deux sur la balançoire, les exclusions sur les pools contrôlés restent disponibles. Les quatre associations historiques restent visibles dans la copie. La cause de leur publication d’origine est inconnue.

## 5. Comparatif de matching

| Cohorte | Correct → correct | Correct → abstention | Échec → correct | Acceptation incorrecte établie | Échec des deux |
|---|---:|---:|---:|---:|---:|
| Indépendante, 10 œuvres et 10 releases | 8 | 2 | 0 | 0 | 0 |
| M5-D, 7 témoins vidéo avec label d’archive, 11 plans | 0 | 0 | 0 | 0 | 11 |
| Bout en bout, 10 scénarios simulés, poster vérifié par ID et fichier | 7 | 2 | 0 | 0 | 1 |

Quatre références M4-G conservent une association ou un verrou de part et d’autre. Elles sont classées séparément des abstentions. Aucun passage « incorrect → correct » ou « incorrect → abstention » réel n’est établi. La dernière ligne est synthétique. Les cellules « Correct → abstention » y représentent une perte de publication après décision ou un échec de collecte, avec motifs distincts dans le CSV. Aucun des 77 rejeux sur captures ne mesure de publication. Les dix cas indépendants sont principalement vidéo. Les scénarios par famille vérifient un contrat, sans fournir de taux d’erreur réel pour l’audio, le jeu, l’imprimé, la BD ou l’anime.

| Témoin | Première cause ou limite observée |
|---|---|
| The Americans | Couverture du plan archivé, deux premières diffusions reliées dont 2013. Rival 82553 sans année encore plausible. La meilleure corroboration ne résout pas le troisième rival. |
| L’Impératrice | Titre compatible et année hypothétique. Première diffusion indépendante encore inaccessible sur liens capturés. |
| Mayans M.C. | Concordance de titre et de 2018 dans deux catalogues. Absence de lien vérifié entre les identités capturées. |
| Drop | Bonne identité vérifiée 1249213 en tête, 87 candidats et 12 appels. Quatre autres homonymes, budget nul pour qualifier l’originalité des dates. |
| Normal | Six homonymes de même millésime et deux opérations disponibles après dix pages. Impossible de qualifier tous les rivaux. |
| Frankenstein | Trois identités exactes 2025, vraie collision sur titre et année. Les historiques M5-C ne discriminent pas. ID 1062722 attendu, association manuelle exclue du contexte. |
| Annihilation | Deux identités de même titre et année dans le plan enrichi. Six alias n’ont pas séparé les rivaux, et les historiques M5-C ne les discriminent pas par une année originale différente. |
| Returnal | Jeu PC présent dans la fenêtre exacte, relation Ascension découverte au large, offset terminal non vide. Refus de couverture conservé. |
| Don’t Fret | `Dont.Fret-RUNE` donne une recherche sans apostrophe vide. Le filtre ponctué droit M5-B trouve 289433, PC. Pas d’erreur HTTP sur ces captures. Une modification de requête doit justifier pourquoi utiliser une ponctuation absente. |
| Crimson Desert Deluxe | Deluxe explicite côté release, édition inconnue côté rival apparenté. V2 propose 396302, V3 s’abstient. L’identité de la distribution n’est pas confirmée indépendamment. |
| Alan Wake 2 | V2 et V3 retiennent 185246 après M5-B. Bundles Deluxe incompatibles explicitement qualifiés, pas d’inférence à partir d’une édition manquante. |
| Star Academy | Épisode et date connus sur 12409, trois rivaux exacts ont une structure inconnue. Les contre-épreuves M5-E exigent d’écarter les trois pour lever la collision. |
| Connasse | Saison vérifiée pour 124204, année hypothétique sans première diffusion liée indépendante. Sans la voie exacte, l’acceptation revient sur cette capture. Une preuve indépendante contradictoire conserve le refus. Candidat pour simplifier la gestion d’une hypothèse secondaire lorsqu’une autre preuve suffit, à tester sur des rivaux. |
| Cash, Deux sur la balançoire, Docteur, Kokoriko | ID discordant exclu hors ligne. Aucun reproche causal à V2 historique ni correction d’identité comptée. |

## 6. Releases sans poster

Périmètre exact de la bibliothèque, sources actives et `COALESCE(release.poster_file, entité.poster_file, '') = ''`. **58 sur 3 954 manquent, couverture observée de 98,53 %.** Ces 58 releases appartiennent à 41 entités SQLite. Les 132 manquants de sources désactivées sont exclus. Les 3 896 références actives non vides avaient toutes un fichier plat présent au moment du scan. Cette présence ne certifie pas la décodabilité ni l’affichage HTTP. En particulier, une réponse de recherche avec image ne garantit pas la disponibilité du fichier.

| Première étape enregistrée V2 | Releases | Interprétation à vérifier |
|---|---:|---|
| Ranking, aucun candidat | 18 | Distinguer requête, type et catalogue. Plusieurs spectacles et collections. |
| Préparation, preuve d’image indisponible | 14 | Treize épisodes de Sam Chicotte vers le même candidat, et un spectacle. Une cause réseau/image peut toucher plusieurs releases. |
| Ranking, ambiguïté | 10 | Inclut trois releases de 65, deux de Smile et deux de Retribution. Pools nécessaires pour examiner rivaux et vetos. |
| Collecte jeux, échec fournisseur composite | 7 | RAWG est déclaré quota épuisé et appel supprimé dans les diagnostics. IGDB donne cinq fenêtres vides et deux résultats non acceptés. Ces données ne signalent pas un nouveau défaut HTTP IGDB. |
| Collecte films, budget de recherche | 5 | Men, TÁR, Wish et deux Plane. Une meilleure requête, un ordre différent ou une portée plus précise sont à comparer sur réponses complètes. |
| Collecte films, budget de projection | 1 | Luck (titre et année utilisables). |
| Enrichissement, couverture TV | 1 | Anna, budget candidats TV. |
| Enrichissement, erreur fournisseur permanente | 1 | Sympathy for Mr Vengeance. |
| Ranking, candidats rejetés | 1 | Stargate SG-1. |

The Little Mermaid compte deux releases avec fichier présent dans cette copie. Wish possède une autre release avec un fichier présent. Ce sont des contrôles utiles pour dissocier disponibilité d’image au niveau œuvre et échec d’une release donnée. Les cas Ghosted et Migration n’ont pas été retrouvés par le titre dans la copie locale. Sans copie bêta ou brut vérifiable, leur présence, leur historique et leur première cause restent non évaluables. [Ghosted, Apple](https://www.apple.com/fr/tv-pr/originals/ghosted/) · [Migration, Illumination](https://www.illumination.com/movie/migration/)

Pour 2 Frères et Stargate SG-1, la requalification actuelle d’un millésime en hypothèse est observée sans preuve qu’elle soit responsable du diagnostic historique. Pour 2 Frères, la date de première diffusion en 1999 est attestée par Duo Productions. La fiche de Sphere donne une plage différente. La divergence justifie de distinguer date de lancement, plage de diffusion et regroupement de saisons avant d’utiliser l’année pour exclure un rival. [Duo Productions](https://duoproductions.ca/en/productions/14/2-freres) · [Sphere Media](https://sphere-media.com/productions/2-freres/)

Le dénominateur des manquants est celui des releases. Le champ `entity_key` permet d’agréger la copie par entité technique, qui peut encore différer d’une identité canonique attestée.

**Risque avant même le réseau.** Le banc V3 reproduit le refus `stale` sur deux releases de scope identique partageant la même entité de destination, avec un donneur distinct par ailleurs qualifié. Aucun transport. Vingt-deux des 58 releases manquantes partagent une entité avec au moins une autre release, dont les treize Sam Chicotte et les deux variantes de chacun des films Plane, Retribution et Smile. `ValidateV3Publication` rejette toute cible avec un sibling, y compris si les deux releases sont compatibles. Le writer V2 peut propager les métadonnées sur l’entité, ce qui justifie la restriction en l’état. Le chevauchement de 22 est une borne d’exposition. Les autres gardes peuvent déjà exclure ces lignes et le snapshot n’a pas été traité par V3.

## 7. Benchmarks

Les temps de l’essai sur copies commencent à l’appel de matching, après création de la release. Chaque essai froid recrée le service, ses clients et une base temporaire. Le test chaud répète l’appel sur la même release, avec état et caches conservés. Les images du banc font 93 octets. Les temps CPU et allocations sont ceux du processus pendant l’appel. Le compteur de transports observe les handlers instrumentés. Il ne faut pas l’interpréter comme un nombre exhaustif de transports de production ou comme le compteur logique V3.

| Fixture froide avec publication équivalente | Médiane V2/V3, ms | P95 V2/V3, ms | Allocation médiane V2/V3, Mo | Transports observés V2/V3 |
|---|---:|---:|---:|---:|
| Film TMDB | 16,58 / 11,48 | 19,10 / 13,19 | 1,56 / 1,48 | 10 / 10 |
| Série TVMaze | 16,77 / 11,70 | 18,52 / 13,82 | 1,62 / 1,64 | 6 / 6 |
| Jeu IGDB | 14,95 / 11,11 | 16,48 / 18,66 | 1,49 / 1,48 | 5 / 8 |
| Anime Jikan | 3 219,54 / 3 213,37 | 3 249,49 / 3 235,98 | 1,58 / 1,69 | 3 / 3 |
| Audio TheAudioDB | 17,20 / 12,50 | 18,40 / 14,46 | 1,51 / 1,46 | 3 / 3 |
| Livre Google Books | 14,79 / 10,06 | 17,59 / 20,12 | 1,48 / 1,35 | 2 / 2 |
| BD Comic Vine | 14,55 / 9,76 | 16,01 / 13,10 | 1,42 / 1,28 | 2 / 2 |

Les différences de temps incluent les chemins du writer et des stores. La présence finale d’un fichier est équivalente dans ces sept fixtures, le travail effectué ne l’est pas nécessairement. La forme longue du test anime est dominée par les temps d’attente du client. Au chaud, les sept fixtures communes conservent le même fichier, zéro nouveau transport, médianes de 0,36 à 1,42 ms pour V2 et de 0,30 à 0,99 ms pour V3. Les branches sans publication ne sont pas incluses dans cette comparaison de performance. Deux variantes de secours et la fixture sans image restent dans le CSV.

Le benchmark historique M2-F isolait le parseur et attribuait, à données égales sur les deux corpus, environ **+36 à +52 %** de médiane et **+80 %** d’allocations standard au parseur amélioré, contre une préparation partagée **environ 43 % plus rapide et 45 % moins allocatrice** que les projections répétées. Ces gains de préparation s’appliquent aux consommateurs du contrat commun, dont V2. Le rejeu apparié M8-A des exécutables historiques M2-A/M2-F, Release et compilation tiercée désactivée (10 répétitions, 3 chauffes), mesure 25,3 → 41,9 µs de médiane et 119,0 → 140,3 µs de p95 au 1er décembre, 25,2 → 51,1 µs et 118,2 → 142,7 µs au 3 décembre. Les allocations augmentent de 44 195 à 80 368 et de 44 202 à 81 245 octets par entrée. Le rejeu HEAD de projection utilise le lanceur actuel, avec qualification temporelle supplémentaire en dehors du chronométrage de parsing standard. Les sorties M2-F et HEAD sont identiques sur les 13 champs.

Le profil historique M5-E donne le comparatif de périmètre équivalent **ranker V2 8,20 / 22,53 µs, ranker brut V3 7,95 / 23,73 µs, 11 592 octets chacun** sur 45 références. La décision V3 complète est à 135,03 / 373,00 µs et 85 384 octets. Le profil antérieur de cette même décision donnait 172,80 / 451,76 µs et 114 265 octets. Le corpus indépendant donne 44,52 / 521,99 µs pour V2 ranker et 42,99 / 518,84 µs pour V3 ranker brut. Le coût de la décision complète comprend un travail additionnel. [Mesures M5-E](matching-v3-m5-e.fr.md)

Exposition de mesures, médiane, p95, débit descriptif, CPU, allocations par appel et taille de fichier, mesures GC et tailles base/WAL avant/après dans les répétitions. Une taille WAL stable sur ce banc court n’équivaut pas à zéro écriture SQLite. Le protocole ne trace pas le nombre précis de statements, les attentes de locks, le CPU par étape, la mémoire résidente par tentative ni le débit concurrent soutenu. La publication transactionnelle et les accès disque ne sont pas chronométrés séparément. Matériel différent d’un Synology. Pas d’extrapolation de latence fournisseur, de contention ni de durée de traitement sur NAS.

## 8. Fournisseurs et budgets

**TÁR, collecte réelle reproduite le 11 décembre.** Le premier résultat FR et EN de `Tar` filtré sur 2022 est TMDB 817758, titre original `TÁR`, chaque locale annonçant 92 résultats en cinq pages. Le collecteur réserve six plans, deux locales × trois années, avant de paginer. Après les deux premières pages de 2022, V3 recalcule une borne minimale de 14 pages, supérieure à son plafond de 12. Il s'arrête sur `not_evaluable_search_budget` en utilisant exactement les deux réponses archivées. Le parcours de collecte V2 étend son plafond à 18, lit en plus les deux premières pages de 2021, puis s’arrête avec une borne de 22 pages. Les quatre transports réels du parcours V2 ont répondu HTTP 200 (médiane 14,7 ms, p95 98,8 ms hors temporisation). Le refus observé survient **avant** projection, ranking et image. Le bon titre est présent dès le premier transport et le diagnostic V2 local concorde. Un plan limité à 2022 aurait dix pages annoncées. Il manque la preuve que les rivaux hors année sont couverts ou écartables. La reprise en V3 est une mesure de lectures logiques sur capture, pas une mesure réseau V3 de deux nouveaux appels. Aucun label manuel n’a été injecté.


- **TMDB films.** Douze opérations de décision. La matérialisation a un compteur séparé de trois opérations pour l’identité acceptée. Une lecture logique peut inclure plusieurs transports, par exemple détails et crédits. Le compteur est unique comme objet, avec deux enveloppes. Drop sature la découverte. Annihilation dépense six alias sans gain dans l’ordre M5-A. Frankenstein et Normal illustrent pourquoi la présence d’un millésime ne suffit pas à justifier une procédure rapide. Une recherche filtrée par années ne couvre pas les candidats sans année. Les sondes, limites et pages doivent accompagner toute attestation.
- **FR et EN.** Dans M5-A, 9 couples sur 17 contenaient les mêmes ensembles d’ID. Les autres divergeaient. Des ID identiques peuvent également porter des titres différents. Conclusion limitée aux projections observées. Une locale ne peut pas être supprimée globalement. Mesurer le chemin témoin avant d’éviter une recherche réellement redondante.
- **TV.** Conserver l’enveloppe normale de 30, portée à 40 par la règle existante. The Americans établit l’utilité de réemployer une date déjà capturée sur un lien vérifié. Star Academy nécessite une vérification d’épisode, pas une comparaison entre date d’épisode et année de lancement de la série. L’ordre utile dépend de la portée de l’élément absent.
- **IGDB.** Une fenêtre exacte valide est systématiquement suivie du large dans le plan raccordé. Trois POST à froid pour une fenêtre exacte non vide, jusqu’à trois autres pour le large. Returnal coûte cinq POST sur les fenêtres archivées, contre deux pour le refus large V2. Durées échantillonnées de 2,93 s pour l’exact seul et 1,26 s pour le large seul. 4,19 s est leur somme, pas un aller-retour mesuré pour le plan combiné. La fixture positive mesure 5 → 8 transports observés, image et transport d’authentification simulés compris selon les handlers. Le nom exact sans relation ne suffit pas. Les fenêtres combinées et lossy restent refusées.
- **Ponctuation.** Mutualisation des graphies droites et typographiques si une apostrophe existe déjà dans la requête. Le mapping à partir d’une chaîne sans apostrophe reste un autre problème. Le constat Dont Fret justifie un contre-exemple de couverture et un essai ciblé, pas une règle d’insertion automatique.
- **Secours et quotas.** RAWG n’est pas raccordé à l’entrée isolée V3. Le statut local de quota vient de diagnostics persistés, sans mesure présente du fournisseur. Fanart et certains replis d’image V2 sont également absents de la matérialisation isolée. Avec une identité admissible et une image primaire indisponible, la disponibilité du poster se joue alors après la décision. Les ISBN et auteurs restent l’axe utile de l’élargissement imprimé Google Books → OpenLibrary. Les contrôles M6-C rejouent l’élargissement décidé selon le contrat V3.
- **Latences réelles historiques**, hors temporisation, médiane/p95 129/169 ms TMDB, 39/156 ms TVMaze, 480/764 ms IGDB catalogue M5-A. Ces mesures renseignent le risque d’appels supplémentaires. Le relevé TÁR ci-dessus est le seul rafraîchissement mesuré. Les handlers simulés ne fournissent aucune latence réseau réelle.

## 9. Ablations et interactions

Le banc éphémère reprend les mêmes entrées et APIs internes que `IdentificationRunner`. Une passe complète avant enrichissement sert de référence aux variantes décisionnelles. Les variantes adaptatives utilisent les réponses archivées. Les sept répétitions dont une chauffe fournissent une moyenne locale par entrée, avec allocations totales du processus, sans HTTP. Ces moyennes servent à comparer les modes du même banc. Elles n’ont pas la méthodologie du profil M5-E et incluent du bruit d’exécution. Le mode « saturé » substitue le résultat du ranker V2 au brut dans la même chaîne familiale. Ceci borne l’effet d’un score plafonné avec les particularités historiques du ranker, sans prétendre isoler mathématiquement l’arrondi. Le mode « sans requête hypothétique » enlève la requête concernée entière. Les modes à pool fixe ne mesurent pas la collection qui aurait résulté de requêtes différentes.

| Variante | Écart mesuré | Conséquence |
|---|---|---|
| Passe complète → adaptation | 2 décisions supplémentaires, de 6 à 8 bonnes identités sur 10 | Ghost Adventures et Black Mirror bénéficient des premières diffusions reliées déjà capturées. Aucun transport du rejeu. Pareil résultat sur les variantes de débit réseau non capturées, non évaluable. |
| Évaluations sans partage | 0 changement sur 77 | Sur la partie indépendante le médian d’allocation de ce banc passe d’environ 221 à 289 ko. Les vecteurs complets et leur ordre étaient déjà comparés en M5-E contre l’oracle JSON. |
| Sans voie exacte | 14 différences sur 77, 10/10 acceptations compatibles avec les labels indépendants au lieu de 6/10 au même stade | Parmi les différences, le jeu à édition inconnue, une relation non collectée et un homonyme incomplet passent à l’acceptation sur contre-épreuves. Crimson Desert est proposé. La voie exacte doit préserver ces blocages, même si certaines abstentions sur preuves annexes sont simplifiables. |
| Ranker brut seul | 22 décisions changent, 10/10 sur le corpus indépendant avant adaptation | Enlève ensemble voie exacte et famille. Les gains locaux ne permettent pas de retirer les deux couches, car hors population couverte le test peut accepter avec preuves intrinsèques insuffisantes. |
| Première requête seule | 2 décisions diffèrent sur 77 | Sur les mêmes pools, 252 et 767 atteignent plus tôt l’identité que la passe adaptative retrouve. La suppression de variantes change aussi les pools en réseau. Ce cas ne valide pas cette suppression. |
| Retrait des requêtes à année hypothétique | 4 décisions changent, 2 améliorations avant adaptation sur le corpus indépendant | Deux contre-épreuves TV à preuve suffisante perdent leur acceptation. Une hypothèse déjà corroborée et une hypothèse non discriminante ont des effets différents. |
| Sans premières diffusions de la passe | 3 décisions changent sur les références M4-G et aucune sur les 10 entrées indépendantes avant adaptation | Trois contre-épreuves TV démontrent une utilité conditionnelle. Tester la provenance et la même portée au lieu de compter des répétitions. |
| Référence adaptative sans historiques préchargés | 0 changement de décision sur 77 | Les archives modifiées seules peuvent offrir une récupération alternative des mêmes preuves. L’absence de différence sur ces saisies ne suffit pas pour retirer les historiques, dont les tests M5-D prouvent l’effet sur des rivaux datés et non datés. |
| Score plafonné/legacy | 1 décision change sur les 77, synthèse hors chemin de production | `synthetic-unknown-scoring` redevient ambigu. Aucun changement dans les dix labels à ce stade. Garder la distinction entre score d’affichage et ordre de preuve, sans assimiler meilleure marge à meilleure vérité. |
| Fenêtre IGDB exacte seule | Returnal présent, Ascension absent. 3 POST exacts au lieu de 5 exact+large sur les archives | Maintenir l’abstention tant que la portée des rivaux n’est pas attestée. 2 POST larges seuls donnent le même refus sur ce témoin. Coût exact net de 3 POST par rapport au large seul, bénéfice informatif sur l’ID, bénéfice de décision nul. |
| Alias et historiques films | Annihilation, six alias M5-A sans résolution. Plans M5-C remplacent une partie des lectures par des historiques, aucune résolution sur les quatre films. | Garder les appels utiles au rival courant. La simulation M5-C-03 requiert la réévaluation après un alias révélateur. Supprimer l’enrichissement systématique, garder la capacité et la limite. |
| Couverture, pagination, FR/EN | 9/17 couples de pages mêmes IDs, 8 différents. Test M6-C de saturation à 12 pages bloque l’image. | Ablation de locale ou de pagination non évaluable sans union et couverture du plan réellement envoyé. La réduction artificielle donnant un meilleur score est invalide. |
| Réponses réutilisées, cache et réutilisation | Huit répétitions par variant. Donneur qualifié, 0 opération logique et même fichier. Preuve effacée, 6 opérations de décision et 3 d’image, avec un transport observé car le client est chaud. Image absente, 0 opération de décision et 3 d’image, un transport observé et nouveau fichier. | Conserver en tant de chemin rapide attesté. Part réelle réutilisable non mesurée. Les données V2 historiques ne satisfont pas automatiquement la preuve V3. |

L’outil analytique joint couvre les décisions et coûts des variantes exécutées. Le contexte partagé, les optimisations de déduplication et la réutilisation de fichier reprennent les ablations ou vérifications ciblées M2-F, M5-E et M6-C. Les dimensions du vecteur et la hiérarchie sont composées. Retirer le vecteur entier tout en demandant à la politique familiale d’exiger des preuves change le contrat, pas uniquement son coût. Le gain propre à chaque dimension, le CPU du diagnostic gradué isolé, le coût d’un pool reconstitué sans variantes, le trafic d’une couverture ciblée et l’effet exact d’un changement de locale demeurent non évaluables. Aucun cumul arithmétique des gains conditionnels.

## 10. Intégrité, concurrence et stabilité

1 792 tests backend pertinents réussissent, zéro échec ni ignoré, sur la sélection matching, rétention, poster, parseur et routage. La sélection plus étroite a également réussi (139). Build Release de la solution réussi, zéro avertissement et zéro erreur. Les builds des runners et la vérification d’espaces du diff passent. Les suites M6-A/B/C réexécutent notamment tentative étrangère, attestations de qualification, révisions et correction manuelle, annulation pendant la matérialisation, échec SQLite, panne de stockage, idempotence, concurrence, rétention et suppression d’un poster partagé, vidage explicite, liens IMDb/TVDB, sources désactivées et retour au moteur par défaut. Les tests travaillent sur des répertoires isolés. L’observation historique ne réécrit pas les entités.

Le contrat `QualifiedV3Publication` lie l’identité et le contexte à une tentative. `PublishV3Async` valide avant matérialisation, utilise les verrous existants et revalide dans la transaction avant de commettre. Les garde-fous fichier et SQL évitent l’écrasement d’une identité établie. La protection des fichiers orphelins et la récupération bornée du staging appartiennent au contrat M6-A. Les tests de redémarrage recomposent les services sur la même base. Ils ne valident pas la restauration avec un ancien binaire β ou une lettre de migration descendante. Le passage par V2 dans le même binaire lit l’identité et les posters publiés par V3.

Les repères de fuite restent les clients publics validés, le sanitiseur d’erreurs, la restriction explicite des requêtes isolées et l’absence de données brutes dans le rapport. La qualification des tests ne constitue pas un audit de sécurité exhaustif, un test de charge ou une qualification récente du NAS. Aucun défaut critique d’intégrité n’a été reproduit. Les différences de statut et de traçage peuvent masquer un refus de route, une cible partagée et un verrou sous une seule issue terminale. Le code de publication V3 reste isolé de la composition par défaut.

## 11. Inventaire des mécanismes

| Mécanisme | Verdict | Justification ou preuve encore requise |
|---|---|---|
| Nettoyage M2-B et portée M2-D | CONSERVER | 12 corrections démontrées en M2 et stabilité sur 112 060 champs. |
| Fin de titre jeu et calendriers compacts | CORRIGER | Perte de Steam démontrée. Ajouter une règle de date compacte seulement après preuve de portée et contre-exemples. |
| Contexte partagé M2 et variantes | FUSIONNER | Passer l’interprétation existante dans les trois étapes V3, puis vérifier attributs, requêtes et isolement. |
| Qualifications temporelles | SIMPLIFIER | Traiter l’hypothèse comme élément contingent à corroborer. Éviter qu’un indice non discriminant annule une identification déjà indépendante. |
| Voie exacte et hiérarchie | CONSERVER | L’ablation enlève plusieurs blocages de sécurité de décision. Mutualiser la qualification du rival entre les étapes. |
| Score brut, affichage et marge | CONSERVER | Un écart synthétique discriminant, coût du ranking comparable, séparation sémantique utile. |
| Vecteur, provenance, P2 | CONSERVER | Attribution par requête et preuves intrinsèques vérifiables. Garder le partage d’évaluation et la déduplication M5-E. |
| Règles familiales | SIMPLIFIER | Examiner les exigences effectivement discriminantes, sur corpus disjoint avec jeux/TV/print. Un retrait complet n’est pas qualifié. |
| Projection graduée des contradictions | FUSIONNER | Surface actuellement diagnostique. Montrer les codes des vetos canoniques dans une projection unique avant de retirer la projection redondante. |
| Corroborations indépendantes | CONSERVER | Deux identités récupérées par adaptation, et contre-épreuves à provenance insuffisante. |
| Historiques et alias | SIMPLIFIER | Déclencher par identité rivale et preuve discriminante. Le plan global et les scores seuls ne tranchent pas les collisions d’année. |
| Enrichissement adaptatif et déduplication des réponses | CONSERVER | Deux gains, réévaluation des rivaux et tests sur budget restant. |
| Pagination et attestation | CONSERVER | Les troncatures et les fenêtres contradictoires restent refusées. |
| Collecte bilingue FR/EN et exact-first systématique | NON ÉVALUABLE | Ni la suppression d’une locale ni une couverture de relations moins chère ne sont démontrées sûres. L’exact-first IGDB systématique a un surcoût mesuré. |
| Writer, revalidation et révisions | CONSERVER | Identité étrangère, révision, concurrence et rollback vérifiés. |
| Refus global des cibles partagées | CORRIGER | Exposition potentielle de 22 manquants actifs. Rendre l’écriture release-only pour les partages compatibles, sous contre-épreuves. |
| Cache et réutilisation M6-B | CONSERVER | Zéro recherche quand une preuve versionnée et le poster sont transférables. Coût d’empreinte et taux de hit terrain non évalués. |
| Désaccords entre secours et stores V2/V3 | CORRIGER | RAWG et Fanart entraînent des pertes synthétiques de publication, miniatures et rétention à vérifier au même périmètre. |
| Duplication des statuts et diagnostics | SIMPLIFIER | Retourner une phase terminale exploitable avant ajout de métriques. Ne pas répéter des logs ou inventer un store. |

Aucun mécanisme d’intégrité n’est candidat à la suppression. Les calculs redondants d’interprétation et la deuxième projection des motifs sont les premiers candidats au retrait après vérification différentielle. Leur suppression n’a pas été exécutée.

## 12. Architecture minimale à éprouver

Une tentative immuable contient l’interprétation, le contexte de route, le budget et les preuves déjà obtenues. Une seule qualification d’identité caractérise candidat et rivaux à partir de ces observations. Une identité admissible issue d’une réutilisation locale vérifiée ou d’une collecte avec couverture établie peut aller au writer sans passage d’enrichissement. Les collisions déclenchent seulement les opérations capables de modifier les attestations de portée ou d’identité. Le même writer refuse toute preuve étrangère ou obsolète. Il matérialise l’identité qualifiée via les replis vérifiés compatibles, puis revalide références et fichiers. Le chemin de retour V2 garde la base et les posters lisibles.

Cette cible est une hypothèse de simplification. Un résultat exact dans une fenêtre bornée, même avec image, ne suffit pas à définir le chemin rapide. Les critères de qualification préalable sont la couverture attestée des rivaux et l’absence de veto. Le bénéfice doit être mesuré en posters servis et en appels par publication correcte, à état initial identique.

## 13. Plan priorisé et critères de décision

| ID | Priorité et mécanisme | Reproduction / portée | Correction minimale proposée et risque |
|---|---|---|---|
| M8-A-01 | P1, secours image non raccordé | `MaterializeIsolatedV3Async`, fixture Animation `Fallback.Movie.2001…`, image TMDB renvoie 503 et Fanart porte le même ID. V2 publie 200, V3 renvoie `material-unavailable`. 8/8 répétitions. | Réutiliser le sélecteur d’image existant sur l’identité déjà qualifiée. Garder les liens externes et la revalidation, risque d’image étrangère si le repli redevient une recherche. |
| M8-A-02 | P1, secours jeu non raccordé | `CollectIsolatedV3Async` et branche jeu V2, fixture IGDB vide et RAWG correct. V2 publie 123, V3 refuse la collecte. 8/8 répétitions. | Comparer un secours RAWG dans le budget et avec couverture/provenance propres. Jusqu’à qualification, garder le refus. Risque de reprendre une identité incompatible ou d’ignorer le quota. |
| M8-A-03 | P1, refus indiscriminé de la cible partagée | `ReleaseRepository.ValidateV3Publication`, test M8-A sur deux siblings compatibles et donneur valide, refus avant transport 8/8. 22/58 manquantes exposées, gain réel inconnu. | Writer release-only dans la même transaction, individuellement compatible et sans propagation. Risque d’intégrité élevé si la clause est simplement retirée. |
| M8-A-04 | P1, budgets et rivaux de films | `MovieYearSearchCollector`, `MovieEvidenceCollector`, budgets Drop, Normal et cinq lignes locales en échec de recherche. TÁR reproduit un plafond de 18 dépassé au quatrième transport V2 et un plafond de 12 dépassé à la deuxième lecture V3 sur capture. | Tester une couverture ciblée sur pools complets, conserver les candidats sans année et FR/EN tant que leur retrait n’est pas démontré. Risque d’acceptation due à une omission. |
| M8-A-05 | P1, Steam fait partie du titre | `TitleParser.Suffix`, `RxGamePlatform`, brut local 121928. Titre officiel tronqué avec `-RUNE`. | Exiger un contexte de suffixe technique pour retirer un nom de plateforme. Tester un vrai tag Steam et un titre finissant par le nom d’une plateforme. Risque de retenir un vrai marqueur technique. |
| M8-A-06 | P2, date compacte non projetée | `TitleParser.Episodes.FindAirDates`, brut local 78105. Aucune date et titre chargé, impact matching non qualifié. | Confirmer la convention sur plusieurs releases, la position du span et les contre-exemples numériques avant toute modification. |
| M8-A-07 | P1, surcoût exact + large IGDB | `ReadExactFirstMatchingCandidatesAsync` et `AttemptBudget`, Returnal et fixture positive. +3 POST observés localement et pas de décision meilleure sur Returnal. | Prouver d’abord que le plan restreint couvre éditions, alias et relations. Tester unités réservées contre transports. Risque de couverture déclarée à tort. |
| M8-A-08 | P2, hypothèse TV qui empêche une acceptation | `ExactIdentityPolicy`, Connasse accepte sans voie exacte, Star Academy conserve des rivaux structurellement inconnus. | Chercher un contre-exemple disjoint avant de rendre facultative la corroboration d’une hypothèse secondaire. Conserver contradiction qualifiée et rival plausible. |
| M8-A-09 | P2, interprétations et motifs redondants | `CaptureV3Publication`, `ExecuteIsolatedV3Async`, `AdjudicateAsync`, diagnostic gradué. Constructions séparées dans le code. Données de coût local limitées. | Réutiliser l’objet de tentative et mesurer l’allocation avant/après. Risque d’interprétation réutilisée avec mauvaise catégorie ou portée. |
| M8-A-10 | P2, mesure de disponibilité et phase terminale | Le statut isolé V3 regroupe plusieurs refus et V2 n’expose pas l’identité via son wrapper. Une relance à chaud peut retourner « refused » avec fichier existant. | Faire remonter la phase et vérifier le fichier réellement servi dans le banc de qualification. Risque faible de compatibilité en gardant les sorties internes. |

**Réponses de sortie.** V3 parse mieux que le parseur historique sur les anomalies M2 démontrées, et partage ce bénéfice avec V2 actuel. V3 ne matche pas mieux sur le corpus indépendant couvert et perd deux publications dans les scénarios synthétiques de secours. V3 est plus rapide sur certaines fixtures locales, comparable sur le ranker de même périmètre et plus coûteuse en transports sur la fixture IGDB. Sa performance réelle globale et sur NAS demeure non évaluée. On peut viser le retrait des constructions de contexte et projections diagnostiques redondantes après une vérification d’équivalence. Il faut simplifier la gestion des hypothèses et des enrichissements ciblés, sans toucher aux vetos. Avant activation, rétablir les garanties de disponibilité, qualifier le traitement sûr des cibles partagées et mesurer sur des pools et posters de releases réelles disjointes, avec une copie bêta représentative.

Aucun P0 démontré. Aucun changement du moteur actif, du writer, du schéma ou des budgets, aucune écriture de base active, aucun rematching, commit, push ni activation V3. Les travaux M8-B/C restent hors de ce lot.

## 14. Témoin série pour la simplification M8-C4

La release réelle **135504**, `H.iNTEGRALE.FRENCH.576p.DVDRip.x264-SLM`, est entrée après les snapshots M8-A et M8-C1. La ligne consultée en lecture seule et le rejeu du parseur concordent. Le titre propre est **H**, le type est **série**, et la requête primaire unique est `H`, sans année, saison, épisode ni date de diffusion. L’œuvre attendue est **H (1998)**. Le millésime appartient au résultat attendu, avec une année de requête qui reste absente. La recherche manuelle signalée présente plusieurs résultats approximatifs et un exact visible. La couverture et les IDs de cette recherche restent à établir.

**Échec automatique vérifié.** La tentative du 11 décembre 2026 à 14 h 15 min 36 s (Paris) a enregistré `v2:collection:coverage_insufficient:not_evaluable_search_budget`, sans identité ni poster. Le parcours retourne ce motif à l’étape de collecte des pages, avant projection, classement et enrichissement. Les pages de la tentative et le nombre requis ne sont pas disponibles. Le diagnostic établit une insuffisance de couverture dans le budget, sans permettre de compter les homonymes réels.

**Contrat cible.** Une fenêtre pertinente et complète doit permettre l’admission directe lorsque les titres vérifiés désignent une seule identité exacte de type compatible et qu’aucune contradiction n’existe. Le nombre de caractères du titre ne déclenche à lui seul aucune exigence d’année, de corroboration secondaire ou d’enrichissement. La couverture doit inclure les rivaux exacts pertinents. Une correspondance visible dans une page partielle laisse la décision en abstention.

Le [jeu de rejeu M8-C4](../tools/parser-benchmark/fixtures/m8-c4-h.json) conserve l’observation réelle et huit cas de décision contrôlés avec des IDs de fixture. Il sépare le motif automatique observé de la décision actuelle sur un pool complet supposé. Le runner rejoue les huit cas hors ligne.

| Cas contrôlé | Voie exacte actuelle | Contrat M8-C4 |
|---|---|---|
| Un exact compatible parmi des approximatifs | `exact-evidence-unresolved-or-contradicted` | Admettre directement |
| Observations dupliquées d’un même ID exact | `exact-evidence-unresolved-or-contradicted` | Admettre cette seule identité |
| Deux séries exactes de même année, d’années différentes, ou avec une année fournisseur absente | `plausible-identity-collision` dans les trois cas | S’abstenir |
| Une série exacte et un film exact | `exact-evidence-unresolved-or-contradicted` | Admettre la série compatible |
| Exact visible avec couverture incomplète | `incomplete-candidate-coverage` | S’abstenir |
| Même ID exact avec deux années fournisseur contradictoires | `conflicting-provider-records` | S’abstenir |

Sur le pool contrôlé complet à exact unique, la voie exacte actuelle exige encore un appui indépendant ou structurel pour une série sans année. Cette seconde limite a été reproduite en rejeu et reste distincte de l’arrêt de collecte de la release réelle. Le lot films M8-C1 et le moteur actif restent inchangés. Aucun appel fournisseur ni rematching effectué pour ce témoin.
