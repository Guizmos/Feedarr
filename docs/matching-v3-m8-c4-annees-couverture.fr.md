# Feedarr — M8-C4, années hypothétiques et couverture

## Décision intégrée

Une année hypothétique de série reste un indice. Lorsqu’un titre officiel exact correspond à une identité de type compatible et que la structure de série demandée est vérifiée, l’absence d’une seconde date de première diffusion n’empêche plus l’admission de ce programme. La règle ne qualifie pas l’année supposée comme année de l’œuvre. Elle laisse les vérifications de portée en place et refuse les contradictions fortes, les dates observées incompatibles, les revendications RSS discordantes et les collisions non résolues. Le repli vers le scoring reste inchangé. [Admission exacte](../src/Feedarr.Api/Services/Matching/ExactIdentityPolicy.cs) · [Contre-épreuves](../src/Feedarr.Api.Tests/ExactIdentityPolicyTests.cs)

Les 14 propositions de l’expérience précédente portaient sur six programmes. Le rejeu complet qualifie trois admissions, qui couvrent aussi les trois gains du repli expérimental vers le scoring. Les onze autres propositions, pour The Lowdown, Silent Night et Wild Cards, ont un rival encore plausible dans le pool. Plusieurs rivaux manquent d’une date ou d’un épisode vérifié. Cette absence ne prouve pas une incompatibilité. La règle de collision reste donc appliquée.

