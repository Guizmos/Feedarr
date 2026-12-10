# Matching V3 — M4-G, calibration et qualification hors ligne

**Verdict GO pour ouvrir M5 et qualifier la collecte sous les budgets existants.** Les preuves actuelles justifient le maintien des coefficients, seuils et exigences de M4-F. L’activation de V3 reste soumise à une validation sur des pools complets et des identités vérifiées indépendamment. V2 reste actif. Aucun appel fournisseur ni rematching n’a été exécuté.

## Bilan M3 à M4

| Lot | Résultat vérifié |
| --- | --- |
| M3 | Les identités protégées sont conservées. Une collision, une couverture insuffisante ou un veto bloque la sélection, indépendamment du score. |
| M4-A | Le classement V3 conserve le score brut et la marge avant plafonnement. Le score affiché demeure borné. |
| M4-B/C | Les faits conservent propriétaire, portée et provenance. Les exigences par famille distinguent les preuves manquantes de celles qui ne s’appliquent pas. |
| M4-D/E | Les hypothèses temporelles gardent leur portée et leur état. Des homonymes ne sont séparés que si les preuves excluent chacun des rivaux plausibles. |
| M4-F | Le plan indique les preuves encore utiles et s’arrête sur les gardes, la couverture ou une tentative épuisée. Il ne modifie aucun résultat. |

Rejeu complet de **45 références** M4-A à M4-E, de **5 simulations M4-F** et de **2 contrôles d’associations manuelles**. Les 47 sorties déjà figées en M4-F sont identiques champ par champ. Les 52 résultats V2 complets concordent également avec ceux d’un binaire compilé depuis `HEAD` `3d6690de71760f0fe6bfec113c315404ef495895`, avant les changements M3/M4. L’inversion des pools et des premières diffusions produit la même sortie. Les cinq simulations couvrent une corroboration suffisante, une tentative insuffisante dupliquée, une première diffusion contradictoire, un budget épuisé et une projection de jeu disponible. Seule la corroboration suffisante permet la sélection dans ces simulations.

Le comparateur reçoit des contextes, des candidats et des preuves figés. Il compare le **ranker V2** et la **décision hors ligne V3**, sans reproduire les étapes actives de collecte, de résolution P6A ou de publication. Les associations manuelles servent de labels séparés. Les deux tests de protection les déclarent manuelles et laissent le pool vide.

## Corpus réel et qualité de décision

Les artefacts M0 comprennent 233 diagnostics d’absences, dont 181 avec trace de classement. Ils contiennent les sorties historiques et des projections de candidats, avec des couvertures inégales. Les 30 ambiguïtés persistées à deux scores d’évidence de 1,00 documentent la saturation du classement historique. Elles ne restituent pas les 30 pools complets nécessaires à une nouvelle décision.

| Famille et preuves observées | V2 → V3 | Lecture de qualité |
| --- | --- | --- |
| Films, 9 lignes | 6 ambiguïtés maintenues, 2 rejets maintenus, 1 rejet devenu abstention | Les 6 comprennent 4 collisions aveugles et 2 gardes manuelles. Pour *Normal* et *Annihilation*, les bonnes identités vérifiées restent dans des collisions à marge nulle. *The Running Man* et *Silent Night* conservent les homonymes. Leurs anciens mauvais choix manuels sont documentés séparément. |
| Séries, 3 lignes | 3 ambiguïtés maintenues | *The Americans*, *L’Impératrice* et *Mayans M.C.* demandent des premières diffusions indépendantes vérifiées. La correspondance du titre et d’un millésime hypothétique reste insuffisante. |
| Jeu, 1 ligne de contrôle | Acceptation du ranker sur la ligne isolée → abstention | *Returnal* garde le refus de couverture. Le parcours automatique V2 avait déjà refusé la collecte partielle. Cette ligne ne mesure ni une bonne identité V2 perdue, ni une erreur V2 évitée. |
| Spectacle unitaire, 1 exclusion | Rejet maintenu | *Kokoriko* exclut l’ID historique discordant. La publication d’origine demeure inconnue. |
| Anime, audio, imprimé, BD, émission et spectacle récurrent | Pas de comparaison réelle labellisée | Les scénarios disponibles pour ces familles vérifient les mécanismes sur des fixtures synthétiques. |

