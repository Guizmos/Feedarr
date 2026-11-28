#!/usr/bin/env python3
"""Offline V1 history retirement rehearsal. Operates only on copies it creates."""
import argparse
import fcntl
from collections import Counter, defaultdict
from contextlib import closing
import hashlib
import json
from pathlib import Path
import shutil
import sqlite3
import stat
import tempfile

DB = "feedarr.db"
PROGRESS = "history_retirement_a64"
ACCEPT = "ACCEPT_LEGACY_CORRECTIONS_MAY_ONLY_EXIST_IN_ARCHIVE"
ENTITY = "media_entities"
CACHE = "poster_matches"
KNOWN_ENTITY = set("""
id unified_category title_clean year poster_file poster_updated_at_ts created_at_ts updated_at_ts
tmdb_id tmdb_media_type tvdb_id imdb_id ext_snapshot_version ext_provider ext_provider_id
ext_title ext_overview ext_tagline ext_genres ext_release_date ext_runtime_minutes ext_rating ext_votes
ext_updated_at_ts ext_directors ext_writers ext_cast request_tmdb_id request_tmdb_status
request_tmdb_updated_at_ts poster_key poster_store_dir retention_origin orphaned_at_ts
manual_match_provider manual_match_type manual_match_id match_revision
""".split())
KNOWN_CACHE = set("""
fingerprint media_type normalized_title year season episode ids_json confidence match_source poster_file
poster_provider poster_provider_id poster_lang poster_size created_ts last_seen_ts last_attempt_ts last_error
""".split())


def quote(identifier):
    return '"' + identifier.replace('"', '""') + '"'


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def fingerprint(obj):
    return hashlib.sha256(json.dumps(obj, sort_keys=True).encode()).hexdigest()


def check_offline(root):
    if not root.is_dir() or not (root / "posters").is_dir() or (root / "posters").is_symlink():
        raise ValueError("Expected an offline data copy with a posters directory")
    for suffix in ("-wal", "-shm", "-journal"):
        sidecar = root / (DB + suffix)
        if sidecar.exists() or sidecar.is_symlink():
            raise ValueError("SQLite sidecar present. Use a closed, coherent technical copy.")
    if not (root / DB).is_file() or (root / DB).is_symlink() or (root / DB).stat().st_nlink != 1:
        raise ValueError("Expected a regular feedarr.db")
    for relative in ("configuration-restore/plan.bin", "configuration-restore/pending.json",
                     "configuration-restore/operation.json"):
        if (root / relative).exists():
            raise ValueError("Restore operation present")


def files(root):
    for path in sorted(root.rglob("*")):
        mode = path.lstat().st_mode
        if stat.S_ISDIR(mode):
            continue
        if not stat.S_ISREG(mode):
            raise ValueError("Data copy contains a symlink or a special file")
        yield path.relative_to(root).as_posix(), path


def manifest(root):
    check_offline(root)
    return {name: [path.stat().st_size, digest(path)] for name, path in files(root)}


def connect(root, writable=False):
    connection = sqlite3.connect((root / DB).as_uri() + ("?mode=rw" if writable else "?mode=ro&immutable=1"),
                                 uri=True, timeout=2, isolation_level=None)
    connection.row_factory = sqlite3.Row
    connection.execute("PRAGMA foreign_keys=ON")
    if not writable:
        connection.execute("PRAGMA query_only=ON")
    return connection


def schema(connection):
    migrations = [r[0] for r in connection.execute("SELECT id FROM schema_migrations ORDER BY id")]
    if "0065_local_identity_reuse.sql" not in migrations:
        raise ValueError("Run only on a copy already migrated to V2 P7")
    names = [row[1] for row in connection.execute("PRAGMA table_list")
             if row[0] == "main" and row[2] == "table" and not row[1].startswith("sqlite_")]
    tables = {name: {column[1] for column in connection.execute("PRAGMA table_xinfo(" + quote(name) + ")")}
              for name in names}
    for name, required in ((ENTITY, KNOWN_ENTITY), (CACHE, KNOWN_CACHE),
                           ("releases", {"entity_id", "poster_file", "title_clean", "year"}),
                           ("local_identity_reuse", {"donor_entity_id"}),
                           ("media_entity_arr_status", {"entity_id"})):
        if not required <= tables.get(name, set()):
            raise ValueError(f"Incomplete V2 schema for {name}")
    return migrations, tables