| Release | Identité admise | Vérification indépendante |
|---|---|---|
| 135303 · Lovers of Music | TMDB 61182 | KBS donne le titre international, le programme de 2014 et la distribution qui le distinguent. [KBS World](https://kbsworld.kbs.co.kr/program/view.php?pg_seq=828) |
| 134842 · Juste nous deux, S02 | TMDB 92762 | Le distributeur atteste la série de 2019 à 2021 et ses deux saisons. [HG Distribution](https://hgagnondistribution.com/fr/titre/juste-nous-deux/) |
| 772 · Connasse | TMDB 124204 | Le producteur atteste la shortcom avec Camille Cottin diffusée sur Canal+ en 2013/2014. [Silex Films](https://www.silexfilms.com/television/fiction/connasse/) |

Le premier passage a isolé une seule preuve de matérialisation absente, l’image JPEG de Lovers of Music. Le runner existant l’a capturée avec HTTP 200 et a publié le poster sur SQLite et stockage temporaires. Les deux autres posters étaient déjà entièrement rejouables.

## Couverture, 51 arrêts avant adjudication

La référence de départ a 196 publications et 85 sorties sans identité. Sur les 51 arrêts avant adjudication, 28 sont des collisions signalées par le collecteur film et un arrêt porte le motif agrégé routage ou protection. Les **22** autres sont ventilés ci-dessous. Le relevé par release part des requêtes réellement émises et des corps archivés.

| Cause | Releases | Effet observé sur les sorties |
|---|---:|---|
| Budget de recherche | 8 | Les fenêtres annoncées excèdent le budget. Plusieurs titres exacts apparaissent dans le préfixe, dont H, 12 12 12, Robin Hood, Pil et Men. |
| Collecte TV invalide ou incomplète | 8 | Un village français, intégrale et saisons. TMDB 35046 et TVmaze 5900 donnent le même IMDb `tt1288631` et deux TVDB différents, respectivement 473814 et 211941. La liaison intercatalogues est refusée par `tv_external_identity_conflict`. |
| Identité répétée entre pages | 3 | Deux variantes de Sundays et Dune. Une répétition consomme un emplacement annoncé et peut masquer une identité distincte. |
| Métadonnées de pagination changeantes | 2 | Deux variantes de Drop. Le plan anglais annonce 25 résultats sur la première page et 24 sur la seconde. |
| Sonde terminale IGDB non vide | 1 | Cyberpunk 2077. La fenêtre découverte ne certifie pas son terme. Le traitement relève aussi du lot jeux PC. |

### Variantes de collecte sur les 22 témoins

| Variante expérimentale | Résultat et décision |
|---|---|
| Dédupliquer les IDs répétés entre pages | **0/3 couvert** par simple déduplication du plan fautif. Sundays conserve 39 IDs après deux pages anglaises annoncées à 81. Le plan français est complet à 81. Pour Dune, le plan français de l’année visée contient 59 IDs après trois pages sur quatre, pour 63 annoncés. Les doublons entre plans sont déjà réunis lors de la projection. Maintenir le refus lorsque la répétition retire l’attestation de couverture. |
| Couvrir uniquement le titre et l’année pertinents | L’archive présente un plan français complet pour **2/2 variantes Drop**, avec un exact de 2025, et un plan anglais incohérent. Dune et Men gardent des fenêtres pertinentes incomplètes. Le test fournit une piste pour Drop. Il ne démontre pas l’équivalence de portée d’un seul plan de langue. |
| Continuer avec les candidats disponibles au plafond | Les préfixes des huit requêtes hors budget ont été inspectés. Ils exposent l’exact visible de H, ainsi que l’identité 12 12 12 dans la requête utile. Robin Hood montre aussi treize IDs exacts de plusieurs années. Un résultat visible ne prouve pas que le fournisseur a couvert les homonymes pertinents derrière le plafond. Aucune admission sur préfixe n’est intégrée. |
| Résoudre directement un claim RSS TMDB | Les fiches archivées fournissent **deux films** hors budget, Robin Hood et Pil, dont l’ID, le type, le titre officiel, l’année de l’œuvre et l’IMDb concordent. Les variantes datées de 12 12 12 demandent une qualification différente, et Un village français conserve son désaccord de liens déjà observé. La voie directe reste expérimentale. La preuve candidate est mesurée séparément de la couverture des rivaux. |

Ces sondes n’entraînent aucun appel fournisseur supplémentaire. Elles sont conservées dans `coverage-probes.json`, avec la liste des IDs exacts, les plans présents, leur cardinalité et les checks des fiches directes. Aucun plafond ni contrôle global de collision n’est modifié.

## Rejeu final et coûts

| Parcours sur 281 | Posters publiés | Sorties sans identité | Opérations logiques de décision | Opérations logiques de matérialisation | Accès HTTP simulés |
|---|---:|---:|---:|---:|---:|
| V2 | 243 | 38 | 711 sur 107 lignes instrumentées | Non exposées | 1 773 |
| V3 de référence | 196 | 85 | 1 242 | 392 | 1 770 |
| V3 avec année hypothétique contextualisée | 199 | 82 | 1 242 | 398 | 1 776 |

Les **3 gains** sont corroborés indépendamment et matérialisés. Les 196 publications antérieures gardent leur identité et l’empreinte de leur affiche. Aucun autre résultat d’identité n’a changé, et aucune erreur n’a été introduite parmi les différences vérifiées. L’archive compte 1 647 réponses et le rejeu complet n’a ni clé manquante ni transport réseau. V2 reste au même résultat.

Sur **278 parcours à travail équivalent**, avec les mêmes résultats, opérations et accès, le CPU médian passe de **12,92 à 12,67 ms** et les allocations médianes de **2 196 228 à 2 189 324 octets**. Les variations correspondent à deux passes locales et ne permettent pas de conclure à un gain de vitesse. Sur les trois parcours modifiés, le coût de décision reste à 18 opérations. Les six accès supplémentaires relèvent de la matérialisation.

Les **132 tests ciblés** passent, dont les cas de contradiction temporelle observée, de claim discordant, de portée absente, d’homonyme et de raccordement V3. Les associations manuelles, protections transactionnelles, le writer et la génération des requêtes sont inchangés.

Le dossier privé `tools/parser-benchmark/local/m8-c3/c4-coverage/` conserve la référence à 196, l’unique capture complémentaire, le CSV par release et les mesures. Les périmètres M8-C5, M8-C6 et M8-D sont restaurés dans la roadmap, avec M8-D avant M7. Aucun rematching, aucune écriture en base active, aucun commit ni push. [Roadmap](matching-v3-roadmap.fr.md)
