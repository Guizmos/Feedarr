# M8-C2 — Matching des jeux Windows

Ce rapport décrit la qualification initiale. La collecte étendue, la garde sur le titre principal et les sondes de ponctuation figurent dans le [rapport de finalisation](matching-v3-m8-c2-finalisation.fr.md).

La fenêtre exacte IGDB peut désormais suffire à V3 pour un jeu principal PC bien établi. Sur le corpus Windows, quatre publications supplémentaires ont été vérifiées jusqu’au writer temporaire, pour deux œuvres. Sur le corpus transversal, les 222 publications de M8-C4 conservent leur identité et leur image. La release *Cyberpunk 2077 2.51 GOG* porte le total à **223 sur 281**.

## Corpus et méthode

La copie SQLite déjà figée pour le benchmark continu a été ouverte en lecture seule. La sélection couvre 334 releases classées Windows, avec 291 groupes de titres stockés non vides. Elle conserve chaque graphie et édition de release, dans l’ordre de récence. Elle comprend 79 lignes sans fichier d’affiche enregistré et 131 lignes avec une indication manuelle. Ces indications et les références historiques figurent uniquement dans les observations du benchmark. V2, V3 M8-C4 et V3 M8-C2 reçoivent le même titre brut et des lignes temporaires sans associations préinjectées. Les tests de protection manuelle restent distincts de cette comparaison de décisions.

Le rejeu réutilise `IdentificationRunner` et les corps HTTP de M8-C4. Le complément ciblé couvre les témoins, avec 31 POST IGDB réussis correspondant à 22 clés distinctes, un transport d’authentification et six affiches publiques récupérées après identification des besoins. L’archive combinée contient 1 681 clés. Les corps, l’empreinte de la référence à 222, les entrées, les sorties et le CSV par release sont conservés dans le dossier privé ignoré par Git `tools/parser-benchmark/local/m8-c2/`.

## Résultats

| Corpus PC | V2 | V3 M8-C4 | V3 M8-C2 |
| --- | ---: | ---: | ---: |
| Releases rejouées | 334 | 334 | 334 |
| Releases avec au moins une clé HTTP manquante | 324 | 322 | 322 |
| Posters effectivement publiés | 5 | 5 | 9 |
| Identités publiées et corroborées | 5 | 5 | 9 |
| Fausses associations observées sur les publications revues | 0 | 0 | 0 |
| Sans publication, captures demandées présentes | 5 | 7 | 3 |

Le sous-ensemble commun complet compte dix releases. Il passe de cinq à neuf publications avec V3. Les 322 lacunes V3 représentent 284 clés IGDB distinctes et limitent la portée des conclusions sur le corpus PC. Deux lignes ont un parcours V3 couvert mais un parcours V2 incomplet. V2 rencontre notamment un HTTP 401 RAWG archivé pour *Warhammer 40,000: Dawn of War IV*. Cet échec de secours est distinct de l’exclusion V3 des candidats IGDB. RAWG reste dans M8-C5.

