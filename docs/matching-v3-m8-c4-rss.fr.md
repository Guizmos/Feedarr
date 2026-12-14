# Feedarr — M8-C4, admission exacte avec claim RSS

## Règle intégrée

`ExactIdentityPolicy.Admissible` dispense du synopsis un candidat TMDB dont l’identifiant canonique concorde avec le claim RSS TMDB. La règle intervient après la proposition de titre officiel et le contrôle de type. L’année, la portée, les contradictions et la qualification des rivaux continuent de s’appliquer. Le claim ne donne aucun bonus supplémentaire et ne départage aucun homonyme. La corroboration RSS par synopsis conserve son rôle dans le classement et pour les autres chemins RSS. Les revendications contradictoires explicites, les IDs directs discordants et les liens externes connus discordants restent bloquants sur cette voie exacte. [Politique exacte](../src/Feedarr.Api/Services/Matching/ExactIdentityPolicy.cs) · [Preuve RSS](../src/Feedarr.Api/Services/Matching/RssMatchingEvidence.cs)

Les seuils, pondérations, règles de collecte, décision de famille, jeton et writer V3 sont inchangés. Le test d’intégration active V3 par le sélecteur Development et passe par `FetchPosterAsync` avec un claim sans synopsis. Il vérifie une publication SQLite et une affiche dans le stockage temporaire, puis le même reçu et le même poster au retour V2. Les tests de politique couvrent le claim seul, un mauvais titre, un type différent, l’année absente ou discordante, un lien externe contradictoire, les revendications conflictuelles, un homonyme de même année, un rival sans année et une correction manuelle. **137 tests ciblés passent.** [Tests de politique](../src/Feedarr.Api.Tests/ExactIdentityPolicyTests.cs) · [Entrée Development et retour V2](../src/Feedarr.Api.Tests/MatchingV3IntegrationTests.cs)

## Qualification des propositions et archive d’images

Les **72 propositions** sans verdict indépendant dans l’audit ont été examinées sur **48 œuvres**. Le rapprochement utilise un diffuseur, distributeur, festival ou catalogue de référence, puis le titre, la date applicable, le type ou le synopsis de la fiche HTTP déjà archivée. Le claim RSS ou l’association historique ne sert pas de référence indépendante. Le CSV privé conserve le brut, la source indépendante, la clé du corps fournisseur, la présence du synopsis RSS et les indices du classement pour chaque release. Les 72 sont corroborées à l’échelle de l’œuvre ou du programme. Une preuve de programme ne valide pas automatiquement le numéro d’épisode de chaque variante.

Les cas significatifs comprennent le dérivé de Noël de Gabby, distinct de la série mère, le spécial Fraggle Rock, le court métrage Piper, la version de 1952 de La figlia del diavolo, la saison identifiée d’Abbott Elementary et le spectacle Dany Boon dont les millésimes de captation et de distribution diffèrent. Les variantes de preuve figurent séparément dans le fichier de qualification. [Netflix](https://qr.netflix.com/fr/title/83131696) · [Apple TV Press](https://www.apple.com/tv-pr/news/2026/11/apple-tv-debuts-heartwarming-trailer-for-all-new-holiday-special-fraggle-rock-a-holiday-gift-premiering-globally-friday-december-4/) · [Pixar](https://www.pixar.com/piper) · [Archivio del cinema italiano](https://www.archiviodelcinemaitaliano.it/index.php/scheda.html?codice=CD6815) · [ABC](https://abc.com/episode/294dc09a-2cdd-462f-b8e2-a2b3b10d1b64/playlist/PL551127435) · [M6](https://www.m6.fr/dany-boon-tout-entier-p_6586) · [Filmographie Unifrance](https://medias.unifrance.org/medias/77/137/35149/presse/la-doublure-dossier-de-presse-francais.pdf#page=18)

Le collecteur existant a obtenu exactement les **21 clés d’images prévues**, toutes en HTTP 200 JPEG. Les **37 sélections** auparavant arrêtées faute d’image ont publié sur le rejeu ciblé. L’archive étendue comporte **1 646 réponses distinctes**. Le rejeu complet consomme l’archive en mode fermé, avec zéro requête manquante et zéro transport réseau.

## Rejeu comparatif des 281 releases

| Moteur | Identités sélectionnées et matérialisées | Identités corroborées | Identités sans verdict | Fausses vérifiées | Abstentions / sorties sans identité | Posters |
|---|---:|---:|---:|---:|---:|---:|
| V2 | 243 | 171 | 72 | 0 | 38 | 243 |
| V3 M8-C3 | 85 | 26 | 59 | 0 | 196 | 85 |
| V3 après correction | 195 | 136 | 59 | 0 | 86 | 195 |

Les contrôles indépendants couvrent 179 des 281 releases. Les 110 nouvelles sélections V3 correspondent aux 110 bascules de l’expérience ciblée et sont corroborées. Les 85 identités et publications V3 existantes sont conservées. Les absences de sélection comprennent un blocage fournisseur jeu archivé en V2. Les 28 refus de collision film sont conservés. Les refus génériques passent de 113 à 3. Le zéro faux observé vaut pour les identités étiquetées. Les 59 publications V3 non étiquetées gardent leur statut.

| Moteur | Opérations logiques de décision | Opérations logiques de matérialisation | Téléchargements d’affiche simulés | Accès HTTP simulés totaux | CPU total | Allocations totales | Durée cumulée |
|---|---:|---:|---:|---:|---:|---:|---:|
| V2 | 711 sur 107 lignes instrumentées | Non exposées | 243 | 1 773 | 22 995 ms | 652,5 Mo | 21 857 ms |
| V3 M8-C3 | 1 235 sur 281 | 170 | 85 | 1 471 | 2 891 ms | 546,1 Mo | 2 709 ms |
| V3 après correction | 1 235 sur 281 | 390 | 195 | 1 760 | 3 923 ms | 666,5 Mo | 3 467 ms |

La décision V3 garde le même coût logique. Les 220 opérations de matérialisation supplémentaires correspondent aux 110 nouvelles publications. Le runner mesure CPU, durée et allocations pour la tentative entière. Il expose séparément les compteurs d’opérations, avec la limite de télémétrie V2 indiquée dans le tableau.

Les artefacts privés ignorés par Git sont dans `tools/parser-benchmark/local/m8-c3/rss-admission/`, dont `qualification-72.csv`, `comparison-281.csv`, `image-captures.json` et le manifeste dans `replay/`. Aucun rematching, aucune écriture en base active, aucun commit ni push.
