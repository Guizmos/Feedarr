# A6.1 — Diagnostic comparatif en lecture seule

Référence locale : `dev`, HEAD `0dea415cd17b64542e51aeebf1c1744a176c7d45`.
A1–A5 conservés ; aucun changement applicatif. Ce document ne constitue pas une autorisation de purge.

## État des mesures

Le NAS répond sur `10.10.1.100:50`, mais l'authentification de l'environnement de diagnostic échoue (`Permission denied (publickey,password)`). Le terminal SSH VS Code n'est pas partagé avec cet environnement. Aucun diagnostic n'a donc été exécuté sur les données NAS.

Les chiffres suivants sont ceux fournis dans A0, pas une nouvelle mesure :

| Indicateur | Production historique | Bêta P7 |
|---|---:|---:|
| Base | 150 Mo | 19,4 Mo |
| Releases | 5 192 | 3 144 |
| Entités | 108 195 | 5 469 |
| Orphelines | 105 332 | 3 789 |
| Orphelines sans date | 91 981 | 0 |
| legacy_unknown | 107 440 | non mesuré |
| poster_matches | 67 899 | 172 |
| storeDir distincts liés aux orphelines | 55 199 | non mesuré |

Déductions certaines de ces seuls totaux : 2 863 entités référencées en production, 13 351 orphelines datées, au plus 755 entités non `legacy_unknown` (pas nécessairement automatiques). Au moins 104 577 orphelines sont `legacy_unknown` et restent protégées. La fenêtre théorique des candidats à la suppression A2 est **0 à 755 entités avant toutes les autres protections** ; ce n'est pas un nombre de candidats démontrés.

## Exécution regroupée

Depuis **le Mac, à la racine de ce dépôt**, utiliser l'accès SSH habituel. Aucun fichier diagnostic n'est déposé sur le NAS. Le script demande sudo sur le terminal SSH, avant de transmettre le programme sur stdin. Choisir une image Python **déjà présente**, sans téléchargement : vérifier depuis le terminal NAS avec `sudo docker image ls`. Remplacer `python:3.12-alpine` ci-dessous si nécessaire.

La commande écrit seulement un rapport local. Elle lance deux conteneurs temporaires avec données montées `:ro`, racine du conteneur en lecture seule, réseau désactivé, sans privilèges. Docker crée/supprime ses propres objets opérationnels ; aucune suppression de fichiers Feedarr n'est demandée.

```sh
umask 077
python3 -B - <<'LOCAL' > /tmp/feedarr-a6.1.jsonl
import json, pathlib, subprocess
root = pathlib.Path.cwd()
doc = (root/'docs/diagnostics/patrimoine-historique-a6.1.md').read_text()
driver = doc.split('<!-- A6_DRIVER_BEGIN -->\n```python\n',1)[1].split('\n```\n<!-- A6_DRIVER_END -->',1)[0]
bundle = {name:(root/name).read_text() for name in (
 'feedarr-poster-storage-audit.py',
 'docs/diagnostics/retention-v2-readonly.sql',
 'docs/diagnostics/sqlite-maintenance-readonly.sql')}
bundle['driver'] = driver
image = 'python:3.12-alpine'  # image déjà disponible, jamais de pull
for label, path in [('production','/volume1/Docker/Feedarr/data'),
                    ('beta','/volume1/Docker/Feedarr-test/data')]:
    bundle['instance'] = label
    # Aucun chemin fourni par les données n'est interpolé dans une commande shell.
    command = ('sudo -n docker run --rm -i --pull=never --network=none '
      '--read-only --cap-drop=ALL --security-opt=no-new-privileges '
      '-e PYTHONDONTWRITEBYTECODE=1 -v '+path+':/data:ro '+image+
      " python3 -B -c 'import json,sys; b=json.load(sys.stdin); "
      'exec(compile(b["driver"],"<a6-readonly>","exec"),{"bundle":b})' + "'")
    result = subprocess.run(['ssh','-T','-p','50','-o','StrictHostKeyChecking=yes',
      '-o','UpdateHostKeys=no','Guizmos@10.10.1.100',command],
      input=json.dumps(bundle),text=True)
    if result.returncode:
        raise SystemExit('Diagnostic interrompu : accès SSH/sudo, image ou lecture SQLite indisponible.')
LOCAL
```