def rows(connection, table):
    return connection.execute("SELECT * FROM " + quote(table))


def dependencies(connection, tables):
    protected = {ENTITY: set(), CACHE: set()}
    blocked = set()
    for table, fields in tables.items():
        for fk in connection.execute("PRAGMA foreign_key_list(" + quote(table) + ")"):
            if fk[2].lower() not in protected:
                continue
            target = fk[2].lower()
            if fk[4] not in (None, "id" if target == ENTITY else "fingerprint") or fk[1] != 0:
                blocked.add(target)
            else:
                protected[target].update(r[0] for r in
                    connection.execute(f"SELECT DISTINCT {quote(fk[3])} FROM {quote(table)}"))
        for column in fields & {"entity_id", "media_entity_id", "donor_entity_id",
                                "poster_match_fingerprint", "poster_match_id", "poster_match_key"}:
            target = ENTITY if column.endswith("entity_id") else CACHE
            protected[target].update(r[0] for r in
                connection.execute(f"SELECT DISTINCT {quote(column)} FROM {quote(table)}"))
    for row in connection.execute("SELECT tbl_name,name FROM sqlite_schema WHERE type='trigger'"):
        if row[0] in protected and tuple(row) != (ENTITY, "trg_entity_orphan_created"):
            blocked.add(row[0])
    return protected, blocked


def key(value):
    return value.casefold() if isinstance(value, str) else ""


def manual(row):
    return "manual" in key(row["match_source"]) or "-manual" in key(row["poster_file"])


def cache_payload_known(row):
    if not row["fingerprint"] or not row["normalized_title"]:
        return False
    if row["ids_json"] is None:
        return True
    try:
        payload = json.loads(row["ids_json"])
        return isinstance(payload, dict) and set(payload) <= {
            "TmdbId", "TvdbId", "TvmazeId", "IgdbId", "ImdbId", "TmdbMediaType", "HasAny"
        } and all(value is None or type(value) in (int, str, bool) for value in payload.values())
    except (TypeError, ValueError, UnicodeError):
        return False


