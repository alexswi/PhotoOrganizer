-- Issue #3: what each re-check of the known Sources found, so the Session list header can say
-- when the Sources were last checked and what that check found. The newest row is the last check.

CREATE TABLE source_checks (
    id               INTEGER PRIMARY KEY,
    checked_at       TEXT NOT NULL,                    -- ISO 8601, UTC
    new_files        INTEGER NOT NULL,                 -- new Copies
    new_photos       INTEGER NOT NULL,                 -- of those, Photos whose content was new
    files_gone       INTEGER NOT NULL,                 -- Copies no longer found; their Photos stay
    unreadable_files INTEGER NOT NULL
);

-- The Sources a check could not find (a card not in the reader). Their Copies were kept.
CREATE TABLE source_check_not_connected (
    check_id   INTEGER NOT NULL REFERENCES source_checks(id) ON DELETE CASCADE,
    source_id  INTEGER NOT NULL REFERENCES sources(id) ON DELETE CASCADE,  -- a removed Source drops out of old checks
    PRIMARY KEY (check_id, source_id)
);
