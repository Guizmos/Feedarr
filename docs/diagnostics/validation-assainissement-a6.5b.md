# A6.5b — Répéter la migration et l’assainissement sur une copie réelle

Exécuter localement sur une sauvegarde technique **déjà disponible**, dans un
environnement isolé des services de production. Ne démarrer aucun serveur
Feedarr pendant les étapes hors ligne. Utiliser le même code que celui validé
en A6.5a, le SDK .NET 8 et Python 3.11+. Prévoir plusieurs copies complètes de
la base, des posters et du trousseau. La procédure A5 décrit la cohérence
requise de la sauvegarde et les clés à conserver. L’archive de paramètres
seule ne suffit pas.

## 1. Cloner et mesurer la référence

Depuis la racine de Feedarr, renseigner les deux chemins. `SOURCE` est le
répertoire **local** de données sauvegardées. `BASE` est un répertoire privé
existant, distinct de la source et de tout volume Feedarr en service.

```sh
umask 077
REPO="$PWD"
SOURCE=/chemin/local/sauvegarde-technique-v1/data
BASE=/chemin/local/espace-de-validation
test -f "$SOURCE/feedarr.db" && test -d "$SOURCE/posters" && test -d "$BASE"
WORK="$(mktemp -d "$BASE/a65b.XXXXXX")"
cp -a "$SOURCE" "$WORK/migree"
touch "$WORK/migree/.a65b-copy"
```

Arrêter en cas d’erreur. Conserver ensemble le DB et ses éventuels WAL/SHM
capturés avec la sauvegarde technique. Ne pas copier uniquement `feedarr.db`
depuis une instance active.

## 2. Migrer hors ligne et avancer les fenêtres Arr

Le lanceur ci-dessous est temporaire. Il utilise le vrai `MigrationsRunner`
pour migrer le clone, y compris 0065 et 0066. Le mode `preview-arr` utilise
exactement la classification A6.3. Le mode `expire-arr` appelle la même
suppression avec revalidation transactionnelle par lots de 10, en parcourant
les fenêtres de 100 sans attendre le passage horaire du worker. Aucun réglage
de purge global n’est activé. Relancer après interruption reprend une passe
depuis zéro et ignore les statuts déjà supprimés.

```sh
mkdir "$WORK/runner"
cat > "$WORK/runner/Feedarr.Offline.csproj" <<EOF_PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <AssemblyName>Feedarr.Api.Tests</AssemblyName>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$REPO/src/Feedarr.Api/Feedarr.Api.csproj" />
  </ItemGroup>
</Project>
EOF_PROJECT
cat > "$WORK/runner/Program.cs" <<'EOF_RUNNER'
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Titles;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

if (args.Length != 2 || args[0] is not ("migrate" or "preview-arr" or "expire-arr"))
    throw new ArgumentException("migrate|preview-arr|expire-arr /chemin/du/clone");
var root = Path.GetFullPath(args[1]);
if (!File.Exists(Path.Combine(root, ".a65b-copy")) || !File.Exists(Path.Combine(root, "feedarr.db")))
    throw new InvalidOperationException("Copie locale A6.5b requise");
using var lease = new FileStream(Path.Combine(root, "feedarr.process.lock"),
    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
var db = new Db(Options.Create(new AppOptions { DataDir = root, DbFileName = "feedarr.db" }));
try
{
    if (args[0] == "migrate")
    {
        var migrations = Path.Combine(AppContext.BaseDirectory, "Data", "Migrations");
        if (!File.Exists(Path.Combine(migrations, "0066_store_lookup_nocase_indexes.sql")))
            throw new InvalidOperationException("Fichiers de migration manquants");
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using var conn = db.Open();
        using var command = conn.CreateCommand();
        command.CommandText = "SELECT count(*) FROM schema_migrations WHERE id IN ('0065_local_identity_reuse.sql','0066_store_lookup_nocase_indexes.sql')";
        if ((long)command.ExecuteScalar()! != 2) throw new InvalidOperationException("Migration incomplète");
        Console.WriteLine("Migrations 0065 et 0066 confirmées");
        return;
    }

    var releases = new ReleaseRepository(db, new TitleParser(), new UnifiedCategoryResolver());
    var cutoff = DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeSeconds();
    long after = 0, examined = 0, eligible = 0, deleted = 0;
    while (true)
    {
        var window = releases.ExpiredArrWindow(after, 100, cutoff);
        if (window.Length == 0) break;
        var ids = window.Where(row => row.Eligible).Select(row => row.Id).ToArray();
        examined += window.Length;
        eligible += ids.Length;
        if (args[0] == "expire-arr")
            foreach (var batch in ids.Chunk(10))
                deleted += releases.DeleteExpiredArrNegatives(batch, cutoff);
        after = window[^1].Id;
    }
    Console.WriteLine($"Arr examined={examined} eligible={eligible} deleted={deleted}");
    if (args[0] == "expire-arr" && eligible != deleted)
        throw new InvalidOperationException("Écart de revalidation : arrêter l’assainissement et examiner la copie");
}
finally { SqliteConnection.ClearAllPools(); }
EOF_RUNNER
dotnet build "$WORK/runner/Feedarr.Offline.csproj" -p:BuildWeb=false
RUNNER="$WORK/runner/bin/Debug/net8.0"
mkdir -p "$RUNNER/Data/Migrations"
cp "$REPO"/src/Feedarr.Api/Data/Migrations/*.sql "$RUNNER/Data/Migrations/"
dotnet "$RUNNER/Feedarr.Api.Tests.dll" migrate "$WORK/migree"
```