Dans les contrôles historiques isolés de *Cash*, *Deux sur la balançoire*, *Docteur* et *Kokoriko*, les deux politiques écartent l’ID discordant. *Deux sur la balançoire* passe d’un rejet du ranker à une abstention de la voie exacte, sans sélectionner d’identité. Pour *Normal* et *Annihilation*, les labels M0 reposent sur une vérification indépendante et les décisions aveugles restent ambiguës. **Aucune identité correcte supplémentaire, mauvaise association introduite ou évitée, ni identité correcte V2 refusée par V3 n’est démontrée par les comparaisons réelles.** Le nombre de décisions évaluables avec une vérité indépendante demeure trop faible pour estimer des taux. Les autres choix manuels et les associations historiques ne servent à aucun calcul de précision.

Sur les 31 références synthétiques, trois cas passent d’une ambiguïté V2 à une acceptation V3. Les retenues V3 démontrent notamment des exigences de titre propriétaire, de portée TV, d’édition PC et d’identifiant d’imprimé. Une amélioration numérique seule ne compte pas comme un gain d’identité.

| Famille synthétique | Acceptation V2 → V3 | Ambiguïté V2 → V3 |
| --- | --- | --- |
| Film, 4 cas | 3 acceptations, 1 abstention | — |
| Série, 10 cas | 2 acceptations, 4 abstentions | 2 acceptations, 2 abstentions |
| Émission et spectacle récurrent, 2 cas | 2 acceptations | — |
| Spectacle unitaire, 1 cas | 1 acceptation | — |
| Jeu, 9 cas | 2 acceptations, 3 abstentions | 1 acceptation, 3 abstentions |
| Anime, audio, BD et imprimé, 5 cas | 4 acceptations, 1 abstention | — |

Les collisions vidéo démontrées résistent à une meilleure représentation du score. Par exemple, *Normal* et *Annihilation* gardent une marge brute nulle. Sur les projections TV, *The Americans* garde aussi une marge nulle et son rival sans année. Les scénarios jeux illustrent une marge brute retrouvée de 0,04 après un affichage saturé et une marge de 0,10 qui ne lève pas la collision M3. Les acceptations TV par premières diffusions indépendantes passent par les preuves de même portée, même lorsque le ranker reste ambigu.

## Parsing des corrections manuelles

La base locale a été lue en **lecture seule**. Le snapshot contient 198 releases associées manuellement, 175 entités et 190 releases de sources actives. Les 8 titres marqués comme corrigés sont les valeurs actuelles, donc leur brut d’origine reste non évaluable. Aucune identité choisie manuellement, année issue d’une fiche associée ou protection persistée n’a été injectée dans la génération des requêtes. Les labels sont conservés dans le fichier de référence local séparé. Les 198 choix sont non vérifiés indépendamment dans ce snapshot.

Les 124 titres du corpus manuel figé M0 ont aussi été rejoués. Ils partagent 88 couples release et titre brut avec la lecture locale, soit **234 couples distincts** au total. La comparaison locale porte sur les 9 champs effectivement persistés sur les releases. Le parseur fournit également les valeurs et qualifications qui ne sont pas persistées, sans les compter comme des écarts. La projection M0 ne porte que sur les 5 champs disponibles dans son export manuel. Les requêtes actuelles sont tracées avec leur route et leur provenance. Les requêtes historiques absentes ne sont pas reconstituées.