Si `sudo -n` échoue, ne pas transmettre de mot de passe dans la commande. Depuis votre terminal SSH, `sudo -v` peut ne pas fournir un ticket partagé avec une autre session SSH. Adapter alors l'accès Docker avec votre administrateur, ou exécuter la transmission depuis une session autorisée. Ne pas changer les permissions des données. L'échec ne justifie ni montage en écriture ni création d'un SHM.

## Programme transmis en mémoire

SQLite `mode=ro`, `query_only`, transaction de lecture unique. Aucune utilisation de `immutable=1`. La première lecture de schéma établit le snapshot SQLite, puis `quick_check(1)` contrôle la lecture ; ce contrôle peut être coûteux. En cas de WAL/SHM non lisible ou de résultat différent de `ok`, arrêt avant inventaire physique. Une transaction SQLite cohérente ne rend pas les fichiers posters atomiques : inventaire indicatif sur instance active, revalidation obligatoire pour toute action ultérieure.

Les deux SQL existants sont exécutés sans modification. Le générateur A2 produit des requêtes, que le programme exécute ensuite avec des projections CTE en lecture seule si des champs V2 manquent. Les champs manquants restent explicitement signalés ; une classification adaptée n'est pas une certification de purge. Aucun schéma temporaire, migration ou index n'est créé. Une requête incompatible reste « indisponible », jamais zéro.