Vérifier que le processus est terminé et qu’aucun fichier `feedarr.db-wal`,
`feedarr.db-shm` ou `feedarr.db-journal` ne subsiste. En cas de fichier
restant, arrêter et faire vérifier la fermeture SQLite. Ne pas supprimer
ces fichiers et ne pas les ignorer.

```sh
python3 -B "$REPO/tools/history-assainissement.py" plan "$WORK/migree" > "$WORK/plan-avant-arr.json"
dotnet "$RUNNER/Feedarr.Api.Tests.dll" preview-arr "$WORK/migree"
cp -a "$WORK/migree" "$WORK/avant-arr"
```

Examiner le résultat avant de lancer l’expiration sur le clone. Les **62 771**
négatifs stricts de plus de 30 jours observés en A6.3 sont une borne de départ,
pas le nombre réel à retirer. A6.3 exclut notamment références de releases,
requêtes, preuves manuelles, donneurs et dépendances inconnues. A6.4 conserve
toute entité ayant encore un statut Arr. La différence entre les deux plans
mesure le gain de candidats après expiration. Ne pas élargir le prédicat pour
obtenir davantage de retraits.

```sh
dotnet "$RUNNER/Feedarr.Api.Tests.dll" expire-arr "$WORK/migree"
dotnet "$RUNNER/Feedarr.Api.Tests.dll" preview-arr "$WORK/migree"
python3 -B "$REPO/tools/history-assainissement.py" plan "$WORK/migree" > "$WORK/plan.json"
python3 -m json.tool "$WORK/plan.json"
```

Le deuxième aperçu doit donner zéro éligible. Comparer les motifs `arr_status`,
les cohortes et les octets distincts dans les deux plans. Si l’expiration est
omise, reprendre directement avec le plan de la copie migrée.

## 3. Archiver, répéter le rollback et retirer les lignes

```sh
PLAN_ID="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["plan_id"])' "$WORK/plan.json")"
A64="$REPO/tools/history-assainissement.py"
python3 -B "$A64" archive "$WORK/migree" "$WORK/archive" "$WORK/repetition" --plan-id "$PLAN_ID"
python3 -B "$A64" restore "$WORK/archive" "$WORK/rollback"
diff -qr "$WORK/repetition" "$WORK/rollback"
```

Placer l’archive finale sur un stockage privé distinct avant toute collecte
physique. La copie `avant-arr` permet aussi de revenir avant l’expiration
Arr. Le rollback A6.4 retourne à la base migrée telle qu’elle était au moment
de l’archivage et ne fusionne pas les écritures ultérieures. Pour valider le
démarrage, utiliser un clone indépendant du rollback dans un environnement
sans accès aux sources et aux applications de production, puis le fermer.
Vérifier le login, les releases de sources désactivées, les posters manuels,
les associations Arr positives et l’accès aux données utiles. Garder la
répétition et le rollback vérifiés intacts.

