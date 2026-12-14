"""Freeze and compare real releases with the existing parser and identification runners."""
import argparse
import base64
import collections
import csv
import hashlib
import json
import os
from pathlib import Path
import sqlite3
import subprocess

import benchmark as bench

HERE = Path(__file__).resolve().parent
LOCAL = HERE / "local"
FIELD_NAMES = {
    "TitleClean": "title_clean", "Year": "year", "Season": "season", "Episode": "episode",
    "Resolution": "resolution", "Source": "source", "Codec": "codec",
    "ReleaseGroup": "release_group", "MediaType": "media_type",
}
CATEGORIES = ("Autre", "Film", "Serie", "Emission", "Spectacle", "JeuWindows", "Animation", "Anime", "Audio", "Book", "Comic")
HOLDOUT = {"53": "262469", "109": "40546", "252": "17937", "262": "70678", "469": "112160",
           "578": "12409", "582": "307903", "767": "42009", "772": "124204", "825": "281004"}


def file_hash(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def rss_evidence(value):
    try:
        row = json.loads(value or "null")
    except (ValueError, TypeError):
        return None
    if not isinstance(row, dict) or row.get("Version") != 1:
        return None
    fields = ("Version", "TmdbId", "TvdbId", "ImdbId", "Synopsis", "ConflictingClaims")
    return json.dumps({key: row.get(key) for key in fields if key in row}, ensure_ascii=False)


def freeze(source, out):
    out.mkdir(mode=0o700, parents=True, exist_ok=False)
    snapshot = out / "snapshot.sqlite"
    snapshot.touch(mode=0o600)
    with sqlite3.connect(source.resolve().as_uri() + "?mode=ro", uri=True) as db, sqlite3.connect(snapshot) as copy:
        db.backup(copy)
        if copy.execute("PRAGMA quick_check").fetchone() != ("ok",):
            raise ValueError("sqlite_quick_check_failed")
    with sqlite3.connect(snapshot.as_uri() + "?immutable=1", uri=True) as copy:
        copy.row_factory = sqlite3.Row
        rows = copy.execute("""
            SELECT r.*,s.source_kind, e.manual_match_provider,
                   coalesce(r.ext_provider_id,e.ext_provider_id) historical_id
            FROM releases r LEFT JOIN sources s ON s.id=r.source_id
            LEFT JOIN media_entities e ON e.id=r.entity_id
            ORDER BY coalesce(nullif(r.published_at_ts,0),r.created_at_ts) DESC,r.id DESC LIMIT 250
        """).fetchall()
    if len(rows) != 250:
        raise ValueError("recent_corpus_requires_250_releases")
    entries = {}
    observations = {}
    labels = {}

    def add(id, raw, category, cohort, **fields):
        if id in entries:
            if entries[id]["raw"] == raw and entries[id]["category"] == category:
                entries[id]["cohorts"].append(cohort)
                return
            id = f"{cohort}:{id}"
        entries[id] = dict(id=id, raw=raw, category=category, cohorts=[cohort], **fields)

    for row in rows:
        id = str(row["id"])
        add(id, row["title"], row["unified_category"] or "Autre", "recent",
            rssEvidence=rss_evidence(row["raw_json"]), categoryId=row["category_id"], stdCategoryId=row["std_category_id"],
            specCategoryId=row["spec_category_id"], categoryIds=row["category_ids"], isDirectRss=row["source_kind"] == "rss")
        observations[id] = dict(stored={field: row[column] for field, column in FIELD_NAMES.items()},
                                entityId=row["entity_id"], historicalId=row["historical_id"],
                                manual=bool(row["manual_match_provider"] or row["title_manual_override"]))

    m8 = LOCAL / "m8-c1"
    for path in sorted(m8.glob("case-*.json")):
        if path.stem.endswith("-cap"):
            continue
        row = bench.load(path)
        id = str(row["item"]["id"])
        add(id, row["item"]["raw"], "Film", "M8", mediaType="movie")
        if id in {"129633", "129666", "134205"}:
            labels[id] = dict(provider="tmdb", providerId=str(row["item"]["expected"]),
                              evidence="M8-C1 independent references", abstentionReviewed=False)
    case = bench.load(HERE / "fixtures/m8-c3-ntflx.json")
    witness = case["witness"]
    witness_id = str(witness["releaseId"])
    add(witness_id, witness["raw"], witness["category"], "M8-C3")
    labels[witness_id] = dict(evidence="M8-C3 release title and technical suffix",
        parserExpected=case["parserExpected"], abstentionReviewed=False)

    h = bench.load(HERE / "fixtures/m8-c4-h.json")["witness"]
    add(str(h["releaseId"]), h["raw"], "Serie", "M8", mediaType="series")
    labels[str(h["releaseId"])] = dict(evidence="M8-C4 reviewed release",
        parserExpected={"TitleClean": "H", "Year": None, "MediaType": "series"}, abstentionReviewed=False)
    historical = {}
    for filename, cohort, ids in (
        ("m5-e/holdout-adaptive-input.json", "fixed", HOLDOUT),
        ("m5-d/input.json", "M8", {"M5-C-68705", "M5-C-115119", "M5-C-78110", "M5-C-118104"}),
    ):
        for replay in bench.load(LOCAL / filename)["adaptiveComparison"]:
            item = replay["Input"]
            if item["Id"] not in ids:
                continue
            id = item["Id"]
            context = item["Context"]
            category = next(value for key, value in context.items() if key.lower() == "category")
            add(id, item["Raw"], CATEGORIES[category] if isinstance(category, int) else category, cohort)
            for key in list(context):
                if key.lower() in {"trustedidentityhint", "establishedidentity", "hasmanualcorrection", "islocked"}:
                    context.pop(key)
            historical[id] = replay
            if cohort == "fixed":
                owners = [c["Identity"] for c in item["Candidates"] if c["Identity"]["Id"] == HOLDOUT[id]]
                if owners:
                    labels[id] = dict(provider=owners[0]["Provider"], providerId=HOLDOUT[id],
                                      evidence="M5-E independent holdout references", abstentionReviewed=False)
    for replay in bench.load(LOCAL / "m4-g/reference-input.json")["exactComparison"]:
        id = replay["Id"]
        if id not in {"37154-exclusion-isolee", "37317-exclusion-isolee", "82403-exclusion-isolee", "101936-exclusion-isolee"}:
            continue
        add(id, replay["Raw"], replay["Context"]["Category"], "M8")
        for key in ("TrustedIdentityHint", "EstablishedIdentity", "HasManualCorrection", "IsLocked"):
            replay["Context"].pop(key, None)
        historical[id] = dict(Input=replay, RequestsUsed=0, Captures=[])

    bench.write(out / "corpus.json", {"entries": list(entries.values())})
    bench.write(out / "observations.json", observations)
    bench.write(out / "references.json", labels)
    bench.write(out / "projections.json", {"adaptiveComparison": list(historical.values())})
    # No reconstructed response is promoted into the complete-body replay archive.
    bench.write(out / "captures.json", [])
    bench.write(out / "manifest.json", {p.name: file_hash(p) for p in (
        snapshot, out / "corpus.json", out / "observations.json", out / "projections.json")})


def execute(runner, input_path, output_path):
    with output_path.open("wb") as stream, output_path.with_suffix(".stderr").open("wb") as log:
        subprocess.run(["dotnet", str(runner.resolve()), str(input_path)], stdout=stream, stderr=log,
                       check=True, timeout=600)


def missing_requests(engine_results):
    requests = collections.defaultdict(lambda: collections.defaultdict(list))
    for engine, rows in engine_results.items():
        for id, row in rows.items():
            for request in sorted(set(row["missing"])):
                requests[request][engine].append(id)
    return {key: dict(owners) for key, owners in sorted(requests.items())}


def compare(frozen, out, old_runner, new_runner, old_source, new_source, capture_paths, review_path):
    out.mkdir(mode=0o700, parents=True, exist_ok=False)
    for name, digest in bench.load(frozen / "manifest.json").items():
        if file_hash(frozen / name) != digest:
            raise ValueError(f"frozen_input_changed: {name}")
    entries = bench.load(frozen / "corpus.json")["entries"]
    observations = bench.load(frozen / "observations.json")
    references = bench.load(review_path or frozen / "references.json")
    capture_by_key = {}
    for path in capture_paths or [frozen / "captures.json"]:
        for capture in bench.load(path):
            body = base64.b64decode(capture["bodyBase64"], validate=True)
            if capture.get("bodySha256") != hashlib.sha256(body).hexdigest():
                raise ValueError("capture_body_hash")
            prior = capture_by_key.setdefault(capture["key"], capture)
            if (prior["status"], prior["contentType"], prior["bodySha256"]) != (
                    capture["status"], capture["contentType"], capture["bodySha256"]):
                raise ValueError("conflicting_capture_for_request")
    captures = list(capture_by_key.values())
    # Group only identical decision inputs within the same candidate work. Keep
    # every occurrence, even when its outcome can be reused by its representative.
    groups = {}
    release_keys = {}
    excluded = {"id", "cohorts"}
    for row in entries:
        stored = observations.get(row["id"], {}).get("stored", {})
        work = (row["category"], (stored.get("TitleClean") or row["raw"]).casefold(), stored.get("Year"))
        key = (work, bench.digest({k: v for k, v in row.items() if k not in excluded}))
        release_keys[row["id"]] = str(len(groups)) if key not in groups else groups[key]["id"]
        groups.setdefault(key, dict(row, id=release_keys[row["id"]]))
    inputs = list(groups.values())
    representative_to_work = {row["id"]: key[0] for key, row in groups.items()}
    bench.write(out / "captures.json", captures)
    engine_results = {}
    for name, engine, runner in (("v2", "V2", new_runner), ("v3_previous", "V3", old_runner), ("v3_modified", "V3", new_runner)):
        input_file = out / f"{name}-input.json"
        bench.write(input_file, {"realReplay": {"engine": engine, "entries": inputs, "captures": captures}})
        output_file = out / f"{name}.jsonl"
        execute(runner, input_file, output_file)
        result = [json.loads(line) for line in output_file.read_text().splitlines()]
        engine_results[name] = {r["Id"]: r for r in result}
        if set(engine_results[name]) != {r["id"] for r in inputs} or len(result) != len(inputs):
            raise ValueError("incomplete_engine_run")

    bench.write(out / "missing-requests.json", missing_requests(engine_results))
    parser = {}
    for name, source in (("previous", old_source), ("modified", new_source)):
        parsed, source_hash = bench.run_parser(frozen / "corpus.json", 3, 1, source, temporal=True)
        bench.write(out / f"parser-{name}.json", dict(parsed, sourceHash=source_hash))
        parser[name] = {r["id"]: r for r in parsed["rows"]}

    projections = {}
    for name, runner in (("previous", old_runner), ("modified", new_runner)):
        path = out / f"projections-{name}.json"
        execute(runner, frozen / "projections.json", path)
        projections[name] = {r["Id"]: r for r in bench.load(path)["decisions"]}

    rows = []
    review = {}
    for entry in entries:
        id = entry["id"]
        label = references.get(id, {})
        record = dict(id=id, cohorts="+".join(entry["cohorts"]), category=entry["category"], raw=entry["raw"],
                      work_group=bench.digest(representative_to_work[release_keys[id]]),
                      representative=release_keys[id], reference=label.get("evidence"),
                      historical_observation=observations.get(id, {}).get("historicalId"))
        a, b = (parser[name][id] for name in ("previous", "modified"))
        record["parser_delta"] = a["parsed"] != b["parsed"]
        record["parser_temporal_delta"] = a["temporal"] != b["temporal"]
        for name, item in (("previous", a), ("modified", b)):
            record[f"parser_{name}_us"] = item["medianMicroseconds"]
            record[f"parser_{name}_allocations_bytes"] = item["parserAllocatedBytes"]
            expected = label.get("parserExpected", {})
            record[f"parser_{name}_verdict"] = ("correct" if all(item["parsed"].get(k) == v for k, v in expected.items())
                                                  else "incorrect") if expected else "unreviewed"
        for name, by_id in engine_results.items():
            r = by_id[release_keys[id]]
            r = {**r, "identity": f'{r["provider"]}:{r["providerId"]}' if r["providerId"] else ""}
            coverage = "missing-response" if r["missing"] else "archive-complete-for-executed-path"
            expected = f'{label.get("provider")}:{label.get("providerId")}'
            verdict = "not-evaluable" if r["missing"] else (
                ("unreviewed-identity" if not label.get("providerId") else "correct" if r["identity"] == expected else "incorrect")
                if r["identity"] else ("abstention-review-required" if not label.get("abstentionReviewed") else label["abstentionVerdict"]))
            for field in ("status", "identity", "published", "decisionReads", "artworkReads", "wallMs", "cpuMs", "allocatedBytes", "networkTransports", "posterFileSha256"):
                record[f"{name}_{field}"] = r[field]
            record[f"{name}_replay_http"] = len(r["calls"])
            record[f"{name}_missing"] = len(r["missing"])
            record[f"{name}_coverage"] = coverage
            record[f"{name}_verdict"] = verdict
        for name, projected in projections.items():
            if id in projected:
                decision = projected[id]["Execution"]["Decision"]
                record[f"projection_{name}"] = decision["Decision"]
                record[f"projection_{name}_identity"] = (decision.get("Identity") or {}).get("Id")
                if name == "modified":
                    record["projection_v2"] = projected[id]["Baseline"]["V2"]["Decision"]
                    record["projection_v2_identity"] = (projected[id]["Baseline"]["V2"].get("SelectedIdentity") or {}).get("Id")
        if id in projections["modified"]:
            latest = record.get("projection_modified_identity")
            for baseline in ("v2", "previous"):
                earlier = record.get(f"projection_{baseline}_identity")
                if earlier != latest:
                    review.setdefault(id, dict(status="reference-available" if label.get("providerId") else "review-required",
                        verification=label.get("evidence")))["projection_" + baseline] = earlier
                    review[id]["projection_modified"] = latest
        for baseline in ("v2", "v3_previous"):
            if record[f"{baseline}_missing"] or record["v3_modified_missing"]:
                continue
            earlier, later = record[f"{baseline}_identity"], record["v3_modified_identity"]
            record[f"identity_delta_{baseline}"] = earlier != later
            record[f"regression_{baseline}"] = record[f"{baseline}_verdict"] == "correct" and (
                record["v3_modified_verdict"] in {"incorrect", "unjustified-abstention"})
            if earlier != later:
                review.setdefault(id, dict(modified=later, verification=label.get("evidence"),
                    status="reference-available" if label.get("providerId") else "review-required"))[baseline] = earlier
        rows.append(record)
    with (out / "releases.csv").open("w", newline="") as stream:
        writer = csv.DictWriter(stream, list(dict.fromkeys(k for row in rows for k in row)))
        writer.writeheader()
        writer.writerows(rows)
    bench.write(out / "review-queue.json", review)
    bench.write(out / "references.json", references)
    bench.write(out / "replay-manifest.json", dict(corpus=file_hash(frozen/"corpus.json"), captures=file_hash(out/"captures.json"),
        references=file_hash(out/"references.json"), previous=file_hash(old_runner), modified=file_hash(new_runner),
        previousApi=file_hash(old_runner.with_name("Feedarr.Api.dll")), modifiedApi=file_hash(new_runner.with_name("Feedarr.Api.dll"))))
    result = ["# Validation continue Feedarr", "",
              f"{len(entries)} releases dont 250 récentes, {len({k[0] for k in groups})} groupes d’œuvre indicatifs, "
              f"{len(inputs)} entrées exécutées par moteur, {len(captures)} corps HTTP intégraux.", "",
              "| Parcours | Correctes | Incorrectes | Hors preuve | Posters publiés | Requêtes de rejeu | HTTP réseau | CPU ms | Allocations o | Durée ms |",
              "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|"]
    for name, by_id in engine_results.items():
        verdicts = collections.Counter(r[f"{name}_verdict"] for r in rows)
        values = list(by_id.values())
        result.append(f'| {name} | {verdicts["correct"]} | {verdicts["incorrect"]} | {verdicts["not-evaluable"]} | '
                      f'{sum(v["published"] and not v["missing"] for v in values)} | {sum(len(v["calls"]) for v in values)} | 0 | '
                      f'{sum(v["cpuMs"] for v in values):.1f} | {sum(v["allocatedBytes"] for v in values)} | {sum(v["wallMs"] for v in values):.1f} |')
    result += ["", f'{sum(r["parser_delta"] for r in rows)} différences de projection du parseur. '
               f'{sum(r["parser_temporal_delta"] for r in rows)} différences de qualification temporelle. '
               f'{sum("modified" in item for item in review.values())} divergences d’identité en bout de chaîne. '
               f'{sum(r.get("regression_v3_previous", False) for r in rows)} régressions d’identité vérifiées vs V3 précédente.', "",
               "Les métriques du tableau incluent les tentatives arrêtées par absence d’archive. "
               "Les requêtes de rejeu sont les accès au transport simulé. "
               "Les lectures logiques V3 et les compteurs V2 exposés par les diagnostics sont dans le CSV.", "",
               f"{len(projections['previous'])} projections historiques rejouées en comparaison décisionnelle à part. "
               "Elles ne mesurent ni la collecte ni la publication. Les références historiques de la base sont des observations.", ""]
    result.extend(["| Parcours | Abstentions justifiées | Abstentions injustifiées | Abstentions à revoir | Identités à vérifier |",
                   "|---|---:|---:|---:|---:|"])
    for name in engine_results:
        counts = collections.Counter(r[f"{name}_verdict"] for r in rows)
        result.append(f'| {name} | {counts["justified-abstention"]} | {counts["unjustified-abstention"]} | '
                      f'{counts["abstention-review-required"]} | {counts["unreviewed-identity"]} |')
    result += ["", f"Parsing contrôlé sur les champs annotés de {sum(r['parser_modified_verdict'] != 'unreviewed' for r in rows)} releases. "
               f"{sum(r['parser_modified_verdict'] == 'correct' for r in rows)} concordent dans la version modifiée.", ""]
    (out / "rapport.md").write_text("\n".join(result), encoding="utf-8")


def main():
    os.umask(0o077)
    cli = argparse.ArgumentParser(description=__doc__)
    sub = cli.add_subparsers(dest="action", required=True)
    f = sub.add_parser("freeze")
    f.add_argument("--db", type=Path, required=True)
    f.add_argument("--out", type=Path, required=True)
    c = sub.add_parser("compare")
    for option in ("frozen", "out", "previous-runner", "modified-runner", "previous-source", "modified-source"):
        c.add_argument("--" + option, type=Path, required=True)
    c.add_argument("--captures", action="append", type=Path)
    c.add_argument("--references", type=Path)
    args = cli.parse_args()
    if args.action == "freeze":
        freeze(args.db, bench.local_output(args.out))
    else:
        compare(bench.local_output(args.frozen), bench.local_output(args.out), args.previous_runner, args.modified_runner,
                args.previous_source, args.modified_source, args.captures, args.references)


if __name__ == "__main__":
    main()
