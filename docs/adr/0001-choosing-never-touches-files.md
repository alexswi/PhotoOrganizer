# Choosing never touches files

**Status:** superseded by ADR 0003 (files leave the Sources only through the Recycle Bin), which added Recycle, the Del key in the review.

Photographers review bursts at speed and will press the wrong key, so keeping or rejecting a **Photo** only records a mark. **Kept** **Photos** are copied, not moved, to the **Output folder** when a **Session** is finished, and files are removed from **Sources** only by the separate, explicit **Clean-up** step, which sends them to the Recycle Bin after confirming a **Kept** **Photo**'s **Copy** in the **Output folder** is byte-for-byte identical.

## Considered Options

- **Delete key deletes the file immediately**: the simplest reading of the original brief, rejected because a mis-press at review speed would lose a raw file.
- **Move kept photos to the output folder**: saves disk space, rejected because a failed or interrupted move could leave the only copy of a photo damaged.

## Consequences

Disk space is only freed at **Clean-up**, so on a nearly full disk the photographer has to finish and clean up one **Session** at a time.
