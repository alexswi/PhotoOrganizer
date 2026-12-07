-- Issue #13: Finish copies a Session's Kept Photos into the Output folder. The files it copies are recorded as Copies
-- (no schema change needed); the Session remembers when a Finish last copied everything it planned. Null: never.
-- An interrupted Finish does not set it.

ALTER TABLE sessions ADD COLUMN finished_at TEXT NULL;                    -- ISO 8601, UTC
