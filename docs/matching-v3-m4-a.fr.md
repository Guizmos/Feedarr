# Matching V3 — M4-A, score brut, score affiché et marge

M4-A ajoute une projection de score réservée au rejeu hors ligne. Les deux modes partagent l’évaluation du titre, du type, de l’année, des corroborations, des contradictions et des doublons. Les coefficients, les seuils globaux et l’exception de marge P7 restent ceux de la politique passée au ranker. Les quatre issues M3 restent prioritaires. Le score V3 décide uniquement quand M3 renvoie `ScoringAllowed`.

## Score et marge

| Mesure | V2 actif | V3 hors ligne |
| --- | --- | --- |
| Contributions | Similarité × 0,80, type +0,10, classe de corroboration +0,10 au plus une fois, année exacte +0,10 ou proche +0,06 | Identiques |
| Score de tri | Base bornée à 1 et arrondie à six décimales, puis ajout éventuel de 0,10 RSS dans `EvidenceScore` | Base et RSS additionnés avant toute borne et tout arrondi d’affichage |
| Score affiché | `Confidence` historique, borné à 1 | Score brut borné à [0, 1] et arrondi à six décimales |
| Seuil d’acceptation | `Confidence` | Score brut |
| Marge | Écart des deux premières identités non rejetées selon `EvidenceScore` | Même règle avec le score brut |

L’ajustement RSS exige toujours la concordance d’identité et de synopsis officiel. Il ne neutralise aucune contradiction. Une ligne rejetée reste visible dans les diagnostics. Une identité encore plausible, même ambiguë ou sans année, reste dans le calcul de marge. Avec moins de deux identités non rejetées, la marge est absente. À égalité brute, la clé canonique ordonne les lignes pour stabiliser la sortie et la marge reste nulle.

## Comparaison sur les preuves figées

Le mode `exactComparison` du runner existant ajoute `V2Margin`, les scores bruts et affichés V3, la marge V3 et le résultat du scoring seul. Les champs `Exact`, `Decision` et `SelectedIdentity` rendent visible la décision effective après application de M3.

Les 12 entrées M3 donnent les mêmes résultats V2 complets qu’avant M4-A, y compris les scores, les raisons et l’ordre des candidats. L’issue exacte, la décision effective et l’ID sélectionné sont identiques sur les 12 entrées. Les comparaisons portent sur des projections de captures ou des contrôles isolés, avec les limites de couverture détaillées en M3. [Bilan M3](matching-v3-m3.fr.md)

| Projections réelles, deux premiers scores utiles | Score de tri et affichage V2 | Brut et affichage V3 | Marge V2 → V3 | Décision V3 |
| --- | --- | --- | --- | --- |
| Normal, Annihilation | 1,00 / 1,00 | 1,00 / 1,00 | 0 → 0 | Collision |
| The Running Man, Silent Night | 1,00 / 1,00 | 1,00 / 1,00 | 0 → 0 | Collision |
| The Americans | 0,90 / 0,90 | 0,90 / 0,90 | 0 → 0 | Collision, dont un rival sans année |
| L’Impératrice, Mayans M.C. | 0,90 chacun | 0,90 chacun | Absente | Corroboration insuffisante |

Sur ces projections, le tri V2 et V3 donne le même ordre. Les quatre associations historiques discordantes restent exclues. Returnal garde le refus de couverture et les deux protections manuelles restent prioritaires. Les traces historiques M0 contiennent 30 cas à deux scores de tête de 1,00 parmi les ambiguïtés persistées. Les traces restantes documentent le plafonnement observé et ne restituent pas les pools complets avec le contexte et les preuves nécessaires au recalcul. Les collisions vidéo du tableau sont évaluables sur leurs rivaux observés. Elles ne démontrent aucun gain de rappel.

## Contre-épreuves synthétiques

| Cas | V2 | V3 brut et affichage | Effet |
| --- | --- | --- | --- |
| Année exacte contre année proche, deux jeux PC | 1,00 et 1,00, marge 0 | 1,10 et 1,06, affichés 1,00, marge 0,04 | Le tri retrouve l’année exacte. La marge reste sous le seuil existant. |
| Année exacte contre année inconnue, scoring autorisé | 1,00 et 1,00, marge 0 | 1,10 et 1,00, affichés 1,00, marge 0,10 | Le scoring peut accepter sur cette fixture. |
| Même comparaison avec deux titres officiels exacts | 1,00 et 1,00, marge 0 | 1,10 et 1,00, marge 0,10 | Le scoring seul accepte. La collision M3 impose l’abstention effective. |
| Égalité réelle | 1,00 et 1,00, marge 0 | 1,10 et 1,10, marge 0 | Ordre canonique, aucune sélection. |
| Arrondi seul | Deux scores de tri à 0,940000 | Écart brut de 0,00000037, même affichage de 0,940000 | L’affichage ne retire aucune précision à la marge. |
| Corroboration TV et RSS | `EvidenceScore` 1,10, affichage 1,00 | Brut 1,20, affichage 1,00 | Contribution RSS comptée une fois. Le veto de saison reste bloquant. |

Une meilleure marge ne confirme aucune identité historique. Les décisions synthétiques vérifient la mécanique du score. La validation des coefficients et des seuils reste en M4-G.

## Validation

153 tests backend ciblés passent, dont les fixtures de score, M3, ranker V2, RSS, P6A et P7. Le runner Release a rejoué 18 entrées, dont les 12 références M3, 2 projections film supplémentaires et 4 contre-épreuves synthétiques. L’inversion du pool de chaque entrée a produit une sortie identique. Les résultats privés restent dans `tools/parser-benchmark/local/m4-a/`. Le build Release du runner et `git diff --check` passent.

Aucun appel fournisseur, changement de politique active, migration, rematching, commit ou push. Les dimensions de preuve et les politiques par famille restent prévues en M4-B et M4-C.
