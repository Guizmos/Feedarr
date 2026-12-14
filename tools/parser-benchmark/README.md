# Parser V2.1 — corpus, références et benchmark hors ligne

Diagnostic uniquement : **aucune règle du parser ou du matching n’est modifiée**.
Le runner compile les sources réelles du parser sans référencer/démarrer l’API, sans
SQLite ni client HTTP dans l’exécutable de mesure. Python utilise uniquement sa
bibliothèque standard. Prérequis : Python 3.8+ et SDK .NET 8 installé.

## Démarrage local avec les 174 cas existants

Depuis la racine Feedarr :

```sh
python3 -m unittest discover -s tools/parser-benchmark/tests -v
python3 tools/parser-benchmark/benchmark.py fixtures --out tools/parser-benchmark/local/fixtures
python3 tools/parser-benchmark/benchmark.py run \
  --corpus tools/parser-benchmark/local/fixtures/corpus.json \
  --references tools/parser-benchmark/local/fixtures/references.json \
  --out tools/parser-benchmark/local/current
python3 tools/parser-benchmark/benchmark.py check --result tools/parser-benchmark/local/current/results.json
```

Le corpus permanent `src/Feedarr.Api.Tests/Golden/parser-lot5-p0.json` est **lu**, pas
copié ni modifié dans Git. Ses attentes déjà revues au P0 deviennent des références
de non-régression du parsing. Elles ne valident aucune identité provider réelle.

Les sorties locales sont ignorées par Git. Dans le dépôt, les outils refusent un
autre emplacement que `tools/parser-benchmark/local/`. Un dossier externe local
comme `/tmp/benchmark-feedarr/` est aussi possible ; `/volumeN/` est interdit en
sortie, y compris après résolution d’un lien symbolique. Les fichiers créés sont
en mode 0600 et les nouveaux dossiers en 0700. Ne jamais committer d’export NAS,
même après filtrage heuristique.

## Export limité depuis une instance réelle

Pour une **sauvegarde cohérente autonome copiée localement**, un mode distinct permet
de ne changer aucune permission : `--local-snapshot --db tools/parser-benchmark/local/backup.db`.
Il est limité au dossier local ignoré, refuse tout WAL/SHM/journal présent et ouvre
`mode=ro&immutable=1`. Ce mode suppose une copie indépendante sans écrivain ; il ne
doit jamais être utilisé pour une base active ou un chemin NAS. Le mode NAS par
défaut et ses refus de permissions restent inchangés.

L’exporteur est autonome et n’écrit que sur stdout. Il utilise SQLite via son API,
`mode=ro`, `query_only=ON`, tris temporaires en mémoire et un authorizer refusant
écritures, lecture des colonnes de credentials, ATTACH, tables temporaires et PRAGMA
non nécessaires. Il ne copie pas la base, ne lit pas ses
fichiers à la main, ne déclenche ni checkpoint, ni synchronisation, ni requête API.

**Il exige un compte ou une vue système déjà en lecture seule** sur le répertoire,
le fichier SQLite et les sidecars présents. `mode=ro` seul n’est pas une garantie
contre une création/écriture SHM. L’outil refuse un chemin accessible en écriture
à l’utilisateur courant. Exécuter le CLI dans un processus neuf, sans connexion
SQLite d’écriture préexistante dans ce processus. Ne pas changer les permissions
de production pour ce lot. Ne pas utiliser `immutable=1` sur une base WAL active et
ne pas déplacer, copier, supprimer ou modifier les WAL/SHM.

Avec un accès SSH **déjà configuré** pour ce compte en lecture seule, exemple à
adapter au nom réel du fichier SQLite, sans installer de script sur le NAS :

```sh
umask 077
mkdir -p tools/parser-benchmark/local
ssh -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o UpdateHostKeys=no \
  -o ConnectTimeout=5 ALIAS_NAS_LECTURE_SEULE \
  'python3 -B - --db /volume1/Docker/Feedarr/data/feedarr.db --size 1500 --seed feedarr-parser-v2.1' \
  < tools/parser-benchmark/export_sqlite.py \
  > tools/parser-benchmark/local/export-assaini.json
```

