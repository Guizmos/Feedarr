# Matching V3 — M2-A, baseline exhaustive du parsing

Le rejeu du 10 décembre 2026 couvre les **8 620 lignes des deux corpus figés**, soit **5 782 releases distinctes**. Les **13 champs** sont identiques au dernier rejeu P4-B sur ces mêmes entrées. Le crible et les revues ciblées établissent un minimum de **12 anomalies encore reproductibles**. Parmi elles, une est portée par une release présente uniquement dans le corpus du 1er décembre. Les **2 601 écarts avec le stockage** de l’union décrivent un état historique et ont un dénominateur distinct.

Le snapshot exact du 10 décembre à **5 504 releases** n’a pas été retrouvé dans les emplacements locaux de travail et de sauvegarde consultés. La base active comptait **5 341 releases** lors du contrôle en lecture seule. Elle n’a servi ni de substitut, ni d’entrée de rejeu. **Docteur** (`82403`, TMDB `935`) et **Kokoriko** (`101936`, TMDB `227640`) restent non évaluables. Ces repères viennent de la demande et n’établissent ni le titre brut, ni le motif d’association, ni la version du moteur. *Docteur Chance* dans le corpus du 3 décembre ne suffit pas à identifier la première release. [Cadre M1](matching-v3-roadmap.fr.md) · [Corpus de cas](matching-v3-corpus.fr.md)

## Provenance et couverture

Branche `dev`, SHA `c9993f49d1dcd1436df8420cf1bcfb0dda0ef9c3`, SDK `10.0.404`. Empreinte du code pris en compte par le runner `6e8de7da645da7cdd98102b15645eee2f52f2020f11ec91dffb5783499428469`. Les fichiers d’entrée du rejeu ont la même empreinte binaire que les corpus figés. Le runner a accepté toutes les lignes et les 13 champs attendus. Aucun masquage supplémentaire n’a été nécessaire sur ces entrées déjà assainies.

| Corpus | SHA-256 du fichier d’entrée | SHA-256 de la projection parsée canonique |
| --- | --- | --- |
| 1er décembre | `60fbdca936b35977728cdb9f2b3f3ef15ca4f0e7c4a8b073c42c7fc271aef731` | `567c842e8d9751c4bf8d70140220d5133c6dce4284f009e10a3e3f541412b97a` |
| 3 décembre | `3af12cfb46395b0b362c7bae4508529945353d56003c6a47d13e2f4556568606` | `e6c3276169c05ea9a3f8ba153e30a31403fd967f17232f25ec09ed22c6745955` |

| Périmètre | Releases | Avec écart stockage/parsing |
| --- | ---: | ---: |
| 1er décembre | 4 210 | 2 568 |
| 3 décembre | 4 410 | 1 655 |
| Identifiants communs | 2 838 | 1 622 au 01, 1 447 au 03 |
| Uniquement le 1er décembre | 1 372 | 946 |
| Uniquement le 3 décembre | 1 572 | 208 |
| Union dédoublonnée | **5 782** | **2 601** |

Les 2 838 identifiants communs ont le même titre brut, la même catégorie, le même pseudonyme de source et les mêmes 13 sorties actuelles. Parmi eux, 175 ont au moins un champ stocké différent entre captures. L’union utilise le stockage du 3 décembre pour ces lignes. La comparaison avec P4-B couvre **112 060 valeurs** (8 620 × 13). La comparaison au stockage couvre **77 580 valeurs** (8 620 × 9). Face aux sorties des audits initiaux, le parser actuel diffère sur 2 566 releases du 1er décembre et 31 du 3 décembre. Les changements intervenus avant la baseline sont décrits dans les audits et contrôles P4, sans attribution ligne par ligne à un redémarrage ou à une réécriture de base. Audit du 1er décembre (artefact local `tools/parser-benchmark/local/audit-2026-12-01/RAPPORT.md`) · Audit du 3 décembre (artefact local `tools/parser-benchmark/local/audit-2026-12-03/RAPPORT.md`) · Compteurs P4-B (artefact local `tools/parser-benchmark/local/audit-2026-12-03/p4-b/compteurs-avant-apres.json`)

## Statistiques par champ

Les colonnes d’écarts comparent exactement les valeurs historiques et actuelles. Les chiffres « renseigné » excluent `null` et la chaîne vide. « — » indique l’absence du champ dans la projection historique.

