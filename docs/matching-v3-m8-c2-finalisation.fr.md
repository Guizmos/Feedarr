# Finalisation M8-C2 — Couverture IGDB et ponctuation

La référence de non-régression est le rejeu M8-C2 à 223 affiches. Les empreintes de ses entrées, de ses sorties et du corpus PC restent archivées avec les captures. La finalisation conserve l’arrêt anticipé IGDB déjà intégré.

## Correction de la couverture exacte

Les captures ont révélé un faux positif de la variante validée sur le petit corpus initial. IGDB 300824 est un jeu amateur de 2021 nommé *Halloween 1*, dont « Halloween The Game » est un alias. La fiche de l’œuvre IllFonic de 2026 est 362096 et apparaît dans le large. La variante sans garde publie le jeu amateur. Le chemin court exige désormais la concordance du titre principal IGDB avec la requête normalisée. Un alias seul peut toujours contribuer à la décision après élargissement. La release Halloween conserve une abstention avec la garde. [Fiche de l’œuvre IllFonic](https://store.steampowered.com/app/3219630/Halloween/)

## Recherche manuelle et automatique

La recherche manuelle transmet à IGDB une chaîne nettoyée aux extrémités, avec sa ponctuation, puis demande une réponse classée par pertinence et munie d’une affiche. La recherche automatique part du titre de release parsé et utilise d’abord le nom ou l’alias exact, puis une recherche large si nécessaire. Les apostrophes droites et typographiques présentes dans une requête automatique sont déjà regroupées dans le même filtre. Le parseur conserve ces apostrophes lorsqu’elles figurent dans le titre brut. Les deux-points et certains séparateurs sont aplatis par le parcours automatique. La normalisation de score retire aussi des apostrophes internes pour comparer des graphies, indépendamment du texte envoyé à IGDB.

| Sonde réelle | Résultat |
| --- | --- |
| Recherche manuelle `Dont Fret` et `Don Fret` | HTTP 200, zéro résultat. |
| Recherche manuelle `Don't Fret` et `Don’t Fret` | HTTP 200, jeu 289433 avec affiche. |
| Astérisque dans un littéral `Don*t Fret` | HTTP 200, zéro résultat. |
| Préfixe `Don` et suffixe `t Fret` dans le même filtre | HTTP 200, jeu PC 289433. |
| Préfixe seul `Alice's Wonderland` | Douze résultats, comprenant des suites et des éditions. Un préfixe isolé ne qualifie pas l’identité. |
| Slug IGDB, deux graphies candidates dans un filtre | `dont-fret` et `don-t-fret` retrouvent ensemble 289433. Le filtre sur les deux graphies d’Assassin’s Creed Shadows retrouve 300976. Les deux sondes terminales sont vides. |
| Préfixe et suffixe autour de `Eirene s` | Retrouve 378528. IGDB annonce un DLC, une distinction que le filtre lexical ne peut établir seul. |
| Préfixe et suffixe pour `L.A. Noire` | Retrouve le jeu PC 109 et le remaster 59849, dont les plateformes observées excluent Windows. |

Le filtre combiné utilise deux caractères génériques placés à l’extérieur des chaînes, selon la syntaxe du fournisseur. Le moteur existant admet 289433 dans un rejeu de décision quand la fenêtre est attestée. La page suivante du filtre Don’t Fret est vide. Les contre-épreuves conservent une abstention si la couverture est absente, si la plateforme Windows est incompatible ou si deux identités possèdent la même graphie normalisée. Il s’agit d’une qualification de collecte et de décision hors ligne. La mesure de publications du moteur intégré exclut cette variante. [Syntaxe et quotas IGDB](https://api-docs.igdb.com/#filters) · [Fiche du jeu Windows](https://store.steampowered.com/app/2716830/Dont_Fret/)

Une variante partagée peut réutiliser un filtre natif après une réponse valide et vide. La recherche manuelle présente ensuite les candidats à l’utilisateur. Le parcours automatique exige encore une fenêtre couverte, un titre officiel ou alias concordant, le PC et les contrôles d’identité existants. Un délai réseau, une erreur HTTP ou une ambiguïté déjà visible n’autorise pas à chercher une graphie plus permissive. Cette variante reste expérimentale et s’appuie sur des fragments discriminants, sans dictionnaire de titres.

## Audit de parsing

Le parseur existant a été rejoué sur les 334 entrées. Le CSV privé contient les champs et les marqueurs à contrôler pour chaque release. Les signalements se recouvrent. On relève 128 occurrences d’indicateurs de build ou version, 104 de langue, 99 de Repack, six d’Update ou équivalent, deux d’Online Fix, deux de préfixe de groupe reconnu par le filtre d’audit et sept titres bruts avec apostrophe. Ces nombres comptent des occurrences dans le brut.

- `Forza.Horizon.6.online.fix.(2026)` garde « online fix » dans le titre sur deux lignes. Une correction doit vérifier la portée du correctif et la liaison au jeu principal.
- `Gears.of.War.Reloaded.Update...` perd « Reloaded », qui distingue l’œuvre. Une règle de nettoyage d’Update doit protéger cette portée. Le vocabulaire contient `reloaded` parmi les groupes. La séquence technique qui suit permet à tort cette lecture à l’intérieur du titre. Dans les variantes `Mortal Shell II update`, la forme avec révision alphanumérique reste dans le titre. Dans les trois formes numériques, le dernier build est traité comme groupe de release. [Publication Xbox sur Reloaded](https://news.xbox.com/en-us/2025/05/05/gears-of-war-reloaded-release-date/)
- La plupart des versions, langues et mentions Repack délimitées sont éliminées correctement dans les témoins examinés. Des cas résiduels restent visibles, notamment `Blood.Edition[FitGirl.Repack]`, `(ENG/CHI)` et `Windows Anglais`. Les préfixes `rune-` restent dans les requêtes d’Until Dawn et de Days Gone Broken Road. Leur position et l’indication de groupe doivent être validées avant tout nettoyage générique.
- Parmi les titres susceptibles d’avoir subi une omission figurent `Dont Fret`, `Assassins Creed Shadows` et `Eirene s Furnace of War`. Une forme suspecte dans le CSV sert à prioriser une vérification. La présence d’une apostrophe dans l’intitulé officiel ne suffit pas à démontrer que la collecte ordinaire échoue.

## Éditions et réutilisation

IGDB rattache notamment les éditions Deluxe de Borderlands 4, Crimson Desert, Alan Wake II et Returnal à leurs jeux principaux via `version_parent`. Les fiches observées ont des identifiants et des affiches distincts. Un parent direct permet d’étudier une réutilisation de l’affiche si celle de l’édition manque et si la fiche enfant établit une édition commerciale PC non autonome. L’identité de la fiche enfant et sa provenance restent nécessaires. Le lien seul ne qualifie pas la distribution, et la confusion entre édition, DLC, remake et portage reste possible. L’exemple Alan Wake II comporte deux fiches Deluxe reliées au même parent. Un poster disponible sur le parent ne résout pas ce doublon.

L’identité, l’entité et l’affiche restent gérées par le writer actuel. Le contrôle transactionnel des releases partageant une entité compare les éditions, la portée de distribution et les requêtes. Les essais de réutilisation se limitent à l’analyse des liens archivés. RAWG et la réutilisation générale restent dans M8-C5.

Dans une coupe de l’archive comprenant 811 nouvelles réponses IGDB, 260 fiches d’édition exposent un parent. Parmi ces liens, 129 paires ont une plateforme PC attestée des deux côtés et 241 ont deux affiches différentes. Onze enfants n’ont pas d’affiche alors que le parent en a une. Ces onze liens sont des candidats à examiner, sans attestation automatique du caractère commercial ou non autonome.

## Rejeu PC complet et comparaison

Les 284 clés IGDB initialement absentes et 599 clés de suite ont été couvertes. Les 883 réponses de recherche ont renvoyé HTTP 200. La collecte a utilisé un intervalle minimal de 350 ms entre départs sur le chemin principal, sous le quota de quatre requêtes par seconde. Elle a dédupliqué les requêtes à corps identique entre moteurs, releases et étapes de rejeu. Les sondes de ponctuation et 133 affiches IGDB demandées complètent l’archive. La réutilisation d’une clé de recherche identique au rejeu représente un instantané de la réponse archivée. [Quota IGDB](https://api-docs.igdb.com/#rate-limits)

| Corpus de 334 releases PC | V2 | V3 M8-C4 | V3 finale |
| --- | ---: | ---: | ---: |
| Parcours sans clé HTTP manquante | 191 | 334 | 334 |
| Posters effectivement écrits | 159 | 154 | 165 |
| Publications corroborées indépendamment | 9 | 5 | 16 |
| Publications sans verdict indépendant | 150 | 149 | 149 |
| Sans publication sur parcours couvert | 32 | 180 | 169 |
| Parcours incomplets | 143 | 0 | 0 |

Les 143 parcours V2 incomplets sortent du périmètre IGDB par le secours RAWG, avec 132 clés distinctes absentes. Une réponse RAWG HTTP 401 déjà archivée se distingue de ces lacunes. Les abstentions V3 restantes comprennent 18 sondes terminales non vides et une limite de candidats dépassée. Les 17 statuts internes `capture-unavailable` indiquent une preuve de décision indisponible malgré la présence de toutes les réponses HTTP demandées. Leur décompte est distinct des lacunes de l’archive.

V3 conserve les 154 posters de M8-C4 à l’octet près et gagne 11 publications corroborées sur huit œuvres. Les quatre releases de Cyberpunk 2077 et les releases de Returnal, Resident Evil Requiem, Rustler, Monster Train, Mortal Kombat 11, Far Cry 5 et Control Resonant composent ces gains. Aucun faux positif n’a été observé parmi les gains revus. L’essai sans la nouvelle garde ajoute la mauvaise association Halloween, seule différence de publication entre les deux variantes. Les 149 publications communes sans verdict indépendant ne sont pas incluses dans une estimation d’exactitude. [Cyberpunk 2077](https://www.cyberpunk.net/en/news/52183/patch-2-51-hits-cyberpunk-2077-across-all-platforms) · [Returnal](https://store.steampowered.com/app/1649240/Returnal/) · [Resident Evil Requiem](https://www.capcom.co.jp/ir/english/news/pdf/e250609.pdf#page=2) · [Rustler](https://store.steampowered.com/app/844260/Rustler/) · [Monster Train](https://store.steampowered.com/app/1102190/Monster_Train/) · [Mortal Kombat 11](https://store.steampowered.com/app/976310/Mortal_Kombat%2011/) · [Far Cry 5](https://www.ubisoft.com/en-gb/game/far-cry/far-cry-5) · [Control Resonant](https://store.steampowered.com/app/3669870/CONTROL_Resonant/)

V2 publie cinq releases auxquelles V3 ne donne pas d’identité. Deux releases Clair Obscur, Red Dead Redemption II et Star Wars Galactic Racer concordent avec les éditions commerciales PC déclarées. Ces quatre abstentions de V3 restent à traiter. La fiche PC Crimson Desert Deluxe est pertinente, et le périmètre de la distribution repack particulière reste non établi. [Clair Obscur Deluxe](https://store.steampowered.com/app/1903340/33) · [Red Dead Redemption II Ultimate](https://store.steampowered.com/app/1174180/Red_Dead_Redemption_2_Ultimate_Edition/) · [Star Wars Galactic Racer Deluxe](https://store.steampowered.com/app/4078430/STARWARSGalacticRacer/?l=english)

Sur les 191 parcours communs couverts, V2, V3 M8-C4 et V3 finale rejouent respectivement 556, 1 025 et 772 POST IGDB. V3 finale évite 253 POST face à M8-C4 et ajoute 11 lectures d’affiche. Sur le corpus V3 complet les coûts passent de 1 443 à 1 190 POST IGDB. Sur 246 parcours V3 à résultat, affiche et requêtes identiques, la médiane CPU est de 4,42 puis 4,38 ms, la durée de 3,87 puis 3,99 ms et les allocations de 850 124 puis 884 900 octets. Les rejeux utilisent zéro transport réseau. Les chiffres mesurent le coût local du parcours et du rejeu, indépendamment de la latence des fournisseurs.

Les 281 releases transversales conservent leurs décisions et leurs **223 posters** avec les mêmes identifiants et SHA-256. Les 84 tests ciblés passent. Le writer, les associations manuelles et les transactions restent en place. Les données de validation ont été publiées dans SQLite et le stockage temporaires. Le comparatif, les verdicts indépendants et les réponses HTTP intégrales sont conservés dans le dossier privé ignoré par Git `tools/parser-benchmark/local/m8-c2/closure/`.
