# Matching V3 — M2-B, perfectionnement lexical

Le rejeu après correction couvre les **8 620 lignes** figées du 1er et du 3 décembre, soit **5 782 releases distinctes**. Les **12 anomalies démontrées en M2-A** satisfont désormais leurs attentes. Au total, **63 releases distinctes** changent sur l’union des corpus. La comparaison porte sur les 13 champs. [Baseline M2-A](matching-v3-m2-a.fr.md) · Détail des écarts (artefact local `tools/parser-benchmark/local/m2-b/deltas.json`) · Compteurs de validation (artefact local `tools/parser-benchmark/local/m2-b/validation.json`)

## Règles et écarts constatés

| Champ | 1er déc. | 3 déc. | Union | Justification |
| --- | ---: | ---: | ---: | --- |
| TitleClean | 8 | 7 | 9 | Retrait des résidus de *23*, de sept labels d’édition vidéo qualifiés dans un bloc daté, et du préfixe double `[JAV][PPV-…]` dans un film dont le suffixe confirme l’année, la résolution, la source et le codec. |
| Year | 4 | 3 | 4 | Récupération de `1998` pour *23* et des années déjà présentes devant `International Cut` ou `Final Cut`. Cette règle traite la frontière lexicale. La qualification temporelle générale reste à M2-C. |
| Edition | 20 | 21 | 26 | Six cas confirmés rétablis. Les autres écarts renseignent des labels commerciaux corroborés par leurs ancrages vidéo ou par la version et la distribution du jeu. Une édition déjà projetée, par exemple `REMASTERED`, reste prioritaire sur un second qualificatif quand le champ est unique. |
| EpisodeSubject | 27 | 28 | 32 | Les quatre sujets attestés sont récupérés, ainsi que des phrases du même type bornées par un épisode individuel et une chaîne vidéo. Les titres de série, les dates, les épisodes et la construction des requêtes à partir du sujet historique de diffusion sont préservés. Seul ce sujet historique reste utilisé par les requêtes V2. |
| ReleaseGroup | 2 | 1 | 2 | Retrait des extensions terminales répétées de `mickbef59.mkv.mkv`. `1080px265` n’est plus retenu comme groupe lorsqu’il répète la résolution et le codec déjà déclarés dans le même suffixe, comme sur *Bleach*. |
| Resolution | 1 | 1 | 1 | *The Super Mario Galaxy Movie* passe de `null` à `2160p` annoncés par `4KLight`, corroboré par WEBRip et HEVC. Les formes numériques Light séparées ou concaténées sont reconnues sous les mêmes gardes. |

Les sept autres champs sont identiques. Les totaux par corpus sont **52/4 210** et **53/4 410** releases modifiées, dont **42** présentes dans les deux. Les 74 variations champ/release de l’union sont ventilées ci-dessus. La résolution explicite valide prévaut sur un indice Light. Des dimensions incompatibles corroborées, ou plusieurs annonces Light incompatibles sans résolution explicite, laissent la résolution non renseignée. `HDLight` sans indication de dimensions reste un marqueur technique.

Les contre-exemples couvrent notamment les titres numériques *1923* et *Blade Runner 2049*, l’expression officielle *The Final Cut*, une réédition de jeu portant *Remastered* dans son nom, un sujet sans bloc technique suffisant et les groupes composés. Le lexème `DOC` terminal dans une phrase d’épisode reste ambigu et bloque la nouvelle projection du sujet de cette phrase. [Tests de non-régression](../src/Feedarr.Api.Tests/TitleParserLexicalRefinementTests.cs)

## Groupes et limites

Le contrôle des **444 signalements M2-A** retrouve **428 groupes avec une locale terminale `.FRENCH`** et **16 signatures terminales possibles sans groupe**. Au sein du premier ensemble, 133 variantes appariées montrent que la locale peut être ajoutée par la distribution. Les 430 signalements d’une même source indiquent une convention de cette source. La ponctuation des deux formes peut prêter à confusion, puisque le parseur reçoit le titre et la catégorie sans provenance du champ. En particulier, `TEAM.ONE.FRENCH` et `TEAM.mkv.FRENCH` sont protégés par le contrat des groupes composés. Les 444 observations sont conservées pour qualification et leur champ groupe reste identique sur le rejeu. Les deux corrections de groupe concernent des signatures distinctes où l’extension répétée ou la répétition exacte d’un format fournit une preuve dans le titre seul.

Les indices de port de jeu, les années hypothétiques, les conflits de typage et les autres cas suspects M2-A restent à qualifier. Les affirmations sur les six éditions et les quatre sujets s’appuient sur les preuves lexicales des releases. Le décompte ne mesure ni la justesse globale du catalogue ni les décisions de matching.

## Preuves complémentaires sur la base locale

Le fichier `tools/parser-benchmark/local/m2-a/dec-10/feedarr.db` était absent. Aucun corpus de 5 504 releases n’a été ajouté. Une lecture SQLite ciblée avec `query_only` a récupéré les deux lignes dans la base locale active. Elles constituent des témoins séparés, hors des dénominateurs du rejeu exhaustif.

| Release | Brut et sortie parsée | Association locale observée |
| --- | --- | --- |
| Docteur `82403` | `Docteur.2019.FRENCH.1080p.BluRay.DTS-HDMA.x264-CherryCoke.mkv` donne `Docteur`, 2019, Film/movie, 1080p, BluRay, x264, groupe CherryCoke. | TMDB movie `935`, métadonnées *Docteur Folamour*, date 1964-01-29. |
| Kokoriko `101936` | `Kokoriko.2023.VFF.1080p.WEB.EAC3.2.0.x264-MELLOWMAN` donne `Kokoriko`, 2023, Spectacle/movie, 1080p, WEB, x264, groupe MELLOWMAN. | TMDB movie `227640`, métadonnées *Mingus in Greenwich Village*, date 2005-03-24. |

Le rejeu des deux titres concorde avec leurs neuf champs persistés. Aucun marqueur de choix manuel n’était présent sur leurs entités au moment de la lecture. Les divergences entre le titre et l’année de la release et ceux de l’identité stockée sont établies. La version, le chemin et la cause de la publication restent inconnus. Rejeu des deux témoins (artefact local `tools/parser-benchmark/local/m2-b/temoins/comparison.jsonl`)

## Validation reproductible

SDK `10.0.404`, base Git `c9993f49d1dcd1436df8420cf1bcfb0dda0ef9c3`, changements locaux non commités. Empreinte du code du parseur au rejeu `3162932af0a1160e25ce5d7abc56e7337e01ba82fa6593eb2fb297caba4d07a7`. Les fichiers d’entrée concordent par empreinte avec M2-A, sans échantillonnage ni masque nouveau. Le rejeu utilise `audit-2026-12-03/rejouer-corpus.py` sur les corpus figés M2-A, avec sortie dans `tools/parser-benchmark/local/m2-b/`.

**965 tests ciblés réussis**, incluant parseur, saisons calendaires, TV, jeux et contrats de décision existants. La comparaison des 13 champs et la revue des écarts n’ont mis en évidence aucune régression restante sur ce périmètre. Aucun appel fournisseur, aucune écriture dans les bases originales, aucun reparse persistant ni rematching. Les routes fournisseurs, le ranker, ses politiques, le stockage et les API restent inchangés. M2-C reste à ouvrir.
