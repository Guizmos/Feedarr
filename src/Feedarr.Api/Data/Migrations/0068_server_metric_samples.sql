-- Operational telemetry only; no release/entity retention or provenance changes.
CREATE TABLE IF NOT EXISTS server_metric_samples (
    Kind TEXT NOT NULL CHECK (Kind IN ('process', 'storage')),
    Bucket INTEGER NOT NULL,
    SampledAt INTEGER NOT NULL,
    CpuPercent REAL NULL,
    MemoryBytes INTEGER NULL,
    DatabaseBytes INTEGER NULL,
    WalBytes INTEGER NULL,
    ReusableBytes INTEGER NULL,
    FreePages INTEGER NULL,
    DiskFreeBytes INTEGER NULL,
    PostersBytes INTEGER NULL,
    PostersMeasuredAt INTEGER NULL,
    PRIMARY KEY (Kind, Bucket)
);
CREATE INDEX IF NOT EXISTS ix_server_metric_samples_time ON server_metric_samples(SampledAt);
