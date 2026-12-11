# Matching V3 — M5-E, efficacité décisionnelle et coût

Base `dev` à `6c7a57d7764499806800305aebfcf69a0fbe9baa`. V3 reste hors ligne et V2 conserve le parcours actif. M5-E réduit le coût local de V3 et couvre deux graphies d’apostrophe dans une seule fenêtre exacte IGDB. Les décisions des 52 références M4-G avec P2 et des 15 rejeux M5-D restent identiques. [CI #81](https://github.com/Guizmos/Feedarr/actions/runs/48734836625)

## Abstentions des témoins de développement

| Témoin | Cause établie sur les preuves disponibles | Résultat M5-E |
| --- | --- | --- |
| The Americans | Les dates liées établissent 2013 et excluent le rival de 1961. `82553` reste sans année ni témoin indépendant. | Abstention conservée. Le meilleur dossier existe, mais l’absence d’année du rival ne l’exclut pas. |
| L’Impératrice et Mayans M.C. | Titres de programme et années présents. Les captures n’établissent aucun lien indépendant de même portée. Dans Mayans, la fiche TVMaze `17118` n’est pas reliée par une preuve vérifiée à `76231`. | Abstentions conservées. Deux réponses concordantes par titre ou année ne vérifient pas un lien. |
| Drop | Bonne identité en tête, quatre rivaux et aucune place pour les historiques après les 12 pages du plan connu. Les locales n’ont pas partout les mêmes résultats. | Abstention et budget conservés. Une fenêtre réduite ou une seule locale ne garantit pas la couverture. |
| Normal | Six homonymes exacts de même année primaire. Deux lectures disponibles pour six historiques nécessaires. | Abstention. Aucun sous-ensemble arbitraire interrogé. |
| Frankenstein | Quatre historiques réutilisés, dont trois œuvres de la même année originale 2025 malgré l’exclusion du voisin de 2024. | Collision réelle sur ce discriminateur. Il manque un lien propre à la release, au-delà du titre et de l’année. |
| Returnal | Le résultat PC est dans la fenêtre exacte. Ascension est visible seulement dans la capture large, dont la sonde à l’offset 100 reste non vide. | Couverture insuffisante. Sur la base capturée, faire 3 POST exacts et 2 larges n’autorise toujours pas l’acceptation. |
| Dont Fret | Le filtre M5-B avait retrouvé `289433` uniquement avec l’apostrophe droite. Le titre brut `Dont.Fret-RUNE` n’en fournit aucune. | Les graphies droite et typographique sont couvertes dans une même fenêtre quand une apostrophe est fournie. Le titre sans apostrophe ne déclenche aucune correction inventée. [Fiche officielle du jeu](https://dontfretgame.com/) |
| Crimson Desert Deluxe | `396302` est une édition Deluxe documentée. Le rival apparenté `125633` a une édition inconnue. | Abstention conservée. Une édition absente reste distincte d’une édition standard attestée. |

Le corpus distinct ci-dessous révèle également des abstentions coûteuses en rappel. Deux étaient résolubles avec les captures existantes. Les deux restantes exigent encore une preuve propre à l’identité ou à la portée des rivaux. Aucun cas n’a justifié de modifier les seuils ou de convertir une preuve manquante en veto.

## CPU et allocations

Les évaluations V3 par couple requête–ligne sont calculées une fois par passe. La voie exacte lit les contradictions et motifs déjà produits par le ranker, y compris les comparaisons lexicales normalisées. La clé utilise la référence de la ligne fournisseur. Deux lignes conflictuelles portant le même identifiant restent évaluées séparément. Le cache est local à la passe et n’est pas conservé entre deux états de collecte ou deux releases.

Le vecteur sérialise chaque valeur une seule fois. La clé de déduplication et d’ordre réutilise les champs d’attribution encodés et la valeur JSON. Elle conserve l’ordre et la distinction des preuves P2. Un premier essai qui sérialisait l’enveloppe entière retenait davantage de mémoire. Il a été écarté après mesure.

Mesures locales sur les mêmes entrées figées, en Release avec compilation tiercée désactivée. Neuf passes, 24 répétitions par entrée et par parcours après échauffement. La médiane et le p95 portent sur les temps moyens par entrée et par passe. Les octets alloués sont mesurés sur le thread et ne représentent pas la mémoire résidente. Les deux lignes de ranking couvrent le même périmètre. La décision V3 ajoute les politiques de preuve et le diagnostic inclut leur projection. Les checksums de décision par entrée sont identiques avant et après.

| Corpus | Parcours | Base médiane / p95 (µs) | M5-E médiane / p95 (µs) | Base / M5-E allocations médianes (o) |
| --- | --- | ---: | ---: | ---: |
| M4-G | Ranker V2 | 8.10 / 23.97 | 8.20 / 22.53 | 11 584 / 11 592 |
| M4-G | Ranker brut V3 | 7.78 / 23.73 | 7.95 / 23.73 | 11 584 / 11 592 |
| M4-G | Décision V3 | 172.80 / 451.76 | 135.03 / 373.00 | 114 265 / 85 384 |
| M4-G | Diagnostic V3 | 182.36 / 474.85 | 149.84 / 398.49 | 122 545 / 92 553 |
| Corpus distinct | Ranker V2 | 43.39 / 518.48 | 44.52 / 521.99 | 55 616 / 55 624 |
| Corpus distinct | Ranker brut V3 | 43.50 / 519.94 | 42.99 / 518.84 | 55 613 / 55 621 |
| Corpus distinct | Décision V3 | 402.70 / 3145.20 | 313.18 / 2150.23 | 324 707 / 220 219 |
| Corpus distinct | Diagnostic V3 | 422.85 / 3341.95 | 335.73 / 2353.06 | 333 281 / 228 786 |

## Collecte réseau et couverture

Les filtres exacts IGDB combinent les graphies droite et typographique d’une apostrophe **déjà fournie** dans le titre. L’OR couvre chaque graphie dans le nom et les alias. Deux requêtes qui produisent la même liste de graphies partagent la clé de cache. La fenêtre sentinelle de 101, la sonde et la relecture restent inchangées. Le plan actif V2 garde son APICalypse et sa clé de cache. Le test simulé de Dont Fret utilise les résultats ponctués de M5-B et montre trois POST pour la fenêtre commune, zéro pour la graphie équivalente déjà couverte, puis un POST distinct pour la forme sans apostrophe restée vide. L’union des graphies n’a pas été sondée en direct.

Pour Returnal, une restriction par titre ou préfixe peut réduire le volume visible, mais les captures ne prouvent pas qu’elle retiendrait tous les alias et toutes les relations. La fenêtre exacte existante omet déjà l’update Ascension. Les appels exacts et larges ne sont donc pas supprimés dans ce cas. Le résultat de couverture reste celui du plan complet et non celui d’un sous-ensemble.

Les mesures réseau réelles de référence restent celles de M5-A/B/C. Aucun nouvel appel aux API de matching dans M5-E. Les vérifications publiques ont été utilisées exclusivement pour les labels. FR/EN, couverture de pagination et budgets inchangés.

## Corpus indépendant de validation

Dix œuvres distinctes des témoins de développement sont évaluables sur les entrées de ranking régénérées depuis `reference-locale`, sans réseau. Les labels de l’archive ont été gardés séparément. Les entrées ne contiennent ni identité manuelle, ni verrou, ni identité établie injectés dans la décision. Les cas déterminants ont été confrontés à leurs œuvres, dates, chaînes ou catalogues et, pour les deux premières diffusions réutilisées, au lien intercatalogues et à la réponse fournisseur capturée. Les dix couvertures sont celles du plan de rejeu archivé, avec 61 lectures logiques et zéro nouveau transport.

| Famille opérationnelle | Cas couverts | V2 corrects | V3 avec réutilisation | Abstentions V3 supplémentaires |
| --- | ---: | ---: | ---: | ---: |
| Film | 1 | 1 | 1 | 0 |
| Séries, animation comprise | 7 | 7 | 5 | 2 |
| Programmes TV | 2 | 2 | 2 | 0 |
| Total | 10 | 10 | 8 | 2 |

Les dix témoins couverts sont Draguer nu, Le 10ème Royaume, Ghost Adventures, Agathe Koltès, Chroniques sexuelles d’une famille d’aujourd’hui, Star Academy, Horror Collector, Black Mirror, Connasse et Beyond the Bar. Les labels s’appuient sur les preuves de saison ou d’épisode, les titres et les identifiants externes indépendamment du choix du moteur. La date de sortie française du film est confirmée par l’Académie des César. [Film](https://www.academie-cinema.org/films/chroniques-sexuelles-dune-famille-daujourdhui/-35133/) · [Draguer nu, saison 2](https://www.intl.paramountplus.com/fr/shows/dating-naked-uk/episodes/)

- **Ghost Adventures et Black Mirror.** V3 s’abstient sans les premières diffusions indépendantes. Les fiches TVMaze `926` et `305` déjà capturées fournissent respectivement 2008-10-17 et 2011-12-04. Les liens externes correspondent aux preuves rattachées. L’exécuteur M5-D réutilise une réponse pour chaque titre et restaure les deux décisions correctes, sans appel supplémentaire. Ce sont deux abstentions résolues par rapport à V3 sans réutilisation, et zéro identité correcte supplémentaire par rapport à V2.
- **Star Academy et Connasse.** Les œuvres attendues sont confirmées indépendamment. Pour Star Academy, l’épisode français est identifié, mais trois rivaux gardent une structure non évaluée. Pour Connasse, la saison est attestée et le titre est détenu, mais le millésime hypothétique ne dispose pas d’une première diffusion reliée indépendamment dans le pool. Les deux abstentions restent explicites. Le corpus a servi à la validation, sans ajustement des règles à ces labels. [TF1, Quotidienne 34](https://tf1pro.com/programmes/episode/star-academy-quotidienne-34-0) · [Silex Films, Connasse](https://www.silexfilms.com/television/fiction/connasse/)
- **Jeu PC, couverture non évaluée.** Witch Cabin Cleanup est confirmé par sa fiche éditoriale. La capture historique propose IGDB `413299` sur une ligne sans sonde terminale documentée. Le ranker V2 accepte cette projection seule, V3 suspend la décision faute de couverture. Ce cas est hors dénominateur des dix œuvres. [Fiche de l’éditeur](https://store.steampowered.com/app/4991240/Witch_Cabin_Cleanup/)
- **Anime, couverture non évaluée.** Trois titres de l’archive anime ont été rejoués, mais leurs réponses manquent au replay courant. Redline et Liz et l’Oiseau bleu sont confirmés comme films d’animation par les studios. L’édition d’Evangelion 3.333 est hors mesure. Les trois restent hors dénominateur. Les archives disponibles ne procurent pas de pools indépendants complets pour l’audio et les imprimés. [Madhouse, Redline](https://madhouse.co.jp/english/works/movie_redline/) · [Kyoto Animation, Liz et l’Oiseau bleu](https://www.kyotoanimation.co.jp/en/works/liz/)

Bilan des dix cas couverts, zéro mauvaise association évitée ou introduite, zéro bonne association supplémentaire par rapport à V2 et deux abstentions supplémentaires. L’échantillon ne mesure pas un taux global. Les résultats des fixtures IGDB sont des simulations de requête et de cache. Ils sont exclus des statistiques d’identité.

## Validation et revue

**127 tests ciblés** passent, notamment les contrats IGDB et V2 jeux, l’enrichissement, les vetos de famille et les vecteurs de preuves P2. Les sorties M4-G et M5-D reproduisent les baselines sans écart. Le build Release de la solution et du runner ainsi que `git diff --check` passent. Les relevés et le diff de revue restent ignorés sous `tools/parser-benchmark/local/m5-e/`.

Aucune écriture en base active, aucun rematching, commit, push ni activation V3. M6 reste à démarrer.

## Contre-revue

Le cache d’évaluation est créé par passe et indexé par référence de ligne et position de requête. Le test différentiel compare ranking brut direct et mutualisé, motifs et contradictions en projection legacy, résultat exact et vecteur complet. Deux lignes conflictuelles de même identité et deux requêtes conservent leurs évaluations distinctes. Une passe avec une année confirmée différente recalcule les contradictions. La voie exacte lit uniquement les motifs et contradictions, indépendamment de la projection du score ou de la décision individuelle du ranker.

L’oracle du vecteur reproduit le dictionnaire trié par JSON ordinal de M5-D. Il compare chaque preuve complète et son ordre après insertion en double, avec valeurs nulles, nombres à préfixes communs, chaînes échappées, sources, identités et attributions par requête aux deux polarités. La simulation IGDB vérifie les guillemets et antislashs dans les deux graphies, le partage du cache exact et l’isolation du cache large V2. Une fenêtre fermée coûte trois POST et le plan complet au plus six. Les fixtures conservent les refus de troncature, de dérive, de conflit et de relation manquante. Les réponses simulées vérifient le contrat client. Elles ne mesurent pas la couverture réelle du filtre combiné.

- **Star Academy (578).** Le parseur fournit `Star Academy`, S14E45 et le 14 novembre 2026. La collecte couvre le plan archivé avec onze lectures. TMDB `12409` atteste la saison, l’épisode `8087701` et sa date. Le ranker l’accepte. La comparaison d’homonymes le favorise mais conserve TMDB `32698`, TMDB `338693` et TVMaze `20297`. Leurs titres ou alias sont exacts et leurs structures sont inconnues. L’année de première diffusion de chaque programme ne permet pas de trancher une date d’épisode. La voie exacte bloque donc la politique familiale. L’exécuteur propose trois vérifications d’épisode, sans transport hors ligne. En simulation, une ou deux dates incompatibles vérifiées laissent subsister la collision. Trois dates incompatibles rattachées à leurs épisodes permettent l’acceptation. L’exigence est justifiée sur ces captures.
- **Connasse (772).** Le parseur fournit `Connasse`, S01 et une hypothèse de première diffusion en 2013. Le pool couvert contient une identité exacte, TMDB `124204`, avec saison 1 vérifiée et année primaire 2013, ainsi qu’un résultat TVMaze lexicalement incompatible. Les identifiants IMDb et TVDB de la fiche TMDB ne fournissent aucune première diffusion indépendante capturée. Le ranker accepte avec le soutien de la structure. La voie exacte bloque sur la qualification de l’hypothèse, puis l’exécuteur s’arrête sur `rival-premiere-link-unavailable`. En simulation, une première diffusion reliée en 2013 permet l’acceptation, tandis que 2014 conserve l’abstention. Retirer l’hypothèse de la requête suffit également à accepter sur ce pool. Cela situe le coût en rappel dans l’exigence de corroboration, sans démontrer qu’ignorer systématiquement une hypothèse est sûr. Le seuil de preuve reste inchangé.

Les simulations de ces deux cas ne sont pas incluses dans les résultats réels. Le correctif GitHub relatif à `History.TryRead` reste dans son patch P2 distinct. Aucun changement de décision M5-E n’a été introduit par la contre-revue.