def classify(connection, historical_files=None):
    migrations, tables = schema(connection)
    protected, blocked = dependencies(connection, tables)
    releases = list(rows(connection, "releases"))
    entities = list(rows(connection, ENTITY))
    cache = list(rows(connection, CACHE))
    linked = {r["entity_id"] for r in releases}
    manually_locked = [row for row in entities if row["retention_origin"] == "manual"
                        or any(row[f"manual_match_{field}"] is not None for field in ("provider", "type", "id"))]
    manually_renamed = [row for row in releases if "title_manual_override" in row.keys()
                        and row["title_manual_override"]]
    manual_files = ({key(row["poster_file"]) for row in cache if manual(row)}
                    | {key(row["poster_file"]) for row in manually_locked + manually_renamed}) - {""}
    manual_titles = ({(row["normalized_title"], row["year"]) for row in cache if manual(row)}
                     | {(row["title_clean"], row["year"]) for row in manually_locked + manually_renamed})
    arr = {r[0] for r in connection.execute("SELECT entity_id FROM media_entity_arr_status")}
    donors = {r[0] for r in connection.execute("SELECT donor_entity_id FROM local_identity_reuse")}
    reasons = {ENTITY: Counter(), CACHE: Counter()}
    selected_entities = set()
    for row in entities:
        eid = row["id"]
        if eid in linked:
            reason = "release_including_disabled_source"
        elif (row["retention_origin"] == "manual"
              or any(row[f"manual_match_{field}"] is not None for field in ("provider", "type", "id"))
              or "-manual" in key(row["poster_file"]) or key(row["poster_file"]) in manual_files
              or "-manual" in key(row["poster_store_dir"])
              or (row["title_clean"], row["year"]) in manual_titles):
            reason = "manual_evidence"
        elif eid in donors or row["ext_snapshot_version"] is not None:
            reason = "matching_proof"
        elif eid in arr:
            reason = "arr_status"
        elif (row["request_tmdb_id"] is not None or row["request_tmdb_status"]
              or row["request_tmdb_updated_at_ts"] is not None):
            reason = "request"
        elif eid in protected[ENTITY]:
            reason = "persistent_dependency"
        elif ENTITY in blocked or any(row[c] not in (None, "") for c in tables[ENTITY] - KNOWN_ENTITY):
            reason = "unknown_schema_or_data"
        elif row["retention_origin"] != "legacy_unknown":
            reason = "outside_legacy_scope"
        else:
            reason = "archive_candidate"
            selected_entities.add(eid)
        reasons[ENTITY][reason] += 1

    # Keep cache evidence for any surviving release/entity or other persistent owner.
    surviving = releases + [r for r in entities if r["id"] not in selected_entities]
    kept_titles = {(r["title_clean"], r["year"]) for r in surviving}
    kept_files = {key(r["poster_file"]) for r in surviving} | manual_files
    retained_ids = {field: {r[field] for r in surviving if field in r.keys() and r[field]}
                    for field in ("tmdb_id", "tvdb_id", "imdb_id")}
    retained_external = {(r["ext_provider"], str(r["ext_provider_id"])) for r in surviving
                         if "ext_provider" in r.keys() and r["ext_provider_id"]}
    for table, fields in tables.items():
        if table not in (ENTITY, CACHE, "releases") and "poster_file" in fields:
            kept_files.update(key(r[0]) for r in
                              connection.execute("SELECT poster_file FROM " + quote(table)))
    legacy_files = {key(r["poster_file"]) for r in entities if r["id"] in selected_entities} - {""}
    attributable = legacy_files if historical_files is None else historical_files
    selected_cache = set()
    for row in cache:
        filename = key(row["poster_file"])
        if manual(row) or filename in manual_files or (row["normalized_title"], row["year"]) in manual_titles:
            reason = "manual_evidence"
        elif filename in kept_files or (row["normalized_title"], row["year"]) in kept_titles:
            reason = "retained_owner"
        elif row["fingerprint"] in protected[CACHE]:
            reason = "persistent_dependency"
        elif (CACHE in blocked or not cache_payload_known(row)
              or any(row[c] not in (None, "") for c in tables[CACHE] - KNOWN_CACHE)):
            reason = "unknown_schema_or_data"
        elif filename not in attributable:
            reason = "not_tied_to_archived_legacy"
        else:
            ids = json.loads(row["ids_json"] or "{}")
            local_identity = any(ids.get(provider) in retained_ids[field]
                                 for provider, field in (("TmdbId", "tmdb_id"), ("TvdbId", "tvdb_id"),
                                                         ("ImdbId", "imdb_id")))
            external_identity = any(ids.get(field) is not None and (provider, str(ids[field])) in retained_external
                                    for field, provider in (("TvmazeId", "tvmaze"), ("IgdbId", "igdb")))
            if local_identity or external_identity:
                reason = "retained_identity_evidence"
            else:
                reason = "archive_candidate"
                selected_cache.add(row["fingerprint"])
        reasons[CACHE][reason] += 1
    return migrations, tables, reasons, {ENTITY: selected_entities, CACHE: selected_cache}, legacy_files


def physical_candidates(root, connection, tables, selected):
    flat = defaultdict(set)
    stores = defaultdict(set)
    for table, fields in tables.items():
        columns = fields & {"poster_file", "poster_path", "poster_store_dir", "store_dir"}
        if not columns:
            continue
        for row in rows(connection, table):
            identity = row["id"] if table == ENTITY else row["fingerprint"] if table == CACHE else None
            removed = identity in selected.get(table, ())
            for column in columns:
                value = key(row[column])
                if value:
                    if column in ("poster_file", "poster_path"):
                        flat[value.replace("\\", "/").rsplit("/", 1)[-1]].add(removed)
                    else:
                        stores[value].add(removed)
    summary = {"flat_files": 0, "flat_bytes": 0, "store_files": 0, "store_bytes": 0}
    aliases = Counter()
    physical = []
    for name, path in files(root / "posters"):
        aliases[name.casefold()] += 1
        physical.append((name, path))
    for name, path in physical:
        parts = name.casefold().split("/")
        if (aliases[name.casefold()] != 1 or path.stat().st_nlink != 1
                or any("-manual" in part for part in parts)):
            continue
        if len(parts) == 1 and flat[parts[0]] == {True}:
            group = "flat"
        elif len(parts) == 3 and parts[0] == "store" and stores[parts[1]] == {True}:
            group = "store"
        else:
            continue
        summary[group + "_files"] += 1
        summary[group + "_bytes"] += path.stat().st_size
    return summary


