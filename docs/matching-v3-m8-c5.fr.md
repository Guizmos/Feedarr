# M8-C5 — Réutilisation locale, entités et secours

Les références M8-C2 de 223 publications transversales et 165 publications PC sont figées dans `tools/parser-benchmark/local/m8-c5/references.sha256`. Les rejeux utilisent les corpus et archives M6/M8 existants. SQLite et les fichiers de validation sont temporaires. La copie de diagnostic de l’instance a été créée avec l’API de sauvegarde SQLite en lecture seule et contrôlée avec `quick_check`.

## Réutilisation et protections

La copie locale compte 459 releases sans fichier d’affiche renseigné. Parmi elles, 228 partagent une entité. Deux satisfont le premier filtre de concordance du titre brut et des catégories avec leurs voisines. Ce nombre mesure l’exposition à la règle, indépendamment de la qualification détaillée et de la disponibilité de l’affiche.

Le writer V3 accepte les cibles partageant une entité uniquement si chaque release sœur possède la même portée, les mêmes éléments de routage et aucun indice d’association, d’affiche, de preuve de publication ou de correction manuelle à préserver. Il refait le contrôle dans la transaction avant les écritures. Les contre-épreuves conservent le refus lorsque deux releases désignent des œuvres différentes. Les tests de protection, de concurrence et d’échec transactionnel passent avec cette garde.

Une affiche locale encore valide est réutilisée sans recherche ni téléchargement. Si le fichier d’un donneur de jeu manque, le chemin du poster attesté permet une réparation avec **zéro recherche et un téléchargement**. Le rejeu de stockage temporaire vérifie que l’identité reste la même et que le fichier est effectivement écrit. L’actualisation d’une identité déjà rattachée passe toujours par le parcours existant de réparation sur ID.

Une édition PC commerciale non autonome peut utiliser l’URL d’affiche de son parent direct attesté par IGDB lorsqu’elle a une identité admise et aucune affiche propre. Le test SQLite conserve l’ID de l’édition pour l’identité et l’ID du parent pour la provenance de l’affiche. Les relations inconnues, les DLC et les remakes ne qualifient pas ce secours. Ce chemin télécharge l’image du parent et n’établit aucun gain de téléchargement sur le corpus réel.

## Secours fournisseurs

- RAWG intervient lorsque IGDB est désactivé ou que la collecte IGDB valide reste vide après l’éventuel secours lexical. Un résultat IGDB incomplet ou des rivaux déjà observés restent protégés. Le pool RAWG rejoint le décideur V3 central. Le test de publication utilise SQLite et un fichier d’affiche. Le fournisseur réel a répondu HTTP 401 avec un motif de quota. La collecte a été arrêtée à cette réponse.
- Fanart intervient après échec de matérialisation de l’affiche du fournisseur principal. Le lookup cible l’ID TMDB déjà admis pour un film ou un TVDB corroboré dans la fiche d’une série. Le writer persiste l’identité et la provenance d’image séparément. Un TVDB volontairement omis à cause d’un conflit ne déclenche pas ce secours. Le test film contrôle la provenance et le fichier publié.
- La recherche native par slug est partagée avec la recherche manuelle. L’automatique exige des fenêtres exactes et larges valides et vides, puis vérifie la fenêtre du slug, le titre officiel, la plateforme, la portée et les rivaux par les mécanismes existants. La recherche manuelle déclenche son unique requête alternative après une réponse valide et vide et filtre les graphies non concordantes. Les deux appels initiaux préservent les apostrophes fournies. Le slug utilise une normalisation séparée, réservée à l’alternative. [Syntaxe IGDB](https://api-docs.igdb.com/#filters)

## Parsing PC

Le runner de parsing a été recompilé directement depuis les sources du moteur avant les modifications. Sur les 334 entrées il révèle une différence avec l’ancien audit M8-C2, dont le binaire avait encore tronqué *Professor Layton and the New World of Steam*. La référence actuelle garde *Steam* dans le titre. L’audit de C5 compare cette projection fraîche et les champs complets du parseur final.

Quinze releases changent de projection. Les corrections couvrent les préfixes de groupe reconnus en forme de release, les signatures Repack accolées, les langues de blocs délimités et les suites de mises à jour avec builds numériques ou alphanumériques. *Online Fix* est retiré quand une date ou une séquence technique le corrobore. *Reloaded* et les formes courtes *Remastered* et *Remake* restent dans le titre lorsqu’elles identifient l’œuvre. Une forme courte placée dans un bloc technique reste traitée selon le contexte. Le CSV privé détaille chaque champ modifié.

## Résultats des rejeux

| Corpus | M8-C2 publiées | M8-C5 identités retenues | M8-C5 publiées | Parcours avec une capture manquante |
| --- | ---: | ---: | ---: | ---: |
| 281 releases transversales | 223 | 223 | 223 | 0 |
| 334 releases PC | 165 | 172 | 171 | 92 |

Toutes les identités et les images de référence sont conservées. Les six nouvelles publications PC couvrent cinq œuvres corroborées par des sources indépendantes. *Horns of Deliverance* illustre la distinction entre identification et publication, avec une identité retenue et aucune affiche disponible pour le writer. Les 92 captures résiduelles sont exclusivement RAWG. Un parcours supplémentaire dispose d’une réponse HTTP réelle et signale un quota épuisé. Aucun faux positif n’a été observé parmi les six nouvelles publications revues.

| Nouvelles publications | IGDB | Vérification indépendante |
| --- | ---: | --- |
| Forza Horizon 6, deux releases | 348330 | [Forza](https://forza.net/news/forza-horizon-6-now-available) |
| Gears of War: Reloaded | 342721 | [Xbox](https://news.xbox.com/en-us/2025/08/26/gears-of-war-reloaded-everything-you-need-to-know/) |
| Mortal Shell II | 347633 | [Playstack sur Steam](https://store.steampowered.com/app/2584270) |
| Don’t Fret | 289433 | [Scary Kid Studios](https://dontfretgame.com/) |
| Ancient Warfare: The Han Dynasty | 371118 | [Bamboo Games sur Steam](https://store.steampowered.com/app/1423330/Ancient_Warfare_The_Han_Dynasty/) |

Les 242 parcours PC comparables passent de 1 004 à 1 033 POST IGDB simulés et de 165 à 171 lectures de matérialisation. Les 281 parcours transversaux rejouent les mêmes 1 825 appels HTTP. Les deux rejeux sont hors réseau. Sur les 218 parcours PC à résultat, poster et requêtes équivalents, la médiane CPU passe de 10,32 à 10,37 ms. Les allocations médianes passent de 1 721 800 à 1 934 488 octets. Les économies de découverte et de téléchargement de la réutilisation sont mesurées sur les scénarios avec donneur local. Les corpus figés évaluent chaque release isolément et ne mesurent pas la fréquence de ces économies en instance réelle.

Les 150 tests ciblés passent. Le CSV PC, le comparatif transversal, l’audit du parsing, les captures et la copie de diagnostic restent dans les artefacts privés ignorés par Git. La base active a uniquement servi de source à la sauvegarde en lecture seule.