Vérifier le code de retour SSH avant import. En cas de refus, conserver les permissions
existantes et ne pas contourner le refus avec sudo, un conteneur, une copie complète
ou des manipulations des sidecars. Il reste possible de tester tout le benchmark
avec les fixtures. SQLite 3.25+ est nécessaire pour l’échantillonnage par fenêtres.

### Champs, sélection et confidentialité

La projection SQL est limitée aux titres/parsing stockés, catégorie, champs numériques
de provider utiles, indicateurs de poster/tentative et données de stratification.
Elle n’interroge ni les credentials, ni les paramètres des providers, ni les URLs de
sources/releases, ni GUID, cookies, raw_json ou métadonnées JSON. Les erreurs de
posters sont classées **en SQL** sans exporter leur texte brut. Les IDs de provider
non numériques sont omis ; aucun ID public opaque n’est converti arbitrairement en
un autre identifiant. Cette omission limite les analyses sur certains providers.

Les noms de sources ne sortent pas : le SQL exclut les titres/champs nettoyés/groupes
contenant un nom de source connu. Les IDs locaux/source deviennent des pseudonymes
SHA-256 à graine fixe. Ce n’est pas une anonymisation des titres eux-mêmes.
Le filtre exclut notamment URLs, hôtes courants, emails, IPv4, chemins privés,
tokens/credentials explicites et longues chaînes hexadécimales. Les schémas d’import
sont sur liste blanche. Les exports/résultats restent privés : une revue humaine
est indispensable avant tout partage, car un nom privé libre ou un identifiant
inconnu ne peut pas être détecté exhaustivement par une expression régulière.

L’échantillon vise 70 % de releases sans référence de poster et 30 % de contrôle,
puis complète avec l’autre groupe si nécessaire. Sélection déterministe : catégories,
sources pseudonymisées, ancienneté et complexité sont stratifiées ; tri pseudo-aléatoire
fixe sur ID et graine, puis sélection équilibrée par strate. La complexité est un
proxy (longueur/crochets/parenthèses), pas une vérité métier. L’ancienneté est relative
au maximum de publication de la base moins 180 jours, pas à l’horloge d’exécution.

La projection candidate est plafonnée à `max(100, 12 × taille demandée)` ; des titres
exclus peuvent réduire le résultat. Taille demandée maximale : 2000. Les lectures et
tris SQL peuvent parcourir la table et consommer de la mémoire : utiliser une période calme. Rejouer sur une
base qui évolue n’assure pas les mêmes lignes ; conserver l’export assaini local pour
les comparaisons exactes, liées au SHA-256 du corpus.

### Sens de « sans poster » et du matching

`hasPoster` reprend l’état SQL de ReleaseRepository :
`COALESCE(releases.poster_file, media_entities.poster_file)` non NULL/non vide.
Une chaîne vide côté release masque donc un poster d’entity ; ce comportement est
conservé pour ne pas changer la définition pendant la mesure. La vue bibliothèque
« Sans poster » filtre `!it.posterUrl`, construit à partir de l’état de poster exposé.
L’export mesure une **référence stockée**, pas l’existence ou la lisibilité physique
du fichier ; il ne parcourt pas les dossiers posters.

`matchStatus` est descriptif : ID associé, tentative ou absence de tentative connue.
Ce n’est pas un statut certifiant un succès. Les colonnes facultatives absentes sont
signalées ; un historique de tentatives absent est « unknown ». Un poster peut être
absent pour une erreur réseau, un délai ou un fichier manquant, même avec un bon ID.
Une identité TMDB sans type conserve son ambiguïté ; le type d’une autre entity n’est
pas attribué à un ID release différent.

## Import et annotation des données réelles

```sh
python3 tools/parser-benchmark/benchmark.py import \
  --input tools/parser-benchmark/local/export-assaini.json \
  --output tools/parser-benchmark/local/corpus.json
python3 tools/parser-benchmark/benchmark.py references \
  --corpus tools/parser-benchmark/local/corpus.json \
  --output tools/parser-benchmark/local/references.json
```