| Champ | Écarts 01 | Écarts 03 | Écarts union | Stocké renseigné union | Actuel renseigné union |
| --- | ---: | ---: | ---: | ---: | ---: |
| TitleClean | 45 | 43 | 61 | 5 782 | 5 782 |
| Year | 43 | 38 | 56 | 3 098 | 3 148 |
| Season | 0 | 0 | 0 | 2 462 | 2 462 |
| Episode | 0 | 0 | 0 | 1 782 | 1 782 |
| Resolution | 80 | 85 | 96 | 5 225 | 5 321 |
| Source | 2 247 | 1 408 | 2 269 | 2 973 | 5 242 |
| Codec | 24 | 28 | 31 | 5 508 | 5 533 |
| ReleaseGroup | 478 | 239 | 409 | 5 429 | 5 429 |
| MediaType | 0 | 0 | 0 | 5 782 | 5 782 |
| AirDate | — | — | — | — | 126 |
| BroadcastYear | — | — | — | — | 117 |
| Edition | — | — | — | — | 58 |
| EpisodeSubject | — | — | — | — | 2 |

HDR, pistes audio, langues, DLC, versions et plateformes ne disposent pas de champs dédiés dans ce `ParsedTitle`. Le crible vérifie leur présence dans le brut, leur éventuelle fuite dans le titre et les relations avec les champs exposés. Une qualité de projection structurée pour ces indices serait non évaluable sur cette baseline. L’attribut de normalisation dérivé du dépôt, les requêtes Matching et le routage effectif ne font pas partie des 13 sorties du parser.

### Ventilation de l’union

| Catégorie | Releases | Écart stockage | Anomalies démontrées | Suspicions héritées ou criblées |
| --- | ---: | ---: | ---: | ---: |
| Animation | 359 | 139 | 1 | 37 |
| Émission | 459 | 252 | 2 | 96 |
| Film | 2 540 | 970 | 6 | 184 |
| Jeu Windows | 187 | 7 | 1 | 0 |
| Série | 2 110 | 1 154 | 2 | 198 |
| Spectacle | 127 | 79 | 0 | 5 |

| Source pseudonymisée (préfixe) | Releases | Écart stockage | Anomalies démontrées | Suspicions héritées ou criblées |
| --- | ---: | ---: | ---: | ---: |
| 05aa3bd3 | 1 264 | 557 | 2 | 17 |
| 2de182e9 | 267 | 75 | 0 | 4 |
| 3320269f | 809 | 490 | 0 | 5 |
| 33ae86a4 | 263 | 12 | 0 | 5 |
| 4aab774c | 723 | 289 | 0 | 430 |
| 86205b27 | 274 | 72 | 2 | 1 |
| 9183e0fd | 740 | 444 | 5 | 28 |
| c039ebe2 | 287 | 74 | 1 | 3 |
| cd447c15 | 768 | 403 | 2 | 14 |
| dda1a2c5 | 387 | 185 | 0 | 13 |

Les matrices détaillées ventilent les 13 champs, les neuf écarts stockés, les familles et les signaux par corpus, source et catégorie. Les statuts peuvent se recouper sur une même release. Statistiques détaillées (artefact local `tools/parser-benchmark/local/m2-a/statistiques.json`)

## Anomalies et portée des signaux

**Confirmées et encore reproductibles.** Les dix observations P4-B du corpus du 3 décembre sont toujours présentes. Elles portent sur six éditions non projetées et quatre sujets explicites perdus après les marqueurs d’épisode. Le retour sur les entrées du 1er décembre retrouve une extension répétée absente du corpus ultérieur, mais toujours mal découpée aujourd’hui. La revue ciblée ajoute le cas numérique *23* présent dans les deux corpus. Bilan dédoublonné : six éditions, quatre sujets, un groupe et un titre numérique avec année omise. Les deux variantes de *The Gilded Age* sont deux releases pour un même sujet. L’impact le plus élevé concerne les indices qui modifient l’identité ou la portée d’une requête. Le groupe de release est ici un défaut de métadonnée de distribution.