<!-- A6_DRIVER_BEGIN -->
```python
import collections, contextlib, hashlib, io, json, os, pathlib, sqlite3, time
b = bundle
root = pathlib.Path('/data')
for p in (root, root/'posters', root/'feedarr.db'):
    if p.is_symlink() or not (os.statvfs(p).f_flag & os.ST_RDONLY):
        raise RuntimeError('Données non montées en lecture seule ou chemin symbolique')
for suffix in ('-wal','-shm'):
    p = root/('feedarr.db'+suffix)
    if p.is_symlink(): raise RuntimeError('Sidecar symbolique refusé')
c = sqlite3.connect((root/'feedarr.db').as_uri()+'?mode=ro', uri=True, timeout=10)
c.execute('PRAGMA query_only=ON')
c.execute('BEGIN')
c.execute('SELECT count(*) FROM sqlite_master').fetchone()
if c.execute('PRAGMA quick_check(1)').fetchall() != [('ok',)]:
    raise RuntimeError('Contrôle SQLite non concluant : demander un snapshot cohérent')
report = {'instance':b['instance'], 'timestamp':int(time.time()),
          'filesystem_atomic':False, 'results':{}, 'unavailable':[]}
def ident(s): return '"'+s.replace('"','""')+'"'
schema = {r[0]:[v[1] for v in c.execute('PRAGMA table_info('+ident(r[0])+')')]
          for r in c.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'")}
report['schema'] = schema
report['source_sha256'] = {k:hashlib.sha256(v.encode()).hexdigest()
                          for k,v in b.items() if k.endswith(('.sql','.py'))}
def run(name, sql):
    try:
        cur=c.execute(sql)
        rows=cur.fetchall()
        report['results'][name]={'columns':[x[0] for x in cur.description or []], 'rows':rows}
        return rows
    except sqlite3.Error as e:
        report['unavailable'].append({'diagnostic':name,'error':str(e)})
        return []
def statements(source):
    current=''
    for line in source.splitlines():
        current+=line+'\n'
        if sqlite3.complete_statement(current):
            sql='\n'.join(x for x in current.splitlines() if not x.lstrip().startswith('--')).strip()
            current=''
            if sql and sql.upper() not in ('BEGIN;','ROLLBACK;','PRAGMA QUERY_ONLY=ON;'):
                yield sql
# Aucun champ absent ne doit devenir une preuve positive d'automatisme.
known='id unified_category title_clean year poster_file poster_updated_at_ts created_at_ts updated_at_ts tmdb_id tmdb_media_type tvdb_id imdb_id ext_snapshot_version ext_provider ext_provider_id ext_title ext_overview ext_tagline ext_genres ext_release_date ext_runtime_minutes ext_rating ext_votes ext_updated_at_ts ext_directors ext_writers ext_cast request_tmdb_id request_tmdb_status request_tmdb_updated_at_ts poster_key poster_store_dir retention_origin orphaned_at_ts manual_match_provider manual_match_type manual_match_id match_revision'.split()
projections=[]
missing=[x for x in known if x not in schema.get('media_entities',[])]
report['missing_entity_columns']=missing
if missing and 'media_entities' in schema:
    projections.append('media_entities AS (SELECT *, '+', '.join(
        ("'legacy_unknown'" if x=='retention_origin' else 'NULL')+' AS '+ident(x)
        for x in missing)+' FROM main.media_entities)')
for table,col in [('local_identity_reuse','donor_entity_id'),('media_entity_arr_status','entity_id')]:
    if table not in schema:
        projections.append(ident(table)+' AS (SELECT NULL AS '+ident(col)+' WHERE 0)')
        report['unavailable'].append({'diagnostic':table,'error':'table absente ; classification projetée uniquement'})
report['classification_projected']=bool(projections)
for n,sql in enumerate(statements(b['docs/diagnostics/retention-v2-readonly.sql'])):
    for name, generated in run('generator_'+str(n),sql):
        if projections:
            generated='WITH '+', '.join(projections)+', '+generated.lstrip()[5:]
        run(name,generated)
for n,sql in enumerate(statements(b['docs/diagnostics/sqlite-maintenance-readonly.sql'])):
    run('sqlite_a5_'+str(n),sql)
run('table_index_bytes', 'SELECT name,count(*) pages,sum(pgsize) bytes,sum(payload) payload_bytes,sum(unused) unused_bytes FROM dbstat GROUP BY name ORDER BY bytes DESC')
report['database_files_bytes']={s:(root/('feedarr.db'+s)).stat().st_size
    for s in ('','-wal','-shm') if (root/('feedarr.db'+s)).exists()}
# Dépendances indépendantes : les flags se recouvrent, ne pas les additionner.
if 'media_entities' in schema:
    cols=set(schema['media_entities'])
    dep=[]
    for table, fields in schema.items():
        if table=='media_entities': continue
        targets={x for x in fields if x in ('entity_id','media_entity_id','donor_entity_id')}
        for fk in c.execute('PRAGMA foreign_key_list('+ident(table)+')'):
            if fk[2].lower()=='media_entities': targets.add(fk[3])
        for field in targets:
            dep.append('EXISTS(SELECT 1 FROM '+ident(table)+' d WHERE d.'+ident(field)+'=me.id)')
    def present(fields):
        return '('+' OR '.join('NULLIF(CAST(me.'+ident(x)+" AS TEXT),'') IS NOT NULL" for x in fields if x in cols)+')' if any(x in cols for x in fields) else '0'
    provenance="COALESCE(me.retention_origin,'unknown')" if 'retention_origin' in cols else "'unknown_schema'"
    linked='EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=me.id)' if 'entity_id' in schema.get('releases',[]) else 'NULL'
    age="CASE WHEN me.orphaned_at_ts IS NULL OR me.orphaned_at_ts<=0 THEN 'unknown' WHEN me.orphaned_at_ts>unixepoch()-30*86400 THEN '<30d' WHEN me.orphaned_at_ts>unixepoch()-90*86400 THEN '30-90d' WHEN me.orphaned_at_ts>unixepoch()-365*86400 THEN '90-365d' ELSE '>=365d' END" if 'orphaned_at_ts' in cols else "'unknown'"
    flags=[provenance,linked,age,
      present(['manual_match_provider','manual_match_type','manual_match_id']),
      present(['tmdb_id','tvdb_id','imdb_id','ext_provider_id']),
      present([x for x in cols if x.startswith('ext_') and x not in ('ext_provider','ext_provider_id','ext_snapshot_version','ext_updated_at_ts')]),
      '('+(' OR '.join(dep) or '0')+')',
      present(['request_tmdb_id','request_tmdb_status','request_tmdb_updated_at_ts'])]
    run('entity_evidence', 'SELECT '+', '.join(x+' AS f'+str(i) for i,x in enumerate(flags))+', count(*) AS count FROM media_entities me GROUP BY '+','.join(str(i+1) for i in range(len(flags))))
    report['entity_evidence_flags']=['provenance','linked_release','orphan_age','explicit_manual_fields','external_claim_not_verified_identity','metadata_present','persistent_dependency','request']
# Références physiques de tous les propriétaires conventionnels, cache compris.
for field in ('poster_file','poster_store_dir','store_dir'):
    owners=[(t,field) for t,fields in schema.items() if field in fields]
    if owners:
        union=' UNION ALL '.join('SELECT '+ident(f)+' COLLATE NOCASE AS resource FROM '+ident(t)+' WHERE '+ident(f)+" IS NOT NULL AND "+ident(f)+"<>''" for t,f in owners)
        run('owners_'+field,'WITH owners AS ('+union+'), grouped AS (SELECT resource,count(*) n FROM owners GROUP BY resource COLLATE NOCASE) SELECT count(*) distinct_names,sum(n) references_total,sum(n>1) shared_names FROM grouped')
# Réutiliser l'inventaire existant, une seule énumération physique.
ns={'__name__':'a6_inventory'}
exec(compile(b['feedarr-poster-storage-audit.py'],'<existing-inventory>','exec'),ns)
try:
    rows=ns['database_snapshot'](root/'feedarr.db')
    report['inventory']=ns['analyze'](root,rows)
except (sqlite3.Error,OSError) as e:
    report['unavailable'].append({'diagnostic':'existing_inventory','error':str(e)})
c.rollback()
c.close()
print(json.dumps(report,sort_keys=True))
```
<!-- A6_DRIVER_END -->