Toutes les références réelles créées sont **unreviewed**, même avec poster/ID.
Faire revoir un sous-ensemble réparti entre catégories, sources, anciennetés et
présence/absence de poster. Conserver `ambiguous` pour les cas indécidables.
Ne pas fabriquer une attente depuis le résultat courant ou depuis le poster.

Chaque annotation contient `id`, `status`, `reviewer`, `evidence`, `parserExpected`
et `associationExpected`. Pour valider : `status="validated"`, reviewer/evidence
non vides, et au moins un champ réellement vérifié. Les attentes sont partielles :
un champ absent n’est pas noté, un champ explicitement NULL l’est. `parserExpected`
accepte les dix champs ParsedTitle. `associationExpected` accepte tmdbId, tmdbType,
tvdbId, provider, providerId et manualMatch. Vérifier une identité provider nécessite
une preuve distincte ; pas de campagne de requêtes providers par cet outil.

Le SHA-256 lie les annotations au corpus complet. Un corpus changé exige une nouvelle
revue/transposition explicite des annotations. Les métriques de parsing et d’association
ont des dénominateurs séparés. Les cas non revus ou ambigus sont exclus des scores.
« Exact sur champs annotés » n’est pas une exactitude sur les champs non annotés.

## Exécution, comparaison et sorties

`run` accepte un corpus sans références : il fournit alors des statistiques
descriptives et **aucune précision**. Ajouter `--references` après revue.

```sh
python3 tools/parser-benchmark/benchmark.py run \
  --corpus tools/parser-benchmark/local/corpus.json \
  --references tools/parser-benchmark/local/references.json \
  --out tools/parser-benchmark/local/version-a --iterations 5 --warmup 2
```

`--source-root /chemin/autre-checkout-feedarr` compile le parser d’un autre checkout
compatible avec ParsedTitle. L’outil ne fait aucun checkout ni changement Git. Chaque
exécution compile dans un dossier temporaire distinct pour éviter les collisions de
DLL entre versions. Aucun paquet NuGet externe n’est requis : sources NuGet vides,
restauration et build Release avec le SDK déjà installé. Aucune requête réseau.

Sorties : `input.json` canonique, `results.json`, `report.md`, `performance.json`.
Le JSON/Markdown déterministe sépare résultats bruts, attentes, écarts, associations
stockées et signaux descriptifs. Les exemples sont limités et issus du corpus filtré.
Le SHA-256 des sources parser/catégories identifie le code mesuré, sans chemin privé.
Le corpus et les références sont inclus pour rendre le résultat vérifiable hors ligne.

La performance est séparée car non déterministe : médiane/p95 en µs par appel,
médiane par entrée, somme des temps de parsing, répétitions, warmups, runtime et
architecture. Compilation, lecture du corpus et warmup sont exclus du temps de
parsing. `loopWallMilliseconds` inclut aussi les vérifications de répétabilité ;
ne pas le confondre avec la somme des durées du parser. Mesures mono-thread,
cache chaud, sensibles à la charge/JIT/GC ; aucune extrapolation directe au NAS.

```sh
python3 tools/parser-benchmark/benchmark.py compare \
  --before tools/parser-benchmark/local/version-a/results.json \
  --after tools/parser-benchmark/local/version-b/results.json \
  --out tools/parser-benchmark/local/comparison
```

La comparaison exige le même corpus **et les mêmes références**, ignore les temps
et recalcule les écarts plutôt que faire confiance aux scores enregistrés. Un
changement non annoté est une observation, pas une régression confirmée.
`--fail-on-change` peut rendre toute différence bloquante explicitement.

Codes de retour : 0 = opération réussie/conformité, 1 = écart validé (`check`) ou
régression validée (`compare`), 2 = données/contexte invalides ou indisponibles.
`check` refuse aussi un résultat sans aucune référence validée. Les erreurs ne
réaffichent ni titres, ni chemins, ni valeurs SQL sensibles.

## Identification offline V2.3-C

Le mode complet est limité aux copies locales autonomes et refuse une population
supérieure à 10 000 lignes plutôt que tronquer silencieusement. Les filtres de
confidentialité restent identiques. Toutes les données générées restent privées.

