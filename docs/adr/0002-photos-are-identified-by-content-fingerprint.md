# Photos are identified by a content fingerprint

Two **Copies** are the same **Photo** when they have the same file size and the same hash of the first and last 64 KB of content; the file name plays no part, and the fingerprint is stored in the database. **Clean-up** still does a full byte-for-byte comparison before it removes any **Copy**.

## Considered Options

- **File name and size**: the obvious choice and the one first proposed. Measured on the photographer's library of 7,243 files it never gave a wrong match, but it missed 85 **Photos** whose **Duplicates** had been renamed (`065A0041.CR3` and `065A0041-2.CR3`). The name alone is unusable: 959 names were reused by different **Photos**.
- **Hash of the whole file**: exact, but means reading about 190 GB on a first scan instead of under 1 GB.

## Consequences

A fingerprint match is treated as proof for showing a **Photo** once and for carrying a decision across its **Copies**, but never as proof for removing a file. On a sample of 30 fingerprint matches, all 30 were byte-for-byte identical.