def plan(root, inventory=None):
    inventory = manifest(root) if inventory is None else inventory
    with closing(connect(root)) as connection:
        migrations, tables, reasons, selected, historical = classify(connection)
        counts = {table: dict(sorted(reason.items())) for table, reason in reasons.items()}
        report = {
            "migrations": migrations,
            "reasons": counts,
            "counts": {table: {"before": sum(counts[table].values()), "retire": len(ids),
                               "after": sum(counts[table].values()) - len(ids)}
                       for table, ids in selected.items()},
            "potential_logical_bytes": physical_candidates(root, connection, tables, selected),
        }
    identity = fingerprint({"inventory": inventory, "report": report,
                            "ids": {t: sorted(ids) for t, ids in selected.items()}})
    return {"plan_id": identity, **report}, selected, historical


def integrity(root):
    check_offline(root)
    with closing(connect(root)) as connection:
        if [row[0] for row in connection.execute("PRAGMA integrity_check")] != ["ok"]:
            raise ValueError("SQLite integrity check failed")
        if connection.execute("PRAGMA foreign_key_check").fetchone() is not None:
            raise ValueError("SQLite foreign key check failed")


def copy_verified(source, destination, expected, prepare=None):
    if destination.exists() or destination.is_symlink():
        raise ValueError("Destination must not exist")
    with tempfile.TemporaryDirectory(dir=destination.parent, prefix=".a64-") as staging:
        restored = Path(staging) / "data"
        shutil.copytree(source, restored, symlinks=True)
        if manifest(restored) != expected:
            raise ValueError("Incomplete or corrupt copy")
        integrity(restored)
        if prepare is not None:
            prepare(restored)
        restored.rename(destination)


def verify_archive(archive):
    document = json.loads((archive / "manifest.json").read_text())
    actual = manifest(archive / "data")
    if document.get("format") != 1 or actual != document.get("files"):
        raise ValueError("Incomplete or corrupt archive")
    integrity(archive / "data")
    report, selected, historical = plan(archive / "data", inventory=actual)
    if report != document.get("plan"):
        raise ValueError("Archived plan does not match the data")
    return document, selected, historical


def archive_data(source, destination, rehearsal, expected_plan):
    expected = manifest(source)
    report, _, _ = plan(source, inventory=expected)
    if report["plan_id"] != expected_plan or destination.exists() or rehearsal.exists():
        raise ValueError("Plan changed or destination already exists")
    with tempfile.TemporaryDirectory(dir=destination.parent, prefix=".a64-") as staging:
        package = Path(staging) / "archive"
        package.mkdir(mode=0o700)
        copy_verified(source, package / "data", expected)
        if plan(package / "data", inventory=expected)[0] != report:
            raise ValueError("Source changed after dry-run")
        (package / "manifest.json").write_text(json.dumps(
            {"format": 1, "plan": report, "files": expected}, indent=2))
        copy_verified(package / "data", rehearsal, expected)
        package.rename(destination)
    return report