```sh
umask 077
python3 tools/parser-benchmark/export_sqlite.py \
  --db tools/parser-benchmark/local/feedarr-parser-benchmark.db \
  --local-snapshot --all-admissible \
  > tools/parser-benchmark/local/v23c-corpus.json
python3 tools/parser-benchmark/identification.py \
  --corpus tools/parser-benchmark/local/v23c-corpus.json \
  --out tools/parser-benchmark/local/v23c-results \
  --review-selection tools/parser-benchmark/local/real-review-selection.json \
  --parser-references tools/parser-benchmark/local/v22a-references.json
```

Les deux options de revue sont facultatives si ces anciens artefacts ne sont pas
présents. Lorsqu'ils existent, les annotations lexicales sont conservées séparément
des références provider ; les associations SQL ne deviennent jamais des attentes.

Le runner compile en Release les sources actuelles via le projet API, mais ne lance
pas l'API, sa configuration, ses services, ni ses repositories. L'assembly console
utilise le nom friend déjà autorisé pour accéder aux composants V2.3 internes.
Les helpers statiques historiques sont appelés directement ; le corps réel de la
planification TMDB et le bloc réel de validation sont extraits à la compilation,
avec empreintes et refus en cas de dérive incompatible. Le sink des requêtes ne
contient aucun transport réseau : ses collections vides ne sont **pas** des
réponses provider et ne sont jamais utilisées comme preuves de rejet.

Les plans historiques sont conditionnels au passage dans la branche de recherche :
configuration providers, cache, fichiers et réutilisation d'identité ne sont pas
rejoués. RAWG/IGDB : préparation de requête réelle, décisions client non simulées.
Une génération shadow sans verrous sert uniquement au diagnostic ; elle n'est
jamais admissible à l'application d'une identité. Les IDs stockés, même ambigus,
sont protégés conservativement sans les déclarer validés.

Sans réponses providers : décisions d'identification et précision **indisponibles**,
et non « zéro rejet ». Les retours des verrous sont comptés à part. `--responses`
est réservé aux tests explicitement `synthetic-fixture` avec `--synthetic-fixtures` ;
les captures réelles sont refusées tant qu'un contrat de provenance/couverture des
requêtes n'est pas implémenté. Les tests illustrent les adaptateurs, jamais un gain
sur les identités réelles.

Sorties sous `local/` : `results.json`, `summary.json`, `performance.json`, entrées
canoniques, sources historiques générées et logs de compilation privés. Avec la
sélection de revue : `manual-review-120.json`. Les empreintes pincent corpus,
parser, ranking, helpers historiques et runner. Le temps et les allocations portent
sur le rejeu offline complet, hors compilation/sérialisation et avec warmup ; ce
n'est ni une latence provider ni une comparaison de vitesse des moteurs isolés.

```sh
python3 -m unittest discover -s tools/parser-benchmark/tests
```

## Captures providers V2.3-D

Le nouveau flux `provider_capture.py prepare|collect|compare` ajoute la provenance,
la pagination, les quotas et la comparaison des captures réelles ; l'ancien
`identification.py --responses` reste réservé aux fixtures synthétiques.

