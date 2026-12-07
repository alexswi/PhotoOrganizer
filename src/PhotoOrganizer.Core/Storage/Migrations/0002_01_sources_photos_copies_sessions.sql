-- Issue #2: the first schema. Sources, Photos (identified by content fingerprint, ADR 0002),
-- Copies (one file on disk holding a Photo) and Sessions (one per shooting day to start with).

CREATE TABLE sources (
    id          INTEGER PRIMARY KEY,
    path        TEXT NOT NULL UNIQUE COLLATE NOCASE,   -- full path of the folder or drive
    added_at    TEXT NOT NULL                          -- ISO 8601, UTC
);

CREATE TABLE sessions (
    id            INTEGER PRIMARY KEY,
    name          TEXT NULL,                           -- null until the photographer names it
    proposed_day  TEXT NULL UNIQUE                     -- yyyy-MM-dd for a Session proposed for one shooting day;
                                                       -- new Photos of that day join it
);

CREATE TABLE photos (
    id              INTEGER PRIMARY KEY,
    file_size       INTEGER NOT NULL,
    fingerprint     TEXT NOT NULL,                     -- SHA-256 (hex) of the first and last 64 KB, ADR 0002
    capture_time    TEXT NOT NULL,                     -- camera wall-clock time, yyyy-MM-ddTHH:mm:ss.fffffff, never converted
    camera_model    TEXT NOT NULL,
    camera_serial   TEXT NULL,
    orientation     INTEGER NOT NULL,                  -- Exif orientation 1..8
    state           INTEGER NOT NULL DEFAULT 0,        -- 0 Undecided, 1 Kept, 2 Rejected; belongs to the Photo, not a Copy
    session_id      INTEGER NULL REFERENCES sessions(id),
    UNIQUE (file_size, fingerprint)
);

CREATE INDEX photos_session ON photos(session_id);
CREATE INDEX photos_capture_time ON photos(capture_time);

CREATE TABLE copies (
    id              INTEGER PRIMARY KEY,
    photo_id        INTEGER NOT NULL REFERENCES photos(id),
    path            TEXT NOT NULL UNIQUE COLLATE NOCASE,
    file_size       INTEGER NOT NULL,
    modified_utc    TEXT NOT NULL,                     -- only to skip re-reading an unchanged file; never a capture time
    thumb_offset    INTEGER NOT NULL, thumb_length    INTEGER NOT NULL, thumb_width    INTEGER NOT NULL, thumb_height    INTEGER NOT NULL,
    preview_offset  INTEGER NOT NULL, preview_length  INTEGER NOT NULL, preview_width  INTEGER NOT NULL, preview_height  INTEGER NOT NULL,
    full_offset     INTEGER NOT NULL, full_length     INTEGER NOT NULL, full_width     INTEGER NOT NULL, full_height     INTEGER NOT NULL
);

CREATE INDEX copies_photo ON copies(photo_id);
