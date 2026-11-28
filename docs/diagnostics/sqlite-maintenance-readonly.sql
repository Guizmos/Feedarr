-- A5 / NAS: open with sqlite3 -readonly, preferably on a coherent read-only snapshot.
-- Session settings and SELECT/EXPLAIN only. No checkpoint, VACUUM or migration.
PRAGMA query_only=ON;
BEGIN;
SELECT sqlite_version() AS sqlite_version;
PRAGMA journal_mode;
PRAGMA page_count;
PRAGMA page_size;
PRAGMA freelist_count;
SELECT (SELECT freelist_count FROM pragma_freelist_count) *
       (SELECT page_size FROM pragma_page_size) AS estimated_reusable_bytes;
SELECT id FROM schema_migrations WHERE id>='0056' ORDER BY id;
SELECT name,sql FROM sqlite_master WHERE type='index' AND
  (name LIKE '%store%' OR name LIKE '%orphan_retention%' OR name LIKE 'idx_activity%') ORDER BY name;

-- Actual store collector lookup shape, including NOCASE. EXPLAIN does not scan rows.
EXPLAIN QUERY PLAN
SELECT poster_store_dir FROM releases
WHERE poster_store_dir COLLATE NOCASE IN ('tmdb-movie-1','TMDB-TV-9999')
UNION
SELECT poster_store_dir FROM media_entities
WHERE poster_store_dir COLLATE NOCASE IN ('tmdb-movie-1','TMDB-TV-9999');
EXPLAIN QUERY PLAN SELECT * FROM media_entities WHERE id>100 ORDER BY id LIMIT 100;
EXPLAIN QUERY PLAN SELECT * FROM activity_log WHERE id>100 ORDER BY id LIMIT 500;

-- Aggregate evidence, not a purge eligibility query: business/unknown-data guards
-- are enforced dynamically by the runtime classifier. Old unmarked logs stay protected.
SELECT event_type,COUNT(*) AS rows,MIN(created_at_ts) AS oldest_ts,MAX(created_at_ts) AS newest_ts
FROM activity_log GROUP BY event_type;
SELECT CASE WHEN event_type='sync' AND
  json_extract(CASE WHEN json_valid(data_json) THEN data_json ELSE json_object() END,'$.retentionClass')='technical-sync-v1'
  THEN 'marked_technical_sync' ELSE 'historical_or_other' END AS cohort,
  COUNT(*) AS rows
FROM activity_log GROUP BY cohort;
SELECT key,json_valid(value_json) AS valid_json
FROM app_settings WHERE key IN ('maintenance','history_maintenance_cursor','history_maintenance_report');
SELECT json_extract(value_json,'$.automaticHistoryPurgeEnabled') AS automatic_purge_enabled,
       json_extract(value_json,'$.automaticDerivedStoreEvictionEnabled') AS derived_eviction_enabled,
       COALESCE(json_extract(value_json,'$.technicalLogRetentionDays'),90) AS technical_log_days
FROM app_settings WHERE key='maintenance' AND json_valid(value_json);
-- Operational JSON uses PascalCase internally; do not print filenames or payloads.
SELECT json_extract(value_json,'$.StartedAt') AS last_started,
       json_extract(value_json,'$.NextRunAt') AS next_run,
       json_extract(value_json,'$.DryRun') AS simulation,
       json_extract(value_json,'$.DurationMs') AS duration_ms,
       json_extract(value_json,'$.LogsExamined') AS logs_examined,
       json_extract(value_json,'$.LogsDeleted') AS logs_deleted,
       json_extract(value_json,'$.DirectoryNamesEnumerated') AS directory_names,
       json_extract(value_json,'$.DirectoryEnumerationMs') AS enumeration_ms,
       json_extract(value_json,'$.Cleanup.Errors') AS errors,
       json_extract(value_json,'$.DeferredReason') AS deferred
FROM app_settings WHERE key='history_maintenance_report' AND json_valid(value_json);
ROLLBACK;