| Ensemble | Écarts observés | Exemple et lecture |
| --- | --- | --- |
| Local, 198 lignes | 8 releases modifiées, dont 6 sur `Source` et 2 sur `TitleClean` | `WEB` est désormais reconnu sur deux spectacles et quatre lignes de *Traces*. Deux releases de *Mario Kart 8 Deluxe* perdent correctement `v4 0 1` et conservent encore `Recomp` dans le titre et la requête. Le marqueur de recompilation résiduel est reproduit. Son impact sur la sélection n’est pas évalué. |
| M0, 124 lignes | 3 écarts de titre | Les deux lignes Mario ci-dessus sont déjà comptées localement. Le titre d’*Avatar* perd le libellé d’édition historique, avec conservation de l’œuvre dans le titre actuel. |
| Titres courts et numériques, 48 variantes synthétiques | Les titres attendus sont conservés | `V`, `X`, `9`, `It`, `Ça`, `1917`, `2012` et `1984` ont été essayés en film et série, seuls, suivis de marqueurs vidéo et avec une année délimitée. Aucun chiffre intrinsèque du titre n’a été retiré. |

**V (1983), release `116003`.** La valeur stockée après correction est `V`, sans année de release. Le parseur et la requête TV actuels donnent `V`. La fiche manuelle TMDB TV `14141` date de 1983. Le témoignage indique que le titre initial contenait 1983 et que le nettoyage affichait « V 1983 ». Le brut complet initial demeure inconnu. Parmi cinq variantes synthétiques, `V 1983` reproduit le titre nettoyé `V 1983` et une requête sans année qualifiée. `V.1983.S01E01.FRENCH.1080p.WEB-DL` conserve ce titre principal et propose une seconde requête `V` avec 1983 hypothétique. `V (1983)` sépare l’année comme indice parsé. Les variantes techniques sans marqueur S/E rejouées séparent le titre avec une année hypothétique. Ce résultat borne la reproduction. La variante historique exacte et la cause de la décision automatique restent inconnues.

**Frankenstein (2025), release `115119`.** Le titre brut actuel porte 2025 et le parseur garde *Frankenstein*, année 2025, avec la même requête film. L’association TMDB film `1062722` est protégée. Les pools automatiques de *V* et *Frankenstein* restent indisponibles. Aucun changement de parsing ou de requête n’a été livré dans ce lot.

## Calibration et suites M5/M7

L’échantillon ne permet pas une séparation exploitable entre calibration et validation réelle. Les 2 contrôles positifs indépendants, les exclusions isolées et les 31 scénarios synthétiques justifient les invariants. Ils ne permettent ni de choisir un seuil ni de mesurer son surapprentissage. Les coefficients, les seuils et les exigences M4-C/M4-E sont donc maintenus.

- **Années absentes.** Un film sans millésime peut déjà être admissible avec une identité de release vérifiée. Le refus restant sans période fiable doit être testé sur des identités indépendamment attestées. Pour *V*, il faut une capture du titre original et du pool homonyme avant d’attribuer l’abstention au parsing ou à la politique.
- **Structures TV.** Les fixtures qualifient le réemploi d’un identifiant d’épisode déjà vérifié. Elles ne quantifient pas les bonnes associations perdues lorsque l’enrichissement manque. Il faut conserver séparément les identifiants de programme, la saison, l’épisode, la diffusion et la première diffusion indépendante, ainsi que l’état réel de disponibilité du témoin.
- **Rivaux incomplets et jeux.** Une année ou édition inconnue ne vaut pas contradiction. Il faut capturer les rivaux de même titre, leurs dates originales et locales, plateformes, éditions et relations, en conservant les preuves de couverture et les champs explicitement absents. Pour IGDB, vérifier les pools exacts et leurs limites avant toute extension. P0-B reste en observation.
- **Validation tenue à part.** En M5, conserver la requête, sa portée, le pool avant et après enrichissement, les motifs d’absence et les compteurs d’appels. En M7, constituer des labels indépendants incluant acceptations, erreurs, abstentions et homonymes. Séparer calibration et validation par identité canonique ou groupe d’homonymes, afin que deux releases d’une même œuvre ne se retrouvent pas de part et d’autre. Les captures non complètes restent non évaluables pour la sélection finale.

## Qualification technique et coûts

La revue du diff conserve le ranker commun et les garde-fous M3. Les consommateurs V3 restent dans le runner hors ligne. Les constantes nommées pour TV et Jikan conservent exactement leurs limites. La voie exacte réévalue certains couples requête–candidat déjà évalués pour le classement. Le vecteur sérialise chaque fait en JSON, puis sérialise à nouveau l’observation pour produire une clé de déduplication et d’ordre. Ces coûts sont évitables lors du raccordement futur, sous réserve de préserver les évaluations par requête et la déduplication canonique des preuves. Les diagnostics et le plan d’enrichissement s’ajoutent après la décision. Le lot n’a introduit aucun nouveau chemin actif ni refonte de ces composants.