## Interprétation et limites obligatoires

- Les résultats `entity_counts` reprennent les protections A2 : manuel, provenance inconnue/legacy, dépendances, preuves P4, Arr, requêtes, données inconnues, grâce de 30 jours. La source désactivée reste protégée par sa release, sans filtrage sur son activité. Des colonnes/tableaux projetés ou diagnostics indisponibles interdisent toute conclusion d'éligibilité définitive.
- `entity_evidence` donne des flags indépendants, y compris pour les legacy. Des champs manuels vides ne prouvent pas l'absence d'une correction historique. Des identifiants externes déclarés ne prouvent pas leur validité ni la reconstructibilité. La cohorte sans identité déclarée ni dépendance connue demeure incertaine ; aucune adoption automatique en `automatic`.
- `cache_cohorts` distingue manuel, automatique corroboré et inconnu, avec propriétaires physiques et preuves d'identité. `last_seen_ts` n'est jamais une preuve d'inactivité. Aucun scénario ne supprime ce cache.
- L'inventaire historique ouvre sa propre transaction : sa photographie de références peut différer de celle des cohortes. `flat_without_release_or_entity_reference` peut inclure des fichiers cache-only. `current_gc_candidates` est une métrique historique fondée sur la projection `poster_store_refs`, **pas** l'éligibilité A1–A5. Les entités orphelines restent des propriétaires. Les ensembles Python historiques sont sensibles à la casse, contrairement au GC NOCASE. Ne jamais transformer ces métriques en liste de suppression.
- Une référence logique vers un store absent n'offre aucun gain disque. Les références partagées/cache-only, fichiers manuels/inconnus, liens symboliques et fichiers récents restent protégés. Les sommes par propriétaire ne doivent pas être additionnées comme des octets distincts.
- A4 ne permet que des copies dérivées démontrées : identité TMDB/snapshot vérifiés, provenance automatique, protections A2, grâce 30 jours, original plat conservé, store strictement attendu, décodage et identité binaire vérifiés sous lease. Cet inventaire ne réalise pas la validation Skia ni la revalidation transactionnelle : **aucune ressource n'est certifiée reconstructible par sa seule extension ou son nom**. Métadonnées et originaux : zéro éviction dans les scénarios actuels.
- `dbstat` absent signifie taille par table/index indisponible. `freelist_count × page_size` mesure l'espace interne réutilisable, pas une baisse du fichier. La taille WAL n'est pas du stockage récupérable garanti. Aucune présence de 0066 n'est présumée ; comparer migrations, DDL et plans NOCASE réellement obtenus.
- Tailles logiques, allocation physique, compression Btrfs, hardlinks et snapshots diffèrent. Une estimation des octets réellement rendus au volume peut avoir une borne basse de zéro même après suppression logique.
- Le parcours physique existant reste complet et peut coûter des I/O ; deux instances sont traitées séquentiellement. Lancer hors charge. Il n'ajoute aucun worker ni journal applicatif. L'exécution n'est pas bornée par le budget A3 : c'est un diagnostic manuel, pas un cycle de maintenance.