| Brut | Résultat actuel | Attendu justifié |
| --- | --- | --- |
| `23.1998.CUSTOM.GERMAN.MULTI.VFi.1080p.BluRay.HDLight.AC3.x264.mkv` | `TitleClean=23 1998 CUSTOM GERMAN`, `Year=null`, `Resolution=1080p` | Titre `23`, année `1998`. La chaîne MULTI/VFi, résolution, BluRay et codecs corrobore la frontière technique, avec un numéro d’œuvre distinct. |
| `Dieu.pardonne.moi.pas.1967.VFF.1080p.WEB.DDP2.0.H264-mickbef59.mkv.mkv` | `ReleaseGroup=mickbef59.mkv` | `mickbef59`. Deux extensions de conteneur terminales identiques suivent le groupe de la chaîne signée. |
| `Macgruber.Unrated.2010.MULTi.VFQ.1080p.x264-LRDP.mkv` | `TitleClean=Macgruber Unrated`, `Edition=null` | Structurer `Unrated`, placé entre le titre et l’année corroborée. |
| `Lords.of.the.Fallen.Deluxe.Edition.v2.5.624.Build.25055659.ENG.MULTi11.PORTABLE-SquishyFox` | `TitleClean=Lords of the Fallen`, `Edition=null` | Conserver `Deluxe Edition` comme portée commerciale, séparée de la version et du build. |
| `The.Gilded.Age.S04E05.Le.diner.est.servi.MULTi.1080p.AMZN.WEB.H265-BYOR.mkv` | S04E05, `EpisodeSubject=null` | Sujet `Le diner est servi`, délimité par S/E et la chaîne technique. La portée du titre de série reste distincte. |
| `Mauvaise.influence.2026.S01E09.VFQ.1080p.QSV.WEBRip.AAC.2.0.x265-NODA` | Stockage `Resolution=null`. Rejeu `1080p`, S01E09, année d’œuvre non résolue | Témoin historique corrigé. Résolution et épisode explicites, année nue toujours ambiguë. |

**Suspicions et historique.** Le crible historique consolidé et sa reprise sur les lignes exclusives du 1er décembre signalent **520 releases** dont 444 avec un problème possible de groupe, 55 de sujet, 13 d’édition, 7 d’année et 3 de langue. Ces familles se recoupent. La concentration des groupes sur une source guide une revue par couples avec/sans locale. Certaines signatures de groupe sont légitimes. Parmi les éditions jeux, 16 intitulés contiennent une édition explicite avec `Edition=null`, ce qui recoupe le cas confirmé de *Lords of the Fallen*. Une partie de ces cas relève de la portée de modèle et requiert de qualifier édition, variante commerciale et nom officiel. Le retour P4-B explique notamment des écarts historiques en résolution, codec, source et frontière du titre. Le rejeu reproduit les correctifs, et l’absence de resynchronisation des anciennes valeurs laisse subsister des écarts de stockage.

| Famille ciblée | Fréquence dans l’union et conclusion |
| --- | --- |
| Extensions et groupes | 733 extensions terminales, un seul cas d’extension répétée dans le groupe à ce crible. Les 444 suspicions de groupe incluent des locales possibles. |
| Résolution et Light | 73 `4KLight`, 169 `HDLight`, aucune occurrence lexicale des formes `1080pLight`, `720pLight` ou `2160pLight` testées. *The Super Mario Galaxy Movie* contient `4KLight.DV.HDR10+.WEBRip.HEVC` et ressort sans résolution. `4KLight` est le seul indice de définition dans ce brut. La résolution effective et la portée à attribuer au marqueur restent à qualifier. Le crible strict ne retrouve ni format de sortie invalide, ni désaccord avec une résolution autonome unique corroborée, ni coexistence de plusieurs résolutions autonomes reconnues. |
| Sources, codecs, HDR, audio, langues | 629 bruts vidéo signalés HDR et 3 901 audio. Les marqueurs de langue apparaissent sur 5 474 bruts vidéo et dans cinq titres nettoyés. *La French* est un témoin où le lexème appartient au titre. `23` est un résidu confirmé. Deux collections ROM classées Film appellent une qualification de catégorie. |
| Marqueurs collés et préfixes | La signature testée retrouve `1080px265` dans le groupe de *Bleach*. Son titre, sa résolution et son codec sont corrects. Le préfixe `[JAV][PPV-4996857]` reste dans le titre nettoyé de *Un combat intense*. La trace suffit à isoler la chaîne, tandis que sa provenance et la règle de retrait restent à qualifier. |
| Années et titres numériques | 20 répétitions du même millésime et 29 bruts avec plusieurs millésimes distincts pour le motif 1900–2099. On compte 44 titres nettoyés entièrement numériques. Le corpus du 3 décembre préserve les 568 années nues ambiguës de son crible, distinctes des 550 cas revus sur le corpus du 1er décembre. Les titres numériques, dates sportives et années de sortie locale portent des rôles différents. Une répétition ne constitue à elle seule ni une contradiction, ni une année d’identité. |
| Saisons, épisodes, dates, typage | 1 772 bruts vidéo avec S/E explicite pour le motif testé et 134 avec date calendaire valide. *Sacrifice S02E10* et *Dragon Ball Super Beerus S01E07* restent classés `movie` sans projection de S/E sous leur catégorie stockée. L’incohérence structurale est observable, mais l’état du routeur et l’identité correcte ne découlent pas du rejeu de parsing. |
| Jeux | 85 bruts avec motif de version, huit avec marqueur DLC selon le crible, 32 avec indice de plateforme ou de distribution dont quatre encore visibles dans le titre. Les formes `PC PORTAGE PS4`, `PC [PORTAGE PS3]` et `Steam Edition` exigent une lecture de portée. Les trois cas `RECOMP` restent ambigus. |

