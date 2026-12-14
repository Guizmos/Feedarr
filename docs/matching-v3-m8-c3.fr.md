# Feedarr — M8-C3, marqueurs intercalés dans le suffixe vidéo

`NTFLX` rejoint les marqueurs de service du lexer vidéo, au même emplacement que `NF`. Il relie la résolution au bloc WEB. La source projetée reste `WEB`. Un `NTFLX` situé dans le titre d’une œuvre reste dans ce titre.

Le témoin réel 138006 est intégré au [corpus M8-C3](../tools/parser-benchmark/fixtures/m8-c3-ntflx.json) et à la préparation des futurs corpus comparatifs. Le test exige une seule requête primaire, avec une année issue du parseur. Le suffixe du groupe suit la convention existante, qui conserve `.FRENCH` ici.

| Champ | Avant | Avec NTFLX |
|---|---|---|
| Titre propre | `Detrompez-vous 2007 TRUEFRENCH 1080p NTFLX` | `Detrompez-vous` |
| Année | Absente | 2007 |
| Résolution | Absente | 1080p |
| Source | Absente | WEB |
| Codec | x264 | x264 |
| Groupe | `STORiES.FRENCH` | `STORiES.FRENCH` |
| Requête primaire | `Detrompez-vous 2007 TRUEFRENCH 1080p NTFLX`, sans année | `Detrompez-vous`, année parsée 2007 |

## Fréquence observée

Sur la copie SQLite déjà figée pour la validation continue, **5 051 releases vidéo** couvrent **4 677 bruts distincts**. Le contrôle recherche une résolution suivie d’un intervalle de un à trois mots alphanumériques, d’une source vidéo reconnue par le détecteur et d’un codec dans les 100 caractères suivants. Pour les 792 intervalles candidats, il compare le parseur d’origine avec un rejeu contrefactuel qui retire seulement l’intervalle. Une récupération exige une résolution perdue dans l’original, puis la résolution attendue, une source et un codec après retrait. Le retrait sert de test causal local. Il ne valide pas à lui seul tous les champs du titre ou la nature de chaque mot.

**10 releases**, avec 10 bruts distincts, répondent à ce critère, soit **0,20 %** du corpus vidéo et **1,26 %** des intervalles inspectés. Les marqueurs en cause observés sont `ATVP` (4 releases), `DS4K` (2), puis `NTFLX`, `ONF`, `RMCPLUS` et `Viki` (1 chacun). Certains intervalles incluent également des flags ou des langues déjà connus. Ce taux est borné au motif inspecté. Il exclut notamment les ruptures situées après la source ou après le codec. L’ajout de NTFLX change une seule projection sur les 5 051 releases.

## Correction contextuelle préparée

Le prototype privé utilise les points de raccordement existants du lexer. Il exige une résolution explicite précédée d’un indice de suffixe (année détectable ou langue déjà lexée), un seul fragment non reconnu de 3 à 8 caractères en majuscules ou chiffres, une source WEB et un codec vidéo déjà relié à cette source. Les autres éléments de l’intervalle doivent être des tokens techniques reconnus. Le fragment ne fournit aucun champ de métadonnée.

Sur le même corpus après l’ajout de NTFLX, le prototype récupère **8 des 9 ruptures restantes**, dont deux titres et années de films ou d’animations qui débordaient dans le suffixe. Les six autres récupérations améliorent la résolution ou la source. Il laisse le marqueur mixte `Viki` en l’état. Le diff du prototype ne touche aucune autre release du snapshot. Six contre-épreuves, dont un titre portant NTFLX, une source non-WEB, un codec vidéo absent et plusieurs fragments inconnus, conservent leurs projections. La règle reste expérimentale. Son application à des titres naturellement ambigus mérite une qualification distincte.

**Validation.** 229 tests ciblés réussis. Les entrées, mesures, variantes et résultats du prototype sont conservés sous `tools/parser-benchmark/local/m8-c3/`. Aucun changement du schéma ni ajout de vocabulaire dynamique ou de mécanisme d’apprentissage. Aucun appel fournisseur, changement en base active, commit ou push.

