-- Issue #4: the first run. The Output folder and the scan's skip rules are remembered as settings;
-- a Source remembers whether it is a memory card; a Photo first met in the Output folder is not offered for review.

CREATE TABLE IF NOT EXISTS settings (
    key     TEXT PRIMARY KEY,
    value   TEXT NOT NULL
);

ALTER TABLE sources ADD COLUMN memory_card INTEGER NOT NULL DEFAULT 0;      -- 1 when the Source is on a removable drive

ALTER TABLE photos ADD COLUMN first_met_in_output INTEGER NOT NULL DEFAULT 0; -- 1: the scan that first met it found it in
                                                                            -- the Output folder; never proposed for a Session