**Non évaluables.** Manquent le corpus du 10 décembre, un inventaire exhaustif des préfixes par indexeur, des références indépendantes pour les titres à interprétation multiple et les données de catalogue nécessaires pour confirmer les choix d’identité. Les 25 cas de limite du modèle, l’entrée dont le brut ne fournit pas de nom d’œuvre et les signaux lexicaux isolés restent hors du compte des défauts démontrés. Les comptages dépendent des motifs du crible, dont les formes reconnues sont conservées dans l’agrégation locale. Observations et attendus (artefact local `tools/parser-benchmark/local/m2-a/observations.json`) · Signaux et exemples (artefact local `tools/parser-benchmark/local/m2-a/signaux.json`)

## Priorités pour les prochains lots

1. **M2-B, frontières lexicales et éditions.** Priorité aux fuites qui changent l’entrée d’identité (*23*, éditions commerciales) et aux preuves explicites de sujet perdu, avec routage de la portée coordonné en M2-D/M2-E. Couvrir ensuite l’extension répétée, les chaînes collées et préfixes contextualisés. Qualifier `4KLight` seul et les variantes Light avant d’en tirer une résolution. Couvrir au moins un contre-exemple de titre, qualificatif officiel ou groupe composé par règle.
2. **M2-C, temporalité.** Préserver les titres numériques. Examiner les 20 répétitions et les bruts à millésimes multiples par spans et preuves de frontière. Rejouer les témoins d’année nue, de date d’émission, de saison calendaire et de première originale. L’année hypothétique reste qualifiée comme telle dans l’interface de recherche.
3. **M2-D, type et routage.** Suivre les deux S/E sous type `movie`, les collections ROM et les jeux aux indices de port contradictoires. Comparer catégorie stockée, projection du parser et décision du routeur en test hors ligne. Contrôler que la catégorie ne remplace pas le type prouvé d’une identité établie.
4. **M2-E, contrat.** Partager les spans et la provenance des années, sujets, éditions et plateformes entre parsing et matching. Distinguer une portée explicite, un indice et une hypothèse. Comparer la génération des requêtes à entrées constantes et conserver les contre-exemples, le contrat de stockage et les protections d’identité.

## Baseline de référence pour M2-F

Les sorties privées restent sous `tools/parser-benchmark/local/m2-a/`. Pour chaque date, `corpus.json` est la copie figée, `baseline/results.json` la sortie, `baseline/manifest.json` les empreintes sémantiques et `comparison.jsonl` la comparaison ligne par ligne avec le stockage. `provenance.json` fixe SHA, SDK et empreintes des fichiers. Les résultats des 13 champs sont déterministes sur ces entrées. Les mesures de durée et leurs empreintes de fichier peuvent varier à l’exécution. Provenance complète (artefact local `tools/parser-benchmark/local/m2-a/provenance.json`) · Rejeu du 1er décembre (artefact local `tools/parser-benchmark/local/m2-a/dec-01/comparison.jsonl`) · Rejeu du 3 décembre (artefact local `tools/parser-benchmark/local/m2-a/dec-03/comparison.jsonl`)

Pour M2-F, réutiliser le script `audit-2026-12-03/rejouer-corpus.py` avec `--corpus` pointant sur les deux entrées figées et `--out` vers un nouveau dossier. Comparer par identifiant stable l’entrée et chacun des 13 champs. Rapporter séparément les écarts intentionnels, régressions et cas non évaluables. Préserver la baseline M2-A. L’agrégation locale `synthese.py` croise les résultats avec les références P4-B pour cette livraison. Elle ne sert pas à autoriser des écarts futurs.

Vérifications effectuées : exhaustivité des deux populations, identité des sorties avec P4-B, stabilité des entrées communes, empreintes et 22 tests ciblés de `parser-benchmark`. Le travail porte sur les rejeux hors ligne et le rapport. Aucun correctif du parser ni changement d’identité, appel fournisseur, rematching, commit ou push.
