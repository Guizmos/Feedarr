# Matching V3 — M6-C, intégration et réversibilité

`dev` et la référence distante ont été vérifiées à `ab89f4b821f07dab04935c5828e9e4ea10c85360`. Ce commit contient M6-B et sa contre-revue. La CI du push a réussi. [CI M6-B](https://github.com/Guizmos/Feedarr/actions/runs/48753450120)

## Chaîne retenue

L’orchestrateur existant expose une entrée **interne** de qualification isolée. Sa sélection vaut V2 par défaut et délègue à `FetchPosterAsync`. V3 exige en plus un opt-in de composition interne, posé par le banc de tests. Aucun endpoint, paramètre applicatif, job ou chemin de production ne l’active.

| Étape | Contrat relié |
| --- | --- |
| Titre et routage | `CaptureV3Publication` fige l’état de la release. Le parseur, les contextes spécialisés et la qualification M2-D préparent les requêtes. Les cas protégés, sans route, sans requête ou avec requête inacceptable s’arrêtent avant la collecte. |
| Réutilisation | M6-B est consulté avant le réseau. Une image attestée est attachée par le writer existant. Une identité locale recevable avec une image absente, corrompue ou un localisateur périmé bloque une nouvelle recherche. Pour TMDB et TVMaze, la tentative peut recharger détails et image directement par l’ID qualifié. |
| Collecte | Films via `MovieEvidenceCollector` et les fenêtres TMDB, programmes via la pagination et `TelevisionCandidates`, jeux via la voie IGDB exacte puis large, anime via Jikan, audio via TheAudioDB/MusicBrainz, livres via Google Books/OpenLibrary, BD via Comic Vine. La collecte vérifie les réponses, namespaces, fenêtres et scopes avec les collecteurs et adaptateurs existants. |
| Qualification | Les observations de recherche et de programme restent rattachées à leurs identités. L’adaptation reprend les historiques d’origine, les premières diffusions et les opérations disponibles de collecte. La qualification appelle le ranker, la voie exacte, les politiques par famille et l’exécuteur M5-D existants. Le jeton M6-A est produit seulement après admission. Une erreur de collecte ou une couverture insuffisante ne fournit pas de pool admissible au writer. |
| Matérialisation | TMDB et TVMaze relisent la fiche du seul ID accepté par les clients qui vérifient son propriétaire. Les autres familles partent du matériel de cet ID dans les observations validées. Des observations d’image divergentes ou des identifiants secondaires contradictoires bloquent la publication. La projection TVMaze et la projection Jikan sont mutualisées avec V2. |
| Publication | Le writer M6-A vérifie la tentative et revalide le snapshot dans sa transaction. Une réparation d’image locale revalide aussi la preuve et la sélection du donneur M6-B dans la transaction. Elle écrit un nouveau fichier et garde la provenance de réutilisation, sans réécrire le donneur. Les échecs et annulations avant commit conservent les protections M6-A. |

L’attestation de couverture vient des collecteurs reliés à la tentative, avec conservation du propriétaire et du type lors de la projection. Une réponse d’enrichissement déjà enregistrée est passée à l’exécuteur avec son fournisseur et son opération. Les diagnostics existants gardent la couverture, l’issue et les compteurs d’opérations. Les journaux du lot ne capturent ni les réponses brutes ni les identifiants d’accès. La publication durable conserve la provenance M6-A/B.

## Budget de la tentative

Un seul registre couvre la tentative. La collecte et l’enrichissement consomment le même compteur, transmis à M5-D avec les réponses déjà obtenues. Aucun redémarrage du compteur au passage en qualification. Pour le film, le plafond de décision reste 12. La télévision conserve le plafond normal de 30, porté à 40 par la règle de projection existante. Jikan conserve 12. Pour IGDB, le registre réserve au maximum six opérations par requête exacte suivie de sa fenêtre large. L’audio et l’imprimé suivent les opérations bornées de leurs collecteurs. Ces unités sont des opérations logiques, et parfois des réservations au pire cas, distinctes du nombre de transports.

Le même registre suit les opérations de matérialisation, séparées des limites historiques de découverte. Il autorise au plus trois opérations logiques pour l’unique identité acceptée. Une lecture TMDB de publication peut combiner détails et crédits dans le client, puis utiliser le sélecteur d’image existant si nécessaire. Une réparation locale ne fait aucune opération de décision. Le délai de 60 secondes et l’annulation entourent toute la tentative.

La fixture d’homonymes utilise six recherches, deux historiques, un alias révélant un nouveau rival et un dernier historique adaptatif. Le résultat est accepté avec dix opérations de décision. Avec douze pages consommées, aucune demande d’historique ni d’image ne part et aucune association n’est publiée.

## Revue contradictoire et retour arrière

- **Couverture et contradiction.** Une pagination invalide ou tronquée, une fenêtre IGDB discordante ou une identité étrangère dans les détails ne peuvent pas atteindre le commit. Les identifiants externes issus du pool retenu et de la matérialisation sont comparés, y compris au moment du rapprochement avec les liens déjà vérifiés par le repository. Le score et les critères M0–M5 restent inchangés.
- **Correction, annulation et stockage.** Aucun appel fournisseur n’a lieu dans la transaction d’écriture. Une correction tardive invalide le snapshot. L’annulation pendant le téléchargement et le rollback SQLite après dépôt laissent la cible sans publication V3. Les références éventuellement commises restent protégées par M6-A. Les exceptions de stockage ou SQLite restent visibles pour l’appelant isolé. Elles ne déclenchent pas de nouvelles recherches.
- **Coexistence.** Les tests recomposent le service et le repository sur le même SQLite temporaire. Une publication V3 reste lisible par l’entrée par défaut V2. Une release distincte continue à être traitée par V2 dans la même base. Le retour vérifié passe par la sélection par défaut et ne demande ni purge, ni restauration, ni rematching. Le test recompose les composants dans le processus du banc, sans redéployer un binaire antérieur.
- **Périmètre.** Le plan jeu V3 raccordé est celui d’IGDB exact-first. Le secours RAWG, les replis d’image supplémentaires et la création de stores dérivés restent sur leurs chemins existants. La récupération d’image par identité seule est raccordée pour TMDB et TVMaze. Pour un donneur des autres catalogues dont l’image n’est plus utilisable, le résultat explicite indique l’identité déjà qualifiée et l’indisponibilité de l’image, sans recherche de remplacement. Les optimisations facultatives et les investigations décisionnelles restent hors lot.

## Validation

272 tests ciblés passent, dont 22 cas d’intégration M6-C et les suites M6-A/B. Les parcours positifs couvrent film, série, émission, spectacle unitaire et récurrent, jeu PC, anime, audio, livre et BD. Les 52 références M4-G, 15 témoins M5-D et 10 cas du corpus indépendant M5-E reproduisent exactement la baseline M6-B. Les builds Release de la solution et du runner réussissent. Un avertissement local `NU1900` signale l’accès indisponible à l’index de vulnérabilités NuGet. `git diff --check` passe.

Les transports des tests sont simulés. Aucune écriture en base active, aucun rematching, commit, push ni activation V3. M8 n’a pas été commencé.

## Contre-revue finale des deux contrats d’intégration

- **M6-C-01, défaut reproduit.** Sur un donneur dont le lien TVDB attesté était porté uniquement par la ligne release, `ReadVerifiedVideoIds` ne retrouvait pas ce lien. Une fiche TMDB TV et une fiche TVMaze conservaient chacune leur ID principal mais annonçaient une autre identité TVDB. Sur le M6-C initial, les deux réparations publiaient le poster contradictoire. Le jeton de réparation reprend désormais les liens IMDb et TVDB du donneur vérifié par M6-B. La matérialisation les contrôle avant écriture et la transaction répète le contrôle après revalidation de la sélection du donneur. Les liens du donneur servent de contraintes. Seuls les liens à nouveau observés sur la fiche matérielle peuvent être persistés sur la cible. Une réponse sans TVDB peut réparer le fichier sans recopier l’ancien lien.
- **M6-C-02, défaut reproduit.** La réponse Google Books au bon ISBN était acceptée par le ranker historique. V3 la refusait faute d’auteur corroboré. Le branchement initial s’arrêtait après une requête et omettait l’édition OpenLibrary, qui apportait le nom de l’auteur. La décision d’élargir dépend désormais de l’admission V3 du premier pool. Si elle aboutit, son jeton est utilisé directement. Sinon, OpenLibrary consomme l’opération restante et l’union est évaluée par les politiques existantes. La fixture fait deux lectures et conserve l’abstention sur les deux identités encore rivales.

158 tests ciblés passent, dont les quatre nouvelles contre-épreuves, ainsi que les suites de publication et de réutilisation M6-A/B. Les 77 rejeux sont identiques au M6-C initial. Les builds Release de la solution et du runner réussissent, avec l’avertissement local `NU1900` sur l’index de vulnérabilités NuGet. `git diff --check` passe.