def apply(archive, rehearsal, output, expected_plan, acceptance):
    if acceptance != ACCEPT:
        raise ValueError("Explicit acceptance of the legacy correction risk is required")
    document, approved, historical = verify_archive(archive)
    if document["plan"]["plan_id"] != expected_plan or manifest(rehearsal) != document["files"]:
        raise ValueError("Approved plan or rollback rehearsal does not match archive")
    integrity(rehearsal)
    seal = fingerprint(document)

    def initialize_result(restored):
        with closing(connect(restored, writable=True)) as connection:
            connection.execute("INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES(?,?,unixepoch())",
                               (PROGRESS, json.dumps({"seal": seal, ENTITY: 0, CACHE: 0})))

    if not output.exists():
        copy_verified(archive / "data", output, document["files"], prepare=initialize_result)
    check_offline(output)
    with closing(connect(output)) as check:
        saved = check.execute("SELECT value_json FROM app_settings WHERE key=?", (PROGRESS,)).fetchone()
        if saved is None or json.loads(saved[0]).get("seal") != seal:
            raise ValueError("Output must be a rehearsal created from this archive")

    # The progress record commits with the batch, so a restart cannot skip a failed batch.
    # BEGIN IMMEDIATE and data_version reject any intervening publication or other writer.
    with closing(connect(output, writable=True)) as connection, closing(connect(archive / "data")) as original:
        connection.execute("BEGIN IMMEDIATE")
        saved = connection.execute("SELECT value_json FROM app_settings WHERE key=?", (PROGRESS,)).fetchone()
        progress = json.loads(saved[0]) if saved else {}
        if progress.get("seal") != seal:
            raise ValueError("Output must be a rehearsal created from this archive")
        version = connection.execute("PRAGMA data_version").fetchone()[0]
        _, _, _, current, _ = classify(connection, historical)
        connection.rollback()
        for table, primary in ((ENTITY, "id"), (CACHE, "fingerprint")):
            keys = sorted(approved[table])
            start = progress[table]
            if type(start) is not int or not 0 <= start <= len(keys):
                raise ValueError("Invalid rehearsal progress")
            for index in range(start, len(keys), 10):
                connection.execute("BEGIN IMMEDIATE")
                if connection.execute("PRAGMA data_version").fetchone()[0] != version:
                    raise ValueError("Concurrent SQLite writer detected")
                batch = keys[index:index + 10]
                statement = f"SELECT * FROM {quote(table)} WHERE {quote(primary)}=?"
                for item in batch:
                    row = connection.execute(statement, (item,)).fetchone()
                    expected_row = original.execute(statement, (item,)).fetchone()
                    if item not in current[table] or row is None or tuple(row) != tuple(expected_row):
                        raise ValueError("Approved row or dependency changed; stop and restore the isolated copy")
                    connection.execute(f"DELETE FROM {quote(table)} WHERE {quote(primary)}=?", (item,))
                progress[table] = index + len(batch)
                connection.execute("""
                    INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES(?,?,unixepoch())
                    ON CONFLICT(key) DO UPDATE SET value_json=excluded.value_json, updated_at_ts=excluded.updated_at_ts
                    """, (PROGRESS, json.dumps(progress)))
                connection.commit()
        after = {table: connection.execute("SELECT count(*) FROM " + quote(table)).fetchone()[0]
                 for table in approved}
    integrity(output)
    return {"plan": document["plan"], "actual_after": after,
            "retired": {table: progress[table] for table in approved}, "physical_deletions": 0}


def disjoint(paths):
    for index, left in enumerate(paths):
        for right in paths[index + 1:]:
            if left == right or left.is_relative_to(right) or right.is_relative_to(left):
                raise ValueError("Source, archive, rehearsal and result must be separate directories")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("plan").add_argument("source", type=Path)
    for name, dirs in (("archive", ("source", "archive", "rehearsal")),
                       ("apply", ("archive", "rehearsal", "output")),
                       ("restore", ("archive", "output"))):
        command = commands.add_parser(name)
        for directory in dirs:
            command.add_argument(directory, type=Path)
        if name != "restore":
            command.add_argument("--plan-id", required=True)
        if name == "apply":
            command.add_argument("--accept", required=True)
    args = parser.parse_args()
    paths = {name: value.resolve() for name, value in vars(args).items() if isinstance(value, Path)}
    try:
        disjoint(list(paths.values()))
        if args.command == "plan":
            result = plan(paths["source"])[0]
        elif args.command == "archive":
            result = archive_data(paths["source"], paths["archive"], paths["rehearsal"], args.plan_id)
        elif args.command == "apply":
            lock = paths["output"].with_name(paths["output"].name + ".a64.lock")
            with lock.open("a") as handle:
                fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
                result = apply(**paths, expected_plan=args.plan_id, acceptance=args.accept)
        else:
            document, _, _ = verify_archive(paths["archive"])
            copy_verified(paths["archive"] / "data", paths["output"], document["files"])
            result = {"restored": True, "plan_id": document["plan"]["plan_id"]}
        print(json.dumps(result, indent=2))
    except (OSError, ValueError, sqlite3.Error) as error:
        parser.exit(1, f"Stopped: {error}\n")


if __name__ == "__main__":
    main()