Mesure locale en Release sous .NET 10.0.15 Arm64, avec compilation tiercée désactivée. Même corpus de 45 références pour chaque mesure. Quatre passes de chauffe par mode, puis neuf mesures de 2 700 décisions par mode. L’ordre des modes tourne entre mesures et le GC de préparation se fait hors chronométrage. Les entrées sont en mémoire et la mesure inclut les allocations sur le thread de décision.

| Parcours | Médiane par entrée | Min.–max. | Octets alloués par entrée |
| --- | ---: | ---: | ---: |
| Ranker V2 | 9,281 µs | 9,148–9,341 µs | 13 701 |
| Décision V3 | 211,915 µs | 211,071–218,625 µs | 148 332 |
| Décision V3 avec qualification et plan M4-F | 222,746 µs | 222,301–228,212 µs | 154 081 |

La décision V3 mesurée comprend la préparation de l’interprétation du titre, l’évaluation commune et la construction du vecteur et des décisions exacte et par famille. Sur ces pools, elle coûte environ 23 fois le temps et 11 fois les allocations du ranker V2 seul. Le mode complet ajoute environ 11 µs et 5,7 ko par entrée au mode décision. Les mesures caractérisent le coût local du rejeu sur des pools figés de petite taille. Elles excluent la collecte, la persistance et la sérialisation des sorties du runner.

**Tests et vérifications.** 3 284 tests backend réussis. Les 47 tests Python Parsing/Identification et les 3 tests du comparateur Matching passent. Le CLI historique passe 12 tests sur 13. Le test `test_offline_compare_uses_existing_comparator` dépend de `matchingReplayComparison.js`, déjà absent de la base Git. Son erreur `comparison_inputs_invalid` était reproduite sur la base de qualification M2-F. Les deux scripts CLI sont inchangés. Le build Release de la solution et du runner ainsi que `git diff --check` passent.

SDK `10.0.404`, base Git `3d6690de71760f0fe6bfec113c315404ef495895`. Empreinte SHA-256 des 45 entrées de mesure et comparaison `638ed1cea447e68093e051b9fb934bc086b4e4696c5bcceaca1b34898d309527`. Empreinte du snapshot manuel réduit `2f97feb11072b3b2f8c2b9db4b1e30b77e69d25d80baf3f58afab4eddead637c`. Le SHA-256 est celui de l’export ciblé, pas celui de la base ouverte. Les preuves et mesures restent dans `tools/parser-benchmark/local/m4-g/`, artefacts locaux ignorés. Le snapshot exact du 10 décembre de M2-A reste absent. Les 444 groupes suspects et l’origine inconnue des associations historiques discordantes demeurent des limites.

## Périmètre publiable

La liste est calculée contre la base Git et inclut les fichiers non suivis. L’index est vide. Les captures, bases, exports, binaires et scripts privés restent ignorés.

### Matching V3, lot publiable (31 fichiers)

