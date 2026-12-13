# Files leave the Sources only through the Recycle Bin

Keeping or rejecting a **Photo** only records a mark, and **Kept** **Photos** are copied, not moved, to the **Output folder** when a **Session** is finished. Files leave the **Sources** in two ways only: **Clean-up**, the separate step that removes a **Session**'s files once **Finish** has run, and **Recycle**, the Del key in the review, which rejects one **Photo** and removes its files at once. Both send files to the Recycle Bin, never delete them for good, and follow the same rules: nothing on a memory card, in a **Developed folder**, in the **Output folder** or outside the **Sources** is touched; each file must still be the one scanned; a **Kept** **Photo**'s file goes only if it matches its **Copy** in the **Output folder** byte for byte; and the **Copies** of a **Rejected** **Photo** must all match each other byte for byte before any of them goes. The photographer wanted obvious failures gone while reviewing, without a prompt that slows the review down; the Recycle Bin is the way back from a wrong key press.

## Considered Options

- **Choosing never touches files** (ADR 0001, which this one supersedes): every file stayed until **Clean-up**. Dropped because the photographer wanted to get rid of obvious failures on the spot, not only after **Finish**.
- **Delete key deletes the file for good**: the simplest reading of the original brief, rejected because a mis-press at review speed would lose a raw file.
- **Ask before recycling**: safer, rejected by the photographer as too slow at review speed.
- **Move kept photos to the output folder**: saves disk space, rejected because a failed or interrupted move could leave the only copy of a photo damaged.

## Consequences

Undo in the review cannot bring back a recycled **Photo**: once any of its files has gone, its **Rejected** mark is locked for as long as that review is open (a split or a **Finish** opens a new one), and in every review after that while no **Copy** of it is left. To undo a wrong Del, restore the file from the Recycle Bin, scan its **Source** again, and decide the **Photo** again: it comes back with its **Copy**, still **Rejected**, and **Clean-up** would remove the file again if it stayed so. Files on a drive with no Recycle Bin (a network or removable drive) are never recycled. Disk space taken by **Kept** **Photos** is freed only at **Clean-up**.
