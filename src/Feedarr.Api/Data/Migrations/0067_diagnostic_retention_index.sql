-- Bounded diagnostics-only index avoids scanning durable history during each purge.
CREATE INDEX IF NOT EXISTS idx_activity_diagnostic_retention ON activity_log(created_at_ts,id) WHERE event_type='diagnostic';