Consulter [le rapport et la procédure d'activation](../../docs/parser-v2.3-d-provider-captures.md).
Le plan local livré couvre 150 releases et 970 recherches distinctes. Aucune
capture n'est lancée sans configuration locale, activation par provider et
`--execute`. Aucun secret n'est lu depuis SQLite. Sans captures et références
indépendantes validées, les métriques restent indisponibles.

## Premier pilote de 20 releases

Un [guide de lancement et de revue](../../docs/parser-v2.3-pilot20.md) décrit le plan
privé préparé et ses budgets. L'[exemple de configuration sans secrets](provider-capture.example.json)
est désactivé par défaut et ne contient que des références d'environnement.
Aucune capture n'est lancée lors de la préparation ou de la livraison Git.

## Validation continue sur corpus réel

`continuous.py` pilote les runners existants sur une référence immuable. Il
sélectionne les 250 dernières dates de publication, avec la date d’insertion en
secours et l’ID pour départager. Il ajoute les témoins M8 et le holdout M5-E
validé. Le groupe d’œuvre est indicatif, par catégorie, titre et année. Seules
les entrées de matching identiques partagent un passage. Le CSV garde les
occurrences, les éditions et les contextes de routage. La copie SQLite utilise
l’API de sauvegarde sur une connexion source en lecture seule et vérifie
`quick_check`. Le moteur rejoué utilise une base temporaire neuve par
représentant, avec les associations historiques et manuelles exclues de
l’entrée. Les déclarations RSS de la release sont conservées.

Pour figer une référence et rejouer deux révisions avec le même corpus, adapter
`BASE` à la révision précédente à comparer. Ici `BASE` désigne V3 M6-C.

```sh
ROOT="$PWD"
AUDIT="$ROOT/tools/parser-benchmark/local/continuous"
BASE=f1e3901139aafd724f3fb48091d8438df9f2b6b7
mkdir -p "$AUDIT/before-src"
git archive "$BASE" src/Feedarr.Api src/Feedarr.Api.Tests | tar -xf - -C "$AUDIT/before-src"

python3 tools/parser-benchmark/continuous.py freeze \
  --db .tmp/local-dev/data/feedarr.db --out "$AUDIT/frozen"

dotnet build tools/parser-benchmark/IdentificationRunner -c Release -p:NuGetAudit=false \
  -p:FeedarrReplaySourceRoot="$AUDIT/before-src" -o "$AUDIT/before"
dotnet build tools/parser-benchmark/IdentificationRunner -c Release -p:NuGetAudit=false \
  -o "$AUDIT/after"

python3 tools/parser-benchmark/continuous.py compare \
  --frozen "$AUDIT/frozen" --out "$AUDIT/replay-01" \
  --previous-runner "$AUDIT/before/Feedarr.Api.Tests.dll" \
  --modified-runner "$AUDIT/after/Feedarr.Api.Tests.dll" \
  --previous-source "$AUDIT/before-src" --modified-source "$ROOT"
```

Pour une nouvelle modification, reconstruire le runner modifié puis utiliser
un nouveau dossier de résultat et le même `--frozen`. V2 et la V3 modifiée
sont exécutées depuis le runner modifié. La V3 précédente utilise le runner
précédent. Compiler et rejouer en série lorsque les deux builds partagent le
même projet. Les décisions issues des projections archivées sont rejouées à
part. Elles n’attestent pas le comportement de la collecte ni du writer.

Le rejeu réseau est fermé. `--captures` accepte des fichiers privés
supplémentaires et peut être répété. Chaque entrée contient `key`, `status`,
`contentType`, `bodyBase64`, `bodySha256`, `origin` et idéalement
`capturedAtUtc`. La clé contient la méthode, l’hôte, le chemin, les paramètres
triés sans authentification et, pour POST, l’empreinte du corps de requête.
Les réponses différentes pour une même clé exigent deux archives de
comparaison distinctes. Les nouveaux corps JSON du collecteur existant sont
conservés sous leur forme intégrale et peuvent être exportés avec
`provider_capture.py export-replay --plan … --captures … --out …`. Seules les
requêtes identiques se recouvrent, y compris le paramètre de millésime et la
locale. Le pilote M8 conserve aussi les octets d’affiche dans le même format.
Une réponse absente est inventoriée dans les JSONL et rend ce parcours
non évaluable. Les collectes complémentaires utilisent le plan, les quotas et
le cache de l’outil de capture existant.

Les annotations indépendantes peuvent être complétées via `--references`, en
copiant le fichier `references.json` figé. `parserExpected` ne contient que les
champs contrôlés. `provider`, `providerId` et `evidence` documentent une identité
vérifiée. Utiliser `abstentionReviewed: true` et `abstentionVerdict`
(`justified-abstention` ou `unjustified-abstention`) seulement après examen de
la couverture et du motif. Le rapport, le CSV par release, les traces et la
file de revue restent privés. Les durées de matching mesurent le processus
séquentiel sans le montage SQLite. Les temps de parsing sont chronométrés à
part. Les mesures des parcours arrêtés sur une archive manquante ne
permettent pas de conclure sur leur performance à résultat complet.
