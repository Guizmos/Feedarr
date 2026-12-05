CREATE TABLE omdb_requests (
    sent_at_ms INTEGER NOT NULL,
    manual INTEGER NOT NULL CHECK (manual IN (0, 1))
);
CREATE INDEX idx_omdb_requests_window ON omdb_requests(sent_at_ms);

CREATE TABLE omdb_suspension (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    until_ms INTEGER NOT NULL
);