## Observations relevées dans les requêtes du benchmark continu

| Release | Requête observée | Qualification |
|---|---|---|
| 138006 · Détrompez-vous | M6-C envoie `Detrompez-vous 2007 TRUEFRENCH 1080p NTFLX`, sans année. La V3 actuelle envoie `Detrompez-vous`, avec 2007. | Contre-épreuve réelle du changement NTFLX déjà intégré. |
| 134862 · Zootopia 2 | `Zootopia 2 2025 MULTi VF2 WiTH AD`, sans année. | Le suffixe d’audiodescription laisse l’année et des marqueurs dans le titre. L’œuvre documentée est *Zootopia 2* (2025). [Disney](https://movies.disney.com/zootopia-2) |
| 135525 · 80 for Brady | `80 For Brady 2023 MULTi WiTH`, sans année. | Contre-épreuve voisine avec `WiTH.TRUEFRENCH`. Le nombre 80 appartient au titre, 2023 à l’année de l’œuvre. [Paramount](https://www.paramountpictures.com/movies/80-for-brady) |
| 138009 et 138411 · 12 12 12 | Le parseur conserve `12 12 12 2026`, mais l’unique requête devient `12`. | Troncature dans la génération des requêtes. Les deux variantes sans 2026, 135510 et 135710, conservent `12 12 12`. La série a pour titre officiel `12 12 12` et date de 2026. [Apple TV](https://www.apple.com/tv-pr/originals/12-12-12/) |
| 128531 · 65 | `65`, année 2023. | Contrôle d’un titre numérique entier. Une correction contextuelle devra conserver cette requête. |

Ces observations proviennent des requêtes générées sur les mêmes bruts figés. Aucun changement de parsing ou de génération de requêtes dans ce lot de couverture.

## Tolérance contextuelle intégrée

Le lexer vidéo autorise un seul fragment alphanumérique de 3 à 8 caractères et de forme acronymique. Après une résolution explicite, il faut un indice antérieur (année ou langue), une source reconnue et un codec vidéo relié à cette source. Avant la résolution, la tolérance s’applique uniquement à un fragment situé entre une langue accolée au millésime et des marqueurs de langue ou d’audiodescription connectés à un bloc vidéo complet. Les deux positions ne se cumulent pas. Le fragment ajouté au flux n’est ni une ancre, ni une source, ni un codec. Le test `BLURAY7` entre `1080p` et `WEB x264` vérifie notamment que le mot ne transforme pas la source en BluRay. Le chemin PC conserve son lexer et sa détection de suffixe.

### Rejeu exact des champs et des requêtes

Le même corpus a été soumis au parser et au générateur de requêtes, avec la qualification temporelle et sans protection issue d’une association. La référence avant changement inclut déjà NTFLX. Les 8 901 occurrences comprennent les deux exports M2 complets et le corpus continu.

| Corpus | Occurrences | Releases avec champs modifiés | Releases avec requêtes modifiées |
|---|---:|---:|---:|
| Continu | 281 | 2 | 2 |
| M2 du 1er décembre | 4 210 | 0 | 0 |
| M2 du 3 décembre | 4 410 | 0 | 0 |

Les deux différences ont été examinées. `Zootopia 2` retrouve 2025 et `80 For Brady` retrouve 2023. Dans les deux cas, `WiTH` séparait deux morceaux déjà reconnaissables du suffixe de langue. La frontière rejoint désormais la chaîne complète. Les autres champs projetés de ces deux releases restent identiques. Les titres propres et années corrigés se répercutent dans la requête primaire. Détrompez-vous, `65`, les groupes et structures épisodiques conservent leurs sorties. La troncature de la requête de la variante datée `12 12 12.2026` est antérieure et reste distincte de ce changement. Une contre-épreuve épisodique avec fragment inconnu préserve `12 12 12`, S01E06 et la requête numérique complète lorsque le brut porte cette structure sans millésime.

### Fréquence et revue de la copie locale élargie

Le rejeu complémentaire des 5 051 releases vidéo de la copie figée donne **10 projections modifiées**. Les deux témoins `WiTH` recoupent le corpus continu, soit **5 formes de marqueur sur 10 releases et 7 œuvres distinctes**, après déduplication par œuvre et revue des titres. Les huit autres effets correspondent aux ruptures résolution–source déjà identifiées dans le prototype. `NTFLX` est reconnu par le vocabulaire en amont et ne compte pas comme inconnu toléré. `Viki` reste hors de la forme acronymique couverte.

| Marqueur | Releases | Œuvres | Champs modifiés par rapport à la référence |
|---|---:|---|---|
| `RMCPLUS` | 1 | C’est votre argent | Résolution et source |
| `ONF` | 1 | L’autre père Noël | Titre, année, résolution et source |
| `ATVP` | 4 | Where’s Wanda?, Stick | Résolution, source sur les trois variantes de Where’s Wanda? |
| `DS4K` | 2 | Wildwood, Stick | Résolution, titre et année pour Wildwood |
| `WiTH` | 2 | Zootopia 2, 80 For Brady | Titre et année |

La revue des dix différences ne relève aucune troncature injustifiée. Les épisodes, saisons et groupes observés dans ces différences sont conservés.

### Mesures et contrôles

| .NET 10 Arm64, 26 703 analyses mesurées | Avant | Après |
|---|---:|---:|
| CPU total de la boucle | 3 422 ms | 3 514 ms |
| Temps mural de la boucle | 2 890 ms | 2 962 ms |
| Médiane du parsing | 59,4 µs | 61,6 µs |
| P95 du parsing | 178,2 µs | 183,9 µs |
| Octets alloués par le parsing, cumul | 2 233 527 360 | 2 236 190 936 |

Deux passages d’échauffement et trois mesures par occurrence, dans des processus séparés. Le CPU de boucle inclut les contrôles de déterminisme du runner. Sur cette mesure, le CPU progresse de 2,7 % et les allocations de 0,12 %. Ce relevé local ne permet pas de généraliser la variation de durée.

**241 tests ciblés réussis.** Les comparaisons complètes, les sorties de requêtes et la revue par release sont conservées sous `tools/parser-benchmark/local/m8-c3/contextual/`. Aucun appel fournisseur, aucune évolution de configuration, de SQLite ou d’interface, aucun commit ni push.

## Enrichissement du vocabulaire statique

Le point de départ inclut NTFLX et la tolérance contextuelle précédente. La comparaison porte sur les règles exécutées et leurs exemples. Les ajouts utilisent les normalisations et les conditions propres à Feedarr. Aucun moteur, dictionnaire complet ou fixture amont n’a été repris.

| Projet et révision | Règles et fixtures examinées | Licence |
|---|---|---|
| GuessIt `4507d1c` | Sources, audio, services, tailles d’écran et langues. HD DVD est une source distincte et TrueHD accepte plusieurs graphies. [Règles](https://github.com/guessit-io/guessit/tree/4507d1c/guessit/rules/properties) · [Fixtures](https://github.com/guessit-io/guessit/tree/4507d1c/guessit/test/rules) | LGPL-3.0 |
| PTT `88429bb` | Règles de qualité, services, éditions et langues. Les fixtures attestent notamment SAT-Rip. [Règles](https://github.com/dreulavelle/PTT/blob/88429bb/PTT/handlers.py) · [Fixtures](https://github.com/dreulavelle/PTT/tree/88429bb/tests) | MIT |
| Sonarr `5c6c271` | Regex qualité/langue et cas épisodiques, notamment WEB, DSR et les marqueurs de réédition. [Règles](https://github.com/Sonarr/Sonarr/tree/5c6c271/src/NzbDrone.Core/Parser) · [Fixtures](https://github.com/Sonarr/Sonarr/tree/5c6c271/src/NzbDrone.Core.Test/ParserTests) | GPL-3.0 |
| Radarr `141086f` | Regex de source, de rip, de disque et de langue, confrontées aux fixtures films. [Règles](https://github.com/Radarr/Radarr/tree/141086f/src/NzbDrone.Core/Parser) · [Fixtures](https://github.com/Radarr/Radarr/tree/141086f/src/NzbDrone.Core.Test/ParserTests) | GPL-3.0 |
| TRaSH Guides `f0d5fd5` | Spécifications de formats personnalisés et contrôles de source. Viki et Apple TV Plus sont des indices liés à la provenance WEB, avec des contraintes distinctes. [Formats](https://github.com/TRaSH-Guides/Guides/tree/f0d5fd5/docs/json/radarr/cf) · [Contrôles](https://github.com/TRaSH-Guides/Guides/tree/f0d5fd5/tests) | MIT |
| Viren070 parse-torrent-title, devenu AIOStreams/release-parser, `d5a0b99` | WEBCap distinct, audio, résolutions, éditions, épisodes et services. La fixture Crave démontre l’ambiguïté d’un nom de service dans le titre. [Règles](https://github.com/AIOStreams/release-parser/blob/d5a0b99/src/handlers.ts) · [Fixtures](https://github.com/AIOStreams/release-parser/tree/d5a0b99/src/__tests__) | MIT |

| Famille | Déjà couvert | Ajout ou décision |
|---|---|---|
| Sources vidéo | WEB, WEB-DL, WEBRip, HDTV, BluRay, BDRip, BRRip, DVDRip | Les graphies séparées de BluRay, BDRip, BRRip et DVDRip partagent leur projection existante. HDDVDRip, WEBCap et SATRip conservent une source distincte. La graphie `HD.DVDRip` conserve DVDRip. Les familles DSR, CAM, télécinéma et screener restent hors de cet ajout, faute de cas locaux qualifiants et de contre-épreuves suffisantes sur leurs variantes courtes. |
| Plateformes | NTFLX, NF, AMZN, DSNP, ATV, M6P, TF1P, ADN, CNLP, etc. | Viki, ATVP, PMTP, RMCPLUS et ONF passent par le pont WEB existant, entre résolution et source WEB reliée à un codec vidéo. Ces noms ne fournissent aucune source eux-mêmes. MAX, Crave et les extensions génériques d’IT restent écartés comme ancres, vu leur ambiguïté dans les titres. |
| Résolutions et profils | Les tailles numériques telles que 540p et 576i passent déjà par la règle générique. Light, HDR10+, Dolby Vision, bits et canaux disposent déjà de règles. | Aucune entrée numérique redondante. Les profils ou canaux absents du brut ne sont pas déduits. |
| Codecs et audio en vidéo | AVC, HEVC, AV1, MPEG2, Dolby Digital, DTS et ses suffixes, AAC, TrueHD, Atmos, PCM, FLAC | Les variantes composées True HD et Dolby Atmos rejoignent les tokens audio existants. La projection vidéo n’infère aucun codec à partir d’un profil audio. Le doublon MPEG2 est supprimé. |
| Langues, éditions, distribution et groupes | VFF, VFQ, VFI, VOSTFR, TrueFrench, Dual, Multi, REMUX, Repack et règles par catégorie pour éditions/groupes | VOSFR et VOSTF, avec MULTiSUBS éventuel, ne qualifient qu’un bloc de sous-titres daté devant un suffixe vidéo riche. READNFO doit accompagner une langue, un millésime et un suffixe avec source et codec. AD, BDMV et les noms de groupes ne deviennent pas des ancres générales. Open Matte reste soumis à la politique d’édition. |
| Jeux PC | Steam, GOG, Epic, Windows/Linux, architecture, versions, builds, mises à jour, accès anticipé, éditions, DLC et groupes de distribution | Suppression d’une branche Multi déjà couverte. Les packs de textures, noms d’extensions et formulations de mise à jour observés ont une portée potentiellement éditoriale. Aucune suppression supplémentaire dans ces titres. |
| Audio, livres et BD | Adaptateurs et politiques séparés pour titres, artistes, auteurs, volumes et formats | Aucune release de ces catégories dans les exports locaux rejoués. Vérification par les tests existants et aucune extension des règles vidéo à ces catégories. |

### Rejeu et revue des différences

Le runner a rejoué 14 286 occurrences, dont les 5 385 lignes de la copie SQLite figée, 4 210 + 4 410 occurrences M2 et les 281 du corpus continu. Les autres fichiers `corpus.json` locaux ne fournissent aucun couple brut/catégorie supplémentaire. Les comparaisons portent sur tous les champs `ParsedTitle`, la preuve temporelle et les propositions exactes du générateur de requêtes à état vide.

| Corpus | Occurrences | Champs modifiés | Requêtes modifiées |
|---|---:|---:|---:|
| Copie SQLite | 5 385 | 8 | 7 |
| M2 du 1er décembre | 4 210 | 1 | 1 |
| M2 du 3 décembre | 4 410 | 2 | 2 |
| Continu | 281 | 0 | 0 |

Les différences couvrent sept bruts distincts et cinq œuvres. Les deux copies SQLite de la même release de Tombe du ciel sont comptées comme deux lignes. Chaque différence a été relue.

| Œuvre et lignes SQLite | Effet observé |
|---|---|
| The Eyes · 29759 | Récupère le titre et 2026 à travers VOSFR/MULTiSUBS. Requête corrigée. |
| La Grève · 102105 | Récupère le titre et 1925 à travers VOSTF. Requête corrigée. |
| American Me · 39121 | Récupère le titre, 1992 et la source HDDVDRip explicitement présente. Requête corrigée. |
| Tombe du ciel · 107916, 108061, 108225, 135051 | Récupère le titre et 2026 sur les trois graphies READNFO avec langue, dont les variantes AD. Requêtes corrigées. |
| Trot Lovers · 122947 | Récupère le 1080p. L’hypothèse temporelle autour de 2014, la saison et la requête restent identiques. |

Les contre-épreuves couvrent Viki, READNFO et VOSTF lorsqu’ils appartiennent au titre, ainsi que l’ambiguïté HD/DVDRip. Le rejeu ne relève aucune troncature supplémentaire. Les écarts, les sorties intégrales et les journaux sont conservés dans le dossier privé ignoré par Git `tools/parser-benchmark/local/m8-c3/vocabulary/`.

### Performances et tests

| .NET 10.0.15 Arm64, 42 858 analyses mesurées | Avant | Après |
|---|---:|---:|
| Médiane du parsing | 41,7 µs | 42,7 µs |
| P95 du parsing | 85,5 µs | 84,4 µs |
| Allocations du parsing, cumul | 3 478 127 904 octets | 3 608 369 768 octets |
| CPU de la boucle | 3 435 ms | 3 432 ms |
| Temps mural de la boucle | 2 873 ms | 2 916 ms |

Le runner effectue deux passages d’échauffement et trois mesures par occurrence en processus séparés. Les allocations augmentent de 3,74 %. La médiane progresse de 1,0 µs sur ce relevé local. Le CPU de boucle inclut aussi le contrôle de déterminisme.

Le filtre large parsing et requêtes passe de 838 réussites sur 845 à 851 sur 858. Les sept échecs de `TitleParserSecondPassTests.OtherCategoriesKeepEditionWordsAndNumbers` pour GER se reproduisent à l’identique sur la référence avant modification. Les treize nouveaux cas passent. Dix occurrences changent aussi de preuve temporelle, en cohérence avec les dix années et requêtes récupérées.

Aucun appel à un fournisseur de métadonnées ni écriture en base active. Aucun commit ni push.

## Finalisation des anomalies résiduelles

- **Titres numériques datés.** La lecture TV privilégiait l’interprétation émission et lisait les deux derniers « 12 » suivis de 2026 comme le 12 décembre 2026. Quand cette lecture laisse un préfixe numérique et qu’une lecture épisodique conserve le titre numérique complet, la génération reprend cette dernière. Elle garde le titre brut interprété `12 12 12 2026` en requête principale et propose `12 12 12` avec 2026 hypothétique. Saisons et épisodes restent disponibles pour la vérification.
- **Steam dans un titre de jeu.** Un nom de boutique suivi d’une signature de distribution ne suffit plus à couper le titre. Il peut toujours qualifier un suffixe avec une preuve adjacente de version, build, plateforme ou langue. Les signatures explicites au format `-GOG` gardent leur comportement. Le brut Professor Layton conserve Steam dans le titre et la requête.
- **Dates compactes.** La lecture émission exige un millésime concordant juste avant la date, une date calendaire valide et un suffixe qualifié par la résolution et le codec vidéo. La lecture série exige un marqueur d’épisode et un suffixe qualifié par la source et le codec vidéo. Les dates concurrentes dans la portée d’un épisode restent ambiguës. La Fureur retrouve le titre et une date de diffusion sans filtre d’année originale dans la requête.
- **GER.** Le pont générique des acronymes absorbait `GER` via la résolution, même lorsque la règle film dédiée ne l’avait pas qualifié. Ce marqueur passe de nouveau uniquement par cette règle spécialisée. Les sept tests historiques réussissent avec leurs assertions d’origine.

La référence cumulative est la copie M6-C de l’outil de rejeu. Sur les fichiers du parseur, elle diffère de la première copie M8-C3 uniquement par l’absence de NTFLX. Les requêtes sont comparées à état de matching vide. Les résultats privés se trouvent sous `tools/parser-benchmark/local/m8-c3/finalization/`.

### Rejeu cumulé

| Corpus | Occurrences | Champs `ParsedTitle` modifiés | Qualifications temporelles modifiées | Requêtes modifiées |
|---|---:|---:|---:|---:|
| Copie SQLite | 5 385 | 20 | 12 | 21 |
| M2 du 1er décembre | 4 210 | 2 | 2 | 7 |
| M2 du 3 décembre | 4 410 | 3 | 3 | 4 |
| Continu | 281 | 3 | 3 | 5 |
| Témoin M8-A hors de ces exports | 1 | 1 | 1 | 1 |
| Bruts distincts supplémentaires des copies M8-A et M8-C1 | 680 | 1 | 1 | 1 |
| **Total** | **14 967** | **30** | **22** | **39** |

Les 46 lignes différentes représentent 35 bruts distincts. Le supplément historique ajoute Belle de jour, dont le titre, le 1080p et l’année 1967 sont récupérés grâce au raccordement contextuel déjà validé. Les 16 changements de requête sans changement de projection stockable concernent les variantes de `12 12 12.2026`. Les éditions et les groupes restent identiques. Les qualifications du 28 novembre et du 5 décembre pour La Fureur passent par la même règle. Les revues par release sont dans `changes.csv` et `historical-supplement/changes.csv`. Les tests ciblés passent **874 sur 874**.

### Performances cumulées

| .NET 10.0.15 Arm64, 42 861 analyses mesurées | Avant M8-C3 | Après |
|---|---:|---:|
| Médiane du parsing | 43,1 µs | 43,3 µs |
| P95 du parsing | 89,2 µs | 99,4 µs |
| Allocations du parsing, cumul | 3 472 632 408 octets | 3 614 751 000 octets |
| CPU de la boucle | 3 561 ms | 3 617 ms |
| Temps mural de la boucle | 2 974 ms | 3 003 ms |

Mesure séquentielle hors rejeu HTTP sur les 14 287 occurrences du corpus principal, deux échauffements et trois mesures par occurrence. Le p95 augmente de 11,4 % et les allocations de 4,1 % sur cette mesure. Le supplément historique est comparé séparément.

### Rejeu continu à archive HTTP fermée

Le corpus de 281 releases et les 1 610 corps HTTP précédemment archivés ont été réutilisés. Les parcours couverts comptent les décisions et abstentions qui ont pu être rejouées avec les réponses nécessaires. Les preuves d’identité indépendantes restent limitées aux références existantes.

| Parcours | Couverts | Arrêts faute de capture | Blocages HTTP déjà archivés | Posters publiés en rejeu |
|---|---:|---:|---:|---:|
| V2 actuelle | 278/281 | 2 | 1 | 242 |
| V3 M6-C | 281/281 | 0 | 0 | 80 |
| V3 après M8-C3 | 277/281 | 4 | 0 | 84 |

L’intersection couverte compte 276 releases. Le transport simulé a servi 1 761 accès V2, 1 851 V3 M6-C et 1 460 V3 après M8-C3, tentatives incomplètes incluses. Les sorties et le CSV complet par release sont dans `continuous-verified/`. Les trois premières requêtes manquantes sont les suivantes. Elles ne démontrent ni une indisponibilité du fournisseur ni une erreur d’identité. Les pages ou détails éventuellement nécessaires après ces réponses ne sont pas encore observables.

| Endpoint TMDB, GET, `fr-FR`, page 1, `include_adult=false` | Paramètres distinctifs | Releases et parcours arrêtés |
|---|---|---|
| `/3/search/movie` | `query=80%20For%20Brady&primary_release_year=2023` | 135525, V2 et V3 |
| `/3/search/movie` | `query=Zootopia%202`, sans filtre d’année | 134862, V3 |
| `/3/search/tv` | `query=12%2012%2012%202026`, sans filtre d’année | 138009, V2 et V3. 138411, V3. |

Ni Professor Layton ni La Fureur ne figurent dans les 281 entrées. Le rejeu de parsing établit leur correction. Le benchmark HTTP ne qualifie pas leurs nouvelles associations. Aucun appel réseau, rematching, changement de la base active, commit ou push.

## Clôture et référence figée

La collecte ciblée a ajouté **15 réponses HTTP uniques**, toutes en 200. Aux trois clés initiales se sont ajoutées leurs variantes `en-US`, les recherches de 80 For Brady sur les deux années adjacentes, ses détails, son générique, sa liste d’images et deux corps d’affiche. Les requêtes déjà archivées ont été réutilisées. Les réponses et leurs empreintes sont conservées dans le dossier privé `tools/parser-benchmark/local/m8-c3/closure/`.

| Témoin | Résultat du rejeu après complément |
|---|---|
| 80 For Brady · 135525 | Publication en stockage temporaire dans V2 et V3, identité TMDB 942922. |
| Zootopia 2 · 134862 | V2 publie. V3 s’abstient avec `proof-unavailable-or-attempt-exhausted`. |
| 12 12 12 · 138009 et 138411 | V3 s’abstient sur les deux variantes avec `not_evaluable_search_budget`. Les réponses nécessaires au parcours exécuté sont archivées. |

Le p95 cumulé passe de 89,2 à 99,4 µs et les allocations de 3 472 632 408 à 3 614 751 000 octets sur 42 861 analyses. Les mesures, leurs empreintes et le corpus principal sont conservés dans `closure/parser-performance/` pour M8-C6. Les 33 tests de non-régression audio, livres et BD passent. Le code de parsing et les politiques de matching sont restés inchangés durant cette clôture.

Le benchmark final a rejoué les **281 releases** dans chaque moteur à partir de **1 625 corps archivés**. Il ne reste aucune clé HTTP manquante sur les parcours exécutés. Le blocage fournisseur jeu déjà archivé en V2 demeure couvert par l’archive et empêche de compter ce parcours parmi les parcours complets.

| Parcours | Complets | Posters publiés en rejeu | Accès au transport simulé |
|---|---:|---:|---:|
| V2 actuelle | 280/281 | 243 | 1 773 |
| V3 M6-C | 281/281 | 80 | 1 851 |
| V3 M8-C3 | 281/281 | 85 | 1 471 |

La référence privée réutilisable se trouve dans `closure/frozen-inputs/`. Le corpus, les réponses fractionnées pour le runner, les références de vérification et les empreintes sont conservés avec le CSV et le manifeste dans `closure/reference/`. Les abstentions observées restent des cas d’évaluation pour M8-C2 et M8-C4. Le rejeu final exécute zéro transport réseau et publie uniquement dans le stockage temporaire de l’outil.
