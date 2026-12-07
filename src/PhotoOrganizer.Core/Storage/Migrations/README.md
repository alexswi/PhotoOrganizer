# Schema migrations

The library database is built from the numbered SQL files in this folder. Each file is one step; it is
applied once, in its own transaction, and recorded by its id in the `schema_migrations` table.

## Adding a step

1. Add a new file here named `<issue>_<step>_<words>.sql`, e.g. `0004_01_developed_folders.sql`:
   - `<issue>`: the GitHub issue number the change belongs to, four digits.
   - `<step>`: `01`, `02`, ... within that issue.
   - `<words>`: lower case, digits and underscores.
2. Write plain SQLite DDL/DML. Never edit a step that is already merged; add another one.

Nothing else to register: every `*.sql` file here is embedded and picked up by `Migrator`.
Steps run in id order (issue, then step). Because ids carry the issue number, tickets built in
parallel never collide, and a database that already has later steps still gets an earlier one it lacks.
Two files with the same issue and step stop the app at start.
