# Matching V3 — M5-C, collecte vidéo à budget constant

P2 et M5-A/B étaient publiés sur `dev` au SHA `e1fd6655b83262d79a536ee24e120b6d5f441bf5`. La CI de ce SHA était verte avant le lot. [GitHub Actions — CI #80](https://github.com/Guizmos/Feedarr/actions/runs/48641423826)

Le plan hors ligne conserve les 12 appels maximum et réemploie le collecteur vidéo, la projection TMDB, l’enrichisseur de titres et le lecteur d’historique de sortie. Au même coût en appels qu’en M5-A, il obtient deux historiques de sortie pour *Annihilation*. Il en obtient quatre pour *Frankenstein*, en utilisant quatre des six places qui restaient disponibles. Les nouvelles preuves établissent des collisions d’année originale. Les quatre décisions restent en abstention.

## Répartition du budget

1. **Recherche et pagination.** Le plan termine la collecte vidéo avant de dépenser des appels en enrichissement. Le plafond de 12 inclut la pagination, le repli général, les alias et les historiques. La signature partagée garde la possibilité d’extension du parcours V2 et la limite stricte s’applique au plan hors ligne M5-C. Une pagination tronquée, incohérente ou en dépassement bloque le plan. Les champs vides et les divergences entre fiches restent visibles.
2. **Locales.** Les plans strictement identiques sont dédupliqués par le collecteur existant. FR et EN sont toutes les deux lues et projetées avec leur provenance. Des ensembles d’IDs égaux dans les captures M5-A peuvent porter des titres différents. Aucun appel de locale ou de pagination distinct n’a été supprimé. Pour Drop, le coût de la fenêtre connue ne laisse aucune place à l’enrichissement. Une autre stratégie de recherche devrait démontrer une couverture équivalente, notamment pour les dates voisines et les candidats dont la date primaire est absente.
3. **Enrichissement.** Le plan identifie les rivaux de la voie exacte sur le pool complet. Il réunit leurs historiques et les alias demandés par l’enrichisseur existant. Pour les IDs qui se recouvrent, une lecture TMDB combinée apporte les deux preuves. L’ordre ne dépend pas de la popularité. Le plan n’entame le lot d’historiques que s’il peut couvrir tous les rivaux identifiés et les alias prévus avec les places restantes. Il conserve les appels d’alias existants qui ne sont pas remplacés par une réponse combinée valide. Si une réponse incomplète consomme la dernière place réservée et empêche un alias nécessaire, la décision perd son attestation de couverture.
4. **Provenance.** Une divergence attestée de propriétaire du bloc d’alias, d’identité, de titre original, de date primaire ou un IMDb commun dans deux historiques validés bloque le plan. La date primaire inconnue reste une absence de preuve. Les historiques gardent l’ID auquel ils se rapportent et leur année originale qualifiée par le lecteur P6A. Ils ne remplacent ni l’année primaire projetée ni la provenance du titre. Après enrichissement, la voie exacte est réévaluée pour vérifier que tous les rivaux encore plausibles disposent d’un historique avant de qualifier la portée de l’année.

Le résultat historique sert à expliquer le potentiel discriminant de la collecte. Il n’autorise pas à convertir une meilleure séparation temporelle en identité acceptée. V3 conserve la chaîne de décision hors ligne et P2. V2 conserve son plan actif, ses seuils, ses décisions et ses protections.

## Rejeu et mesures

Les pages de recherche FR/EN et les métadonnées des candidats viennent des quatre captures M5-A. Les quatre réponses d’alias d’Annihilation encore requises sont reconstruites à partir des alias rattachés de la capture. Seules six lectures TMDB combinées étaient nouvelles, espacées d’au moins une seconde. Elles ont toutes répondu HTTP 200. Aucun nouvel accès aux recherches ni aux pages, et aucune identité manuelle injectée.

| Témoin | Recherche et couverture | Appels M5-A → M5-C | Preuves et décisions |
| --- | --- | --- | --- |
| Drop | 87 identités, cinq rivaux conservés. Douze pages sur six plans. | 12 → 12 | Historique hors budget, marge V2 et V3 de 0,04 conservée. Bonne identité en tête, abstention V2 et V3. |
| Annihilation | Six identités et deux rivaux conservés. Six pages. Les ensembles d’alias rattachés restent identiques. | 12 → 12. Six alias deviennent deux lectures combinées et quatre lectures d’alias. | `300668` et `883188` ont tous deux 2018 pour année originale qualifiée. La collision persiste en V2 et V3. Deux preuves de plus pour le même nombre de transports. |
| Frankenstein | 29 identités, quatre rivaux conservés. Six pages. Onze alias supplémentaires observés dans les lectures combinées. | 6 → 10. Quatre lectures combinées, deux places libres. | `1062722`, `1550678` et `1561850` partagent 2025, `1233491` est qualifié 2024. L’année sépare le voisin et laisse trois homonymes de même année. Abstention V2 et V3. |
| Normal | 53 identités, six rivaux de même année conservés. Dix pages. | 10 → 10 | Deux places disponibles pour six historiques nécessaires. Le plan ne lance pas un sous-ensemble arbitraire. Abstention V2 et V3. Les preuves individuelles d’année originale restent non évaluables. |

| Transport hors régulation | M5-A mesuré | M5-C à froid, estimation mixte |
| --- | ---: | ---: |
| Drop | 266 ms | 266 ms |
| Annihilation | 1 685 ms | 1 716 ms |
| Frankenstein | 303 ms | 857 ms |
| Normal | 1 407 ms | 1 407 ms |

L’estimation additionne les temps M5-A des pages et alias conservés aux six mesures d’historique M5-C. Les deux historiques d’Annihilation totalisent 355 ms et les quatre de Frankenstein 554 ms. Les mesures datent de deux sessions et excluent l’attente entre requêtes. Elles ne démontrent pas un gain de latence. L’amélioration mesurée porte sur la quantité de preuves utiles et la qualification des abstentions. Aucune nouvelle identité correcte ni mauvaise association évitée ou introduite n’a été démontrée.

**Validation.** Les 132 tests ciblés passent, dont les fixtures d’homonymes, de dates locales, d’année inconnue, de pagination incomplète et de conflits d’alias ou d’IMDb. Les 52 sorties M4-G avec P2 sont identiques dans les deux ordres de pool. Le build Release de la solution et du runner ainsi que `git diff --check` passent.

Les captures réduites, les résultats et le diff de revue sont ignorés sous `tools/parser-benchmark/local/m5-c/`. Le trousseau a été lu en mémoire. La copie de configuration est retirée après qualification. Aucune écriture dans la base active, aucun changement de seuil, aucune publication ou activation V3. M5-D reste à démarrer.

## Fichiers à revoir

- `src/Feedarr.Api/Services/Posters/MovieEvidenceCollector.cs` et `src/Feedarr.Api.Tests/MovieEvidenceCollectorTests.cs`.
- `src/Feedarr.Api/Services/Posters/MovieYearSearchCollector.cs` et `src/Feedarr.Api/Services/Posters/VideoSearchCollector.cs`.
- `src/Feedarr.Api/Services/Posters/MovieExactYearPriority.cs` et `src/Feedarr.Api/Services/Matching/MovieTitleCandidates.cs`.
- `docs/matching-v3-m5-c.fr.md`.

## Revue corrective

- **M5-C-01.** La fixture `Alpha II / Alpha 2` reproduit le diagnostic « année partagée » après qu’un alias permet à l’identité de release vérifiée d’exclure le rival. La qualification utilise désormais uniquement les identités encore pertinentes après réévaluation de la voie exacte. Les historiques d’identités exclues restent dans les observations.
- **M5-C-02.** La fixture à deux fiches TMDB portant le même IMDb reproduit la perte du conflit lorsque la date d’une des fiches est invalide. Une fiche TMDB de type film, rattachée par son ID et son titre original, peut attester le lien IMDb indépendamment de la qualification de l’année. Les divergences d’identité, de type, de titre, de date primaire connue ou de propriétaire de bloc restent bloquantes. La procédure V2 garde son lecteur et sa politique existants.
- **M5-C-03.** La fixture révèle un troisième homonyme par alias après trois recherches, deux historiques et un alias, avec six appels encore disponibles. Le plan conserve ce rival, signale l’historique restant absent et s’abstient. Cette limite du passage unique ne justifie pas de relance implicite dans M5-C. Pour M5-D, réévaluer les besoins sur les identités encore plausibles, dédupliquer les preuves déjà essayées et vérifier que le coût du complément tient dans le budget restant avant une nouvelle passe.

Les tests couvrent aussi le repli d’alias après une réponse combinée invalide, son arrêt au douzième appel et la protection manuelle sans transport. La suite ciblée passe **162 tests**. Les sorties des quatre témoins M5-C et des 52 références M4-G avec P2 restent identiques. Build Release et `git diff --check` réussis. Aucun nouvel appel fournisseur.
