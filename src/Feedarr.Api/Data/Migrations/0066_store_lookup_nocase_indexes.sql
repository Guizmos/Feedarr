-- A5: measured on 10k releases + 10k entities: the GC's COLLATE NOCASE
-- IN/UNION lookup changes from two full table scans to covering index searches.
-- No rows, ownership rules or matching decisions are changed.
CREATE INDEX IF NOT EXISTS idx_releases_store_nocase
ON releases(poster_store_dir COLLATE NOCASE);
CREATE INDEX IF NOT EXISTS idx_media_entities_store_nocase
ON media_entities(poster_store_dir COLLATE NOCASE);
