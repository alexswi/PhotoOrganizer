-- Issue #6: the window opens on the monitor it was last on. One row at most.

CREATE TABLE window_placement (
    id        INTEGER PRIMARY KEY CHECK (id = 1),
    monitor   TEXT NOT NULL                        -- Windows device name of the monitor, such as \\.\DISPLAY1
);