Exécuter le retrait uniquement après acceptation explicite du risque que
certaines corrections sans marqueur soient récupérables uniquement dans
l’archive.

```sh
python3 -B "$A64" apply "$WORK/archive" "$WORK/repetition" "$WORK/resultat" \
  --plan-id "$PLAN_ID" --accept ACCEPT_LEGACY_CORRECTIONS_MAY_ONLY_EXIST_IN_ARCHIVE \
  > "$WORK/retrait.json"
```

Après interruption, relancer la même commande. En cas d’écart de protections,
garder le résultat pour analyse et repartir d’une restauration intacte si
nécessaire. Comparer `actual_after` et `plan.counts.*.after`.

## 4. Mesurer et vérifier les gains

Cette comparaison est en lecture seule sur les copies fermées. Vérifier
d’abord l’absence de sidecars SQLite sur chacune.

```sh
python3 -B - "$WORK/avant-arr" "$WORK/rollback" "$WORK/resultat" <<'EOF_MEASURE'
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import sys

protected = ("sources", "releases", "local_identity_reuse")
counts = (*protected, "media_entities", "poster_matches", "media_entity_arr_status")
baseline = None
for name in sys.argv[1:]:
    root = Path(name).resolve(strict=True)
    db = root / "feedarr.db"
    assert not any(root.joinpath("feedarr.db" + s).exists() for s in ("-wal", "-shm", "-journal"))
    with closing(sqlite3.connect(db.as_uri() + "?mode=ro&immutable=1", uri=True)) as c:
        tables = {t: c.execute("SELECT count(*) FROM " + t).fetchone()[0] for t in counts}
        rows = {t: c.execute("SELECT * FROM " + t + " ORDER BY rowid").fetchall() for t in protected}
        arr = c.execute("""
            SELECT * FROM media_entity_arr_status
            WHERE NOT (in_sonarr IS 0 AND in_radarr IS 0 AND sonarr_item_id IS NULL
                AND radarr_item_id IS NULL AND sonarr_url IS NULL AND radarr_url IS NULL
                AND match_method IS 'none')
            ORDER BY entity_id
        """).fetchall()
        if baseline is None:
            baseline = (rows, arr)
        assert (rows, arr) == baseline, f"Données protégées différentes : {root.name}"
        assert c.execute("PRAGMA integrity_check").fetchall() == [("ok",)]
        assert c.execute("PRAGMA foreign_key_check").fetchone() is None
        free = c.execute("PRAGMA freelist_count").fetchone()[0]
        page = c.execute("PRAGMA page_size").fetchone()[0]
        poster_bytes = sum(p.stat().st_size for p in (root/"posters").rglob("*") if p.is_file())
        print(json.dumps(dict(copy=root.name, rows=tables, sqlite_bytes=db.stat().st_size,
                              reusable_bytes=free * page, poster_logical_bytes=poster_bytes)))
EOF_MEASURE
```

Distinguer les lignes retirées, les pages SQLite réutilisables, les octets
logiques de posters et les octets réellement rendus au filesystem.
L’assainissement seul ne supprime aucun fichier et ne compacte pas SQLite.
Les octets du plan ne garantissent ni l’éligibilité A1/A3 ni la restitution
d’espace physique, notamment en présence de snapshots.

Si une mesure physique est explicitement validée pour A6.5b, créer un clone
supplémentaire du résultat et ouvrir uniquement cette instance dans
l’environnement isolé. Après vérification des opt-in automatiques à false,
utiliser **Historique → Analyser sans supprimer**, puis **Posters → Nettoyer
posters orphelins** sur ce clone seulement. Conserver les compteurs du GC,
fermer l’instance et répéter la mesure. L’action **Supprimer tous les posters
en cache** ne fait pas partie de la répétition. Ne lancer ni reconstruction
de stores ni VACUUM. Une entrée inconnue ou encore référencée reste protégée,
même si les octets figurent dans le potentiel A6.4.
