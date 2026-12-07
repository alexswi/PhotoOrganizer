# Review screen: PROTOTYPE

Throwaway code. It is not the app and none of it should be promoted as it stands.

**Question it answers:** do the layout, the keys and the 100% zoom feel right for choosing the best photo in a sequence?

**Verdict (2026-12-07):** layout C (whole photo plus a permanent 100% loupe) was chosen for the review screen, with a new sequence after a gap of more than half a second and the keys listed below. Layouts A and B were not chosen. Not tried in the prototype checks: mouse click and drag, holding a key down, the 4K monitor, and true 1:1 pixels on a scaled display.

Three layouts of the review screen over real CR3 files, switched with F11 / F12:

- **A · Filmstrip**: the layout agreed in the design session. The photo fills the screen, the frames of the current sequence run along the bottom.
- **B · Contact sheet**: every frame of the sequence on screen at once.
- **C · Loupe**: the whole photo and a permanent 100% view side by side, using the spare width of a wide monitor.

## Run

```
dotnet run --project prototypes/review-screen
dotnet run --project prototypes/review-screen -- "D:\Photos\102EOSR5" --gap 1
```

The folder defaults to `D:\Photos\100EOSR5`. Files are opened read-only. Decisions live in memory and are gone when the window closes; there is no database.

## Keys

F1 or Up previous · F2 or Down next · F3 keep · F4 reject · F5 keep this, reject the rest of the sequence · F6 zoom · F7 or Left previous sequence · F8 or Right next sequence · F9 undo · Tab hide the top bar · F11 / F12 switch layout · Esc quit

Undo is on F9, because F8 became "next sequence". It opens on layout C, the one chosen.

## Prototype shortcuts

- Order and sequences come from the capture time the camera wrote in each file. A new sequence starts after a gap of more than half a second; try another value with `--gap 1`. "Same camera" is not checked.
- The "session" is simply the folder.
- The top bar (state readout, key list, layout switcher) exists only so the state is visible after every action.

`--check <folder>` and `--shot <folder>` run without a person at the keyboard and write a log or pictures of each layout; they were used to check the prototype.