## Scénarios à chiffrer après réception des sorties

| Scénario | Candidats autorisables | Borne actuelle des gains |
|---|---|---|
| S0 — observation | aucun | 0 octet |
| S1 — collecteurs A1 existants | automatiques réellement orphelins, ancienneté et tous propriétaires revalidés | basse 0 ; haute non mesurée |
| S2 — A2 puis GC | automatiques éligibles, sans preuve/dépendance protégée | 0–755 entités historiques avant contrôles ; octets non mesurés |
| S3 — A4 | copies dérivées vérifiées, originaux conservés | basse 0 ; haute non mesurée, pas la somme de tous les stores |
| S4 — legacy sans preuve exploitable | expertise uniquement | aucun gain autorisé |

Le rapport JSON permettra les cohortes réelles et les tailles agrégées. Il ne suffira pas à certifier une borne haute physique A4 ou un espace libéré SQLite : ces valeurs doivent rester « non démontrées » tant que les validations manquantes ne sont pas réalisées. Ne pas extrapoler 150 Mo au prorata du nombre d'entités.

## Propositions A6.2 à valider

1. Exploiter les deux sorties, vérifier les diagnostics indisponibles et établir les cohortes exclusives ; comparer patrimoine legacy et bêta sans assimiler les versions de schéma.
2. Si nécessaire, compléter uniquement le diagnostic par un inventaire unifié sous snapshot cohérent : propriétaires NOCASE de toutes les tables, octets distincts, fichiers cache-only, copies dérivées avec preuve binaire/décodage. Conserver séparément « certainement protégé », « candidat démontré », « provenance incertaine ».
3. Quantifier les scénarios sur cette photographie, sans soustraire les ressources partagées deux fois. L'absence d'identité/de dépendance n'autorise aucune purge legacy.
4. Toute évolution du traitement legacy nécessite une preuve durable de provenance et une validation distincte. Matching P7, preuves P4/P6A, corrections manuelles, cache et sources désactivées restent gelés.

Si SQLite ne peut pas lire le WAL en `:ro`, arrêter. Proposer un snapshot Btrfs cohérent de **tout le répertoire de données** (BDD, WAL, SHM et posters), monté en lecture seule, à faire valider séparément. Ne pas copier la BDD active seule, ne pas créer de SHM, ne pas contourner par `immutable=1`, et ne pas forcer de checkpoint. Même un snapshot atomique doit passer le contrôle SQLite avant exploitation.