- `docs/matching-v3-corpus.fr.md`
- `docs/matching-v3-m3.fr.md`
- `docs/matching-v3-m4-a.fr.md`
- `docs/matching-v3-m4-b.fr.md`
- `docs/matching-v3-m4-c.fr.md`
- `docs/matching-v3-m4-d.fr.md`
- `docs/matching-v3-m4-e.fr.md`
- `docs/matching-v3-m4-f.fr.md`
- `docs/matching-v3-m4-g.fr.md`
- `docs/matching-v3-roadmap.fr.md`
- `src/Feedarr.Api.Tests/AdaptiveEnrichmentPlannerTests.cs`
- `src/Feedarr.Api.Tests/ExactIdentityPolicyTests.cs`
- `src/Feedarr.Api.Tests/HomonymPolicyTests.cs`
- `src/Feedarr.Api.Tests/MatchingContradictionPolicyTests.cs`
- `src/Feedarr.Api.Tests/MatchingEvidenceVectorTests.cs`
- `src/Feedarr.Api.Tests/MatchingFamilyPolicyTests.cs`
- `src/Feedarr.Api.Tests/RawMatchingScoreTests.cs`
- `src/Feedarr.Api/Services/Matching/AdaptiveEnrichmentPlan.cs`
- `src/Feedarr.Api/Services/Matching/ExactIdentityPolicy.cs`
- `src/Feedarr.Api/Services/Matching/GameCandidateAdapter.cs`
- `src/Feedarr.Api/Services/Matching/HomonymPolicy.cs`
- `src/Feedarr.Api/Services/Matching/JikanCandidateAdapter.cs`
- `src/Feedarr.Api/Services/Matching/MatchingContradictionPolicy.cs`
- `src/Feedarr.Api/Services/Matching/MatchingEvidenceVector.cs`
- `src/Feedarr.Api/Services/Matching/MatchingFamilyPolicy.cs`
- `src/Feedarr.Api/Services/Matching/PremiereCorroboration.cs`
- `src/Feedarr.Api/Services/Matching/SearchCandidateRanker.cs`
- `src/Feedarr.Api/Services/Matching/TelevisionEvidence.cs`
- `src/Feedarr.Api/Services/Matching/TelevisionScopeQualification.cs`
- `tools/parser-benchmark/IdentificationRunner/ExactComparison.cs`
- `tools/parser-benchmark/IdentificationRunner/Program.cs`

### Retro Fetch, correctif indépendant (9 fichiers)

- `src/Feedarr.Api.Tests/PostersControllerThumbTests.cs`
- `src/Feedarr.Api/Controllers/FeedController.cs`
- `src/Feedarr.Api/Controllers/PostersController.cs`
- `src/Feedarr.Api/Controllers/SystemApiCore.Stats.cs`
- `src/Feedarr.Api/Data/Repositories/ReleaseRepository.cs`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/SettingsProviders.jsx`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/SettingsTooltips.test.mjs`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/hooks/useExternalProviderInstances.js`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/useSettingsController.js`

### Rétention, correctif indépendant (23 fichiers)

- `src/Feedarr.Api.Tests/ConfigurationBackupTests.cs`
- `src/Feedarr.Api.Tests/DerivedStoreResourceTests.cs`
- `src/Feedarr.Api.Tests/HistoryMaintenanceTests.cs`
- `src/Feedarr.Api.Tests/HistoryRetentionTests.cs`
- `src/Feedarr.Api.Tests/MaintenanceSettingsValidationTests.cs`
- `src/Feedarr.Api.Tests/RetentionServiceTests.cs`
- `src/Feedarr.Api/Controllers/MaintenanceController.cs`
- `src/Feedarr.Api/Controllers/SettingsController.cs`
- `src/Feedarr.Api/Data/Repositories/ReleaseRepository.DerivedStoreRetention.cs`
- `src/Feedarr.Api/Data/Repositories/ReleaseRepository.HistoryRetention.cs`
- `src/Feedarr.Api/Data/Repositories/SettingsRepository.cs`
- `src/Feedarr.Api/Models/Settings/MaintenanceSettings.cs`
- `src/Feedarr.Api/Services/Backup/Configuration/ConfigurationSchema.cs`
- `src/Feedarr.Api/Services/HistoryCleanupReport.cs`
- `src/Feedarr.Api/Services/HistoryMaintenanceWorker.cs`
- `src/Feedarr.Api/Services/RetentionService.HistoryCleanup.cs`
- `src/Feedarr.Api/Services/RetentionService.Maintenance.cs`
- `src/Feedarr.Api/Services/RetentionService.cs`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/AutomaticHistoryMaintenance.jsx`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/HistoryRetentionMaintenance.jsx`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/__tests__/AutomaticHistoryMaintenance.test.mjs`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/hooks/__tests__/useMaintenanceSettings.persistence.test.mjs`
- `src/Feedarr.Web/feedarr-web/src/pages/settings/hooks/useMaintenanceSettings.js`
