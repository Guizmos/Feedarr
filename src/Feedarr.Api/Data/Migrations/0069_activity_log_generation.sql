CREATE TABLE activity_log_generation (generation TEXT NOT NULL);
INSERT INTO activity_log_generation (generation) VALUES (lower(hex(randomblob(16))));
