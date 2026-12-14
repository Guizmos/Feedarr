# Clôture M8-C4 — Confiance pragmatique

Le rejeu des 281 releases passe de **199 à 222 posters publiés**. Les 199 publications de référence conservent leur identité et le SHA-256 de leur image. Les 23 publications supplémentaires couvrent sept œuvres et ont été corroborées indépendamment de V2. Aucune fausse association introduite n’a été observée sur ces divergences. Le taux de publication atteint 79,0 %, contre 70,8 % pour la référence V3.

| Parcours | Posters | Releases sans publication | Lectures de décision | Lectures de matérialisation | Transports HTTP |
| --- | ---: | ---: | ---: | ---: | ---: |
| V2 | 243 | 38 | 711 | — | 0 |
| V3 de référence | 199 | 82 | 1 242 | 398 | 0 |
| V3 intégrée | 222 | 59 | 1 244 | 444 | 0 |

Les compteurs de matérialisation V2 et V3 suivent des parcours différents. Parmi les 23 gains V3, V2 publie la même identité dans 21 cas et s’abstient sur les deux lignes Drop, qui représentent la même release dans deux cohortes. Le volume total de publications V2 ne mesure pas son exactitude. Les 23 nouvelles lignes sont les divergences qualifiées dans ce lot.

## Pistes évaluées et intégrées

| Variante isolée | Gain jusqu’au writer | Conditions retenues et contre-épreuves |
| --- | ---: | --- |
| Identité canonique et liens externes | +8 | Un village français, TMDB 35046. Le titre officiel et l’année de première diffusion concordent entre TMDB et TVmaze. Leur IMDb concorde avec le RSS et le claim TMDB désigne l’identité canonique. Les deux valeurs TVDB discordantes sont écartées. Les huit écritures ont un TVDB vide sur la release et l’entité temporaires. Une contradiction IMDb, un claim TVDB ou un manque de corroboration laisse le conflit bloquant. |
| Résolution RSS au budget de recherche | +2 | Robin Hood, TMDB 20662, et Pil, TMDB 676705. Après épuisement du budget de recherche, les détails du film doivent confirmer l’ID, le titre officiel, l’année de l’œuvre et l’IMDb. Un rival exact observé de même année ou sans année bloque le recours. Les tests couvrent un titre, une année ou un IMDb discordant et un rival de même année. La résolution continue à passer par le décideur et le writer existants. |
| Rival TV et preuve épisodique | +11 | The Lowdown (2, TMDB 273247), Silent Night (2, TMDB 305245), Wild Cards (7, TMDB 240932). Le gagnant exact et unique doit avoir un épisode vérifié et franchir la marge existante du classement brut. Les captures des témoins donnent 1,00 contre 0,90 pour une marge native de 0,05. Un rival de même année, un rival avec épisode confirmé ou une marge insuffisante garde la collision bloquante. L’absence de vérification d’un épisode ne devient pas une contradiction. |
| Réconciliation des plans linguistiques | +2 | Drop, TMDB 1249213. Le plan français est stable avec 24 identités. Le plan anglais annonce 25 puis 24 au dernier feuillet, sans changement du nombre de pages. L’union contient 25 identités et préserve le candidat propre à chaque langue. Le test isolé vérifiait que le plan français suffisait à identifier l’œuvre. La version intégrée exige en plus la réconciliation par l’union. Les tests gardent le refus quand l’union est incomplète ou quand la réconciliation n’est pas demandée. |

Sources indépendantes par œuvre.

- *Un village français*, série française débutée en 2009, avec les sept saisons du même programme. [INA](https://catalogue.ina.fr/doc/TV-RADIO/TV_3926141.001/un-village-francais) · [TF1+](https://www.tf1.fr/tf1/un-village-francais)
- *Robin Hood*, film de Ridley Scott de 2010, et *Pil*, long métrage d’animation de 2021. La série d’animation ultérieure est une œuvre distincte. [Universal](https://www.universalpicturesathome.com/movies/robin-hood) · [Occitanie Films](https://www.occitanie-films.fr/catalogue-des-films/fiche-5742/) · [Federation Studios](https://federationstudios.com/federation-kids-family-strikes-deal-with-tat-productions-to-handle-worldwide-sales-of-the-new-3d-animated-series-pils-adventures/)
- *The Lowdown* saison 2, *Silent Night* (série polonaise, *Douce Nuit* dans les captures), et *Wild Cards* saison 3. [FX](https://www.fxnetworks.com/shows/the-lowdown/season-two-renewal) · [Apple TV](https://tv.apple.com/fr/show/silent-night/umc.cmc.6f2ulqjvsb1cw1ehxetq8wrz6?l=en) · [The CW](https://www.cwtvpr.com/the-cw/shows/wild-cards/episodes)
- *Drop*, film de Christopher Landon sorti en 2025. [Universal](https://www.universalpicturesathome.com/movies/drop)

## Coût, protections et limites

Sur les 258 parcours ayant le même résultat, la même image et les mêmes appels, la médiane V3 passe de 12,71 à 12,90 ms CPU, de 12,51 à 12,32 ms de durée et de 2 221 824 à 2 223 040 octets alloués. Ces mesures proviennent d’un rejeu apparié. Les 23 gains ajoutent deux lectures nettes de décision et 46 lectures de matérialisation. La résolution RSS intervient au budget existant et le rejeu ne démontre aucune économie sur les pages déjà consultées.

Six fichiers de production sont concernés. La comparaison avec le snapshot local de l’expérimentation de simplification précédente compte 107 lignes ajoutées et 20 retirées dans ces fichiers. Ce montant inclut les changements intermédiaires sur les années hypothétiques et l’alias présents dans la référence à 199 publications. Le writer, ses transactions et les protections manuelles n’ont pas été modifiés. Les 152 tests ciblés passent.

Il reste 59 releases sans publication, dont 28 collisions plausibles, six épuisements du budget et cinq cas classés `capture-unavailable`. Le rejeu complet n’a demandé aucune nouvelle clé HTTP. L’archive a reçu auparavant six réponses nécessaires aux variantes, dont deux réponses JSON et quatre images, pour un total de 1 653 entrées. Les mesures, les quatre essais isolés et le comparatif par release se trouvent dans `tools/parser-benchmark/local/m8-c3/c4-pragmatic/`, ignoré par Git. Les écritures de validation ont utilisé SQLite et le stockage temporaires.