| Témoin | Constat |
| --- | --- |
| Cyberpunk 2077 | Trois publications IGDB 1877, dont la release GOG 2.51. Le patch appartient au jeu de base. La fenêtre exacte est unique et stable, tandis que le large dépasse sa première fenêtre et contient notamment un bundle, une extension, une mise à jour et un mod. La quatrième graphie du corpus rencontre une clé exacte manquante. [CD Projekt Red](https://www.cyberpunk.net/en/news/52183/patch-2-51-hits-cyberpunk-2077-across-all-platforms) |
| Returnal | Publication IGDB 134584 avec la fenêtre exacte validée. La sonde du large renvoie encore 100 lignes. *Ascension* est une mise à jour du jeu. Le contre-exemple de couverture incomplète reste bloquant lorsque la fenêtre exacte ne satisfait pas les conditions du chemin court. [PlayStation sur Steam](https://store.steampowered.com/app/1649240/Returnal/) · [Présentation d’Ascension](https://www.youtube.com/watch?v=5gGvxiYBS50) |
| Borderlands 4 | IGDB 314246 conservé, trois POST évités. Le large contient également une édition Deluxe et du contenu additionnel. [Communiqué 2K et Gearbox](https://www.take2games.com/ir/news/break-free-borderlandsr4-now-available-worldwide) |
| Don’t Fret | La graphie de release `Dont Fret` donne des réponses exactes et larges vides. La capture historique avec apostrophe trouve le jeu PC 289433. L’abstention V3 est une lacune de recherche. L’insertion heuristique d’une apostrophe ou une recherche joker reste à qualifier. [Fiche du jeu sur Steam](https://store.steampowered.com/app/2716830/Dont_Fret/) |
| Crimson Desert | La publication de base IGDB 125633 est conservée, trois POST évités. *Enhanced* est une mise à jour du jeu de base. Pour la release Deluxe, la projection historique et le rejeu signalent un conflit de portée, et V3 s’abstient. L’identité de la distribution Deluxe reste à établir. [Fiche Pearl Abyss sur Steam](https://store.steampowered.com/app/3321460/Crimson_Desert_Enhanced/) · [Annonce de la mise à jour](https://www.youtube.com/watch?v=c5-8FXNmyJs) |
| Alan Wake 2 | Deux publications IGDB 185246 conservées. La fenêtre exacte contient aussi un bundle Deluxe. Le large et les contrôles d’édition restent sur le parcours. La graphie officielle *Alan Wake II* et l’alias *Alan Wake 2* conduisent au jeu de base PC. [FAQ officielle](https://www.alanwake.com/story/alan-wake-2-faq/) |
| Professor Layton | IGDB 236665 conservé, trois POST évités. La requête conserve *Steam* dans le titre officiel. La compatibilité Windows est confirmée indépendamment. [LEVEL5](https://www.layton.jp/jouki/en-us/) · [Fiche Windows sur Steam](https://store.steampowered.com/app/3384600/Professor_Layton_and_the_New_World_of_Steam/) |

## Règle intégrée et coûts

La collecte exacte garde sa sonde terminale et sa relecture de stabilité. Sur une seule requête distincte, elle peut s’arrêter si elle produit une seule identité, de type IGDB *Main Game*, avec plateforme PC attestée, affiche disponible dans la fiche et sans relation d’édition annoncée. Un indice explicite d’édition, de contenu distribué ou de portage maintient le parcours large. Le nom de la fiche rejoint les titres officiels de la même identité dans ce chemin, puis `ExactIdentityPolicy` applique les contrôles existants. L’absence d’année côté release est permise. Les contradictions de titre, d’année applicable et de plateforme restent prises en compte.

Une fenêtre exacte valide dont les indices ne suffisent pas déclenche le large. Une fenêtre invalide garde son motif de refus. Les contrôles de stabilité, de doublons et de couverture des relations annoncées restent en place. Les observations *Update*, *Expansion*, *Bundle* et *Main Game* montrent l’intérêt de distinguer la portée d’une relation. Une relaxation générale des relations, une suppression des sondes exactes ou de nouveaux seuils ne sont pas qualifiés sur ce corpus. La modification de production tient dans deux fichiers, dans le client IGDB et le raccordement V3.

Sur les dix lignes comparables, V3 passe de **54 à 37 POST IGDB logiques rejoués**, affiches exclues. Tous endpoints confondus, les transports simulés passent de 59 à 46, avec quatre affiches de plus. V2 en rejoue 32, dont 26 POST IGDB. La réservation interne V3 reste à six unités par requête et 60 sur ce sous-ensemble. Les deux rejeux V3 n’effectuent aucun transport réseau. À titre descriptif, la médiane sur les dix lignes passe de 17,83 à 18,53 ms CPU, de 22,28 à 19,39 ms de durée et de 2 083 920 à 1 936 768 octets alloués. Trois lignes seulement ont exactement la même séquence de requêtes et la même issue. Le corpus ne permet pas de conclure à un gain CPU à travail constant.

Les 137 tests ciblés passent. Le writer, ses protections transactionnelles, la gestion des associations manuelles et la sélection du moteur restent en place. Toutes les publications de validation ont utilisé SQLite et des fichiers temporaires.
