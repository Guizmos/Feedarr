CREATE TABLE video_artwork_cooldown (
    identity_key TEXT NOT NULL,
    artwork_provider TEXT NOT NULL,
    lookup_key TEXT NOT NULL,
    outcome TEXT NOT NULL,
    retry_after_ts INTEGER NOT NULL,
    PRIMARY KEY (identity_key, artwork_provider, lookup_key)
);
CREATE INDEX idx_video_artwork_cooldown_expiry ON video_artwork_cooldown(retry_after_ts);
