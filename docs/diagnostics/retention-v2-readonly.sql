-- A2: read-only SQL generator, including future conventional dependencies.
-- 1. Open a coherent snapshot with sqlite3 -readonly, run this file.
-- 2. Execute the two generated SELECT statements in the same read-only connection.
-- Counts are disjoint by the full tuple. No cache eligibility or TTL is inferred.
-- A poster-file declaration is a dependency, not proof of physical file existence.
-- Automatic cache proof is limited to typed TMDB corroborated by a verified,
-- explicitly automatic entity. Other formats stay unknown. No cache row is deleted.
-- last_seen_ts is intentionally absent from all decisions.
PRAGMA query_only=ON;
BEGIN;

WITH tables AS (
 SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'
), unknown_columns AS (
 SELECT name FROM pragma_table_info('media_entities') WHERE name NOT IN ('id','unified_category','title_clean','year','poster_file','poster_updated_at_ts','created_at_ts','updated_at_ts','tmdb_id','tmdb_media_type','tvdb_id','imdb_id','ext_snapshot_version','ext_provider','ext_provider_id','ext_title','ext_overview','ext_tagline','ext_genres','ext_release_date','ext_runtime_minutes','ext_rating','ext_votes','ext_updated_at_ts','ext_directors','ext_writers','ext_cast','request_tmdb_id','request_tmdb_status','request_tmdb_updated_at_ts','poster_key','poster_store_dir','retention_origin','orphaned_at_ts','manual_match_provider','manual_match_type','manual_match_id','match_revision')
), unknown_predicates AS (
 SELECT '(me."'||replace(name,'"','""')||'" IS NOT NULL AND me."'||replace(name,'"','""')||'" IS NOT '''')' AS predicate
 FROM unknown_columns
), dependency_columns AS (
 SELECT t.name AS tab,c.name AS col FROM tables t JOIN pragma_table_info(t.name) c
 WHERE t.name NOT IN ('releases','media_entity_arr_status','media_entities')
 AND c.name IN ('entity_id','media_entity_id')
 UNION
 SELECT t.name,f."from" FROM tables t JOIN pragma_foreign_key_list(t.name) f
 WHERE t.name NOT IN ('releases','media_entity_arr_status','media_entities')
 AND lower(f."table")='media_entities'
), dependencies AS (
 SELECT 'EXISTS(SELECT 1 FROM "'||replace(tab,'"','""')||'" dep WHERE dep."'||replace(col,'"','""')||'"=me.id)' AS predicate
 FROM dependency_columns
)
SELECT 'entity_counts' AS diagnostic,
 replace(replace('WITH classified AS (
  SELECT me.id AS Id, me.poster_file AS PosterFile,
    CASE
      WHEN EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=me.id) THEN ''release''
      WHEN me.retention_origin=''manual'' THEN ''manual_correction''
      WHEN me.retention_origin <> ''automatic'' THEN ''unknown_provenance''
      WHEN me.manual_match_provider IS NOT NULL OR me.manual_match_type IS NOT NULL
        OR me.manual_match_id IS NOT NULL THEN ''manual_match''
      WHEN EXISTS(SELECT 1 FROM local_identity_reuse lir WHERE lir.donor_entity_id=me.id)
        THEN ''p4_provenance''
      WHEN EXISTS(SELECT 1 FROM media_entity_arr_status a WHERE a.entity_id=me.id) THEN ''arr_association''
      WHEN {extra} THEN ''other_dependency''
      WHEN me.request_tmdb_id IS NOT NULL OR COALESCE(me.request_tmdb_status,'''')<>''''
        OR me.request_tmdb_updated_at_ts IS NOT NULL THEN ''request_identity''
      WHEN lower(COALESCE(me.poster_file,'''')) LIKE ''%-manual%''
        OR EXISTS(SELECT 1 FROM poster_matches pm WHERE lower(COALESCE(pm.match_source,'''')) LIKE ''%manual%''
          AND ((pm.poster_file COLLATE NOCASE=me.poster_file)
            OR (pm.normalized_title=me.title_clean AND pm.year IS me.year))) THEN ''manual_metadata''
      WHEN {unknown} THEN ''unknown_data''
      WHEN me.orphaned_at_ts IS NULL OR me.orphaned_at_ts<=0 OR me.created_at_ts<=0 OR me.updated_at_ts<=0
        OR max(me.orphaned_at_ts,me.created_at_ts,me.updated_at_ts,
          COALESCE(me.poster_updated_at_ts,0),COALESCE(me.ext_updated_at_ts,0))>(unixepoch()-30*86400) THEN ''grace_period''
      ELSE ''eligible''
    END AS Reason
  FROM media_entities me
)
SELECT Reason,COUNT(*) AS Count FROM classified GROUP BY Reason ORDER BY Reason;',
 '{unknown}',COALESCE((SELECT group_concat(predicate,' OR ') FROM unknown_predicates),'0')),
 '{extra}',COALESCE((SELECT group_concat(predicate,' OR ') FROM dependencies),'0')) AS sql;

WITH owners AS (
 SELECT t.name FROM sqlite_master t JOIN pragma_table_info(t.name) c
 WHERE t.type='table' AND t.name NOT LIKE 'sqlite_%' AND t.name<>'poster_matches' AND c.name='poster_file'
), predicates AS (
 SELECT 'EXISTS(SELECT 1 FROM "'||replace(name,'"','""')||'" owner WHERE COALESCE(pm.poster_file,'''')<>'''' AND owner.poster_file COLLATE NOCASE=pm.poster_file)' AS predicate
 FROM owners
)
SELECT 'cache_cohorts' AS diagnostic,
 replace('WITH parsed AS (
  SELECT pm.*, CASE WHEN json_valid(ids_json) THEN ids_json ELSE ''{}'' END AS safe_ids
  FROM poster_matches pm
), evidence AS (
  SELECT pm.*,
    EXISTS(SELECT 1 FROM media_entities me WHERE
      (json_type(pm.safe_ids,''$.TmdbId'')=''integer''
        AND json_extract(pm.safe_ids,''$.TmdbId'')>0 AND me.tmdb_id=json_extract(pm.safe_ids,''$.TmdbId'')
        AND me.tmdb_media_type IN (''movie'',''tv'') AND me.tmdb_media_type=json_extract(pm.safe_ids,''$.TmdbMediaType''))
      OR (json_type(pm.safe_ids,''$.TvmazeId'')=''integer''
        AND json_extract(pm.safe_ids,''$.TvmazeId'')>0 AND me.ext_provider=''tvmaze''
        AND me.ext_provider_id=CAST(json_extract(pm.safe_ids,''$.TvmazeId'') AS TEXT))
      OR (json_type(pm.safe_ids,''$.IgdbId'')=''integer''
        AND json_extract(pm.safe_ids,''$.IgdbId'')>0 AND me.ext_provider=''igdb''
        AND me.ext_provider_id=CAST(json_extract(pm.safe_ids,''$.IgdbId'') AS TEXT))
    ) AS IdentityEvidence
  FROM parsed pm
), classified_cache AS (
  SELECT pm.fingerprint,
    CASE
      WHEN lower(COALESCE(pm.match_source,'''')) LIKE ''%manual%''
        OR lower(COALESCE(pm.poster_file,'''')) LIKE ''%-manual%'' THEN ''manual''
      WHEN lower(pm.match_source)=''tmdb'' AND pm.IdentityEvidence
        AND EXISTS(SELECT 1 FROM media_entities me
          WHERE me.retention_origin=''automatic'' AND me.ext_snapshot_version=1
            AND me.manual_match_provider IS NULL AND me.manual_match_type IS NULL AND me.manual_match_id IS NULL
            AND lower(COALESCE(me.poster_file,'''')) NOT LIKE ''%-manual%''
            AND me.ext_provider=''tmdb''
            AND me.tmdb_id=json_extract(pm.safe_ids,''$.TmdbId'')
            AND me.ext_provider_id=CAST(me.tmdb_id AS TEXT)
            AND me.tmdb_media_type IN (''movie'',''tv'')
            AND me.tmdb_media_type=json_extract(pm.safe_ids,''$.TmdbMediaType''))
        THEN ''automatic_demonstrated''
      ELSE ''unknown''
    END AS Provenance,
    CASE WHEN COALESCE(pm.poster_file,'''')<>'''' THEN 1 ELSE 0 END AS PosterFileDeclared,
    CASE WHEN {physical} THEN 1 ELSE 0 END AS PersistentPosterOwner,
    pm.IdentityEvidence AS EntityIdentityEvidence
  FROM evidence pm
)
SELECT Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence,COUNT(*) AS Count
FROM classified_cache
GROUP BY Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence
ORDER BY Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence;','{physical}',COALESCE((SELECT group_concat(predicate,' OR ') FROM predicates),'0')) AS sql;

ROLLBACK;
