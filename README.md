# PhotoOrganizer

A full-screen Windows app that finds Canon CR3 raw files, groups them into Sessions and lets one photographer
choose which Photos to develop. Terms are defined in `GLOSSARY.md`; decisions are in `docs/adr/`.

## How it works

![The app's flow from start to Clean-up: the first run chooses the Output folder and Sources, a scan reads and
fingerprints CR3 files, new Photos are proposed into Sessions by shooting day, the Session list leads into the review,
Finish copies Kept Photos to the Output folder, and Clean-up or Del sends files to the Recycle Bin.](docs/workflow.svg)

Dashed grey arrows are the ways back; the dashed red one is Del, which recycles one Photo straight from the review.
[`docs/workflow.html`](docs/workflow.html) (download and open it in a browser) adds content fingerprints, Sequences, the
Photo and Session states, the Finish and Clean-up safety rules, and every key.

## Build and test

Needs the .NET 11 SDK on Windows. From the repository root:

```
dotnet build
dotnet test
```

Tests that read the photographer's real CR3 files look in `D:\Photos\100EOSR5` (or the folder in
`PHOTOORGANIZER_REAL_CR3_DIR`), open them read-only, and are skipped when the files are not there.

## Run

```
dotnet run --project src/PhotoOrganizer.App -- --data-dir <temp folder> [--output <temp folder>] [--scan <folder of CR3 files>]
```

- The library database lives in `%LOCALAPPDATA%\PhotoOrganizer` unless `--data-dir <folder>` or the environment
  variable `PHOTOORGANIZER_DATA_DIR` says otherwise. **Agents and test launches must always point it at a
  temporary folder**, never at the real library.
- With no Output folder chosen the app opens on the first-run screen (Output folder, drives and folders to scan,
  Scan). `--output <folder>` chooses the Output folder up front; `--scan <folder>` adds a Source. With both, the app
  scans that folder on start and opens on the Session list, which is the quickest way to a list in a smoke test.
  Never press Scan on real drives in a test launch: tick or `--scan` a temporary folder.
- In the Session list Enter opens the review of the selected Session, F2 renames it in place (Enter saves, Esc
  cancels), M merges it with the Session below it, F10 opens its Finish summary, S scans the Sources again, W goes
  back to the drives and folders, and Esc quits (or cancels a running scan). On a wide monitor a detail pane beside
  the list follows the selection: totals, the subfolder the Session becomes, where its review stopped, and which
  folders hold its files (none on a monitor that isn't wide). In the review, F1/F2 (or Up/Down) step through the
  Photos, F3 marks the current Photo Kept and F4 Rejected (both move on to the next Photo; a held key decides once),
  F5 keeps the current Photo and rejects the rest of its Sequence (then goes to the next Sequence), Del recycles the
  current Photo (rejects it and at once sends to the real Recycle Bin the files Clean-up would remove, with no prompt
  unless Windows warns that a file is too large for the Recycle Bin; a note over the photo says what went and what
  stayed, until another key is pressed; keys pressed while Del is working are dropped; once a file has gone, F9 cannot
  undo it and F3, F4 and F5 do nothing on that Photo until the review is left or the Session is split, and in every
  later review while no Copy of it is left; a Del that sent nothing is undone as a reject; Del again on the Photo
  tries again to send what stayed), F9 undoes the
  last of these, a whole F5 as one step (press again to walk back; the history lasts until the review is left or the Session is split),
  F7/F8 (or Left/Right) jump between Sequences (a Kept Photo Finish has copied shows a "Copied" chip and is locked:
  F3, F4, F5, Del and F9 never change it), X splits the Session at the current Photo (the review carries
  on in the new Session), F10 opens the Finish summary of the Session, and Esc goes back to the list. On a wide monitor (at least twice as wide as tall, such as
  21:9) the loupe pane on the right shows part of the Photo at 100% (F6: 200%); click or drag on the whole Photo, or
  drag in the loupe, to move the spot it shows. On a monitor that isn't wide (16:9) there is no loupe pane: F6
  switches the Photo between whole and 100% (a click on the whole Photo goes to 100% there), drag to pan, and a
  navigator in the corner shows where the 100% view is. Both use the same spot.
- In the Finish summary Enter copies the Kept Photos exactly as shown (with nothing new to copy it only records that
  Finish was run). Before the copy, F2 names the Session in place, as in the list (Enter saves, Esc cancels), and the
  summary is worked out again for the subfolder with the new name. Once every Kept Photo is copied, Delete cleans up the Session as shown: its files go to the real
  Recycle Bin. Esc stops a running copy or Clean-up, and otherwise goes back to where F10 was pressed. A smoke test of
  Finish must use an Output folder and Sources in a temporary folder, and must never press Delete, here or in the
  review: the app always sends to the real Recycle Bin.
- The window opens on the monitor it was last on; the first time, on the widest one.

## Layout

| Project | What it holds |
| --- | --- |
| `src/PhotoOrganizer.Core` | Everything below the screens: CR3 reading, content fingerprints, the SQLite library, scanning, grouping. No screen code. |
| `src/PhotoOrganizer.App` | The WPF screens only. Thin: they call `PhotoLibrary`. |
| `tests/PhotoOrganizer.Tests` | xUnit tests at the seams the spec names. |

- **`PhotoLibrary`** (`Core/PhotoLibrary.cs`) is the main seam: `Open(dataDirectory, drives)`, `Scan(folder)`,
  `RecheckSources(progress, ct)` (run on start and by the Scan button), `LastSourceCheck()`, `Totals()`,
  `ListSessions()`, `ListSources()`, `AddSource`/`RemoveSource`, `OutputFolder`/`SetOutputFolder`,
  `IsSkipped`/`SetSkipped`, `OpenReview(sessionId)`, `SplitSession(sessionId, photoId)`, `PlanFinish`/`Finish`/`CleanUp`,
  `RenameSession(sessionId, name)`, `MergeWithSessionBelow(sessionId)`, `ListThumbnails(perSession)`, `DetailOf(sessionId)`, `LastMonitor`,
  `ListDevelopedFolders()`/`SetDevelopedFolder`, `WhereToLook(alsoShown)` (the first-run screen's drives and folders), `IsInDevelopedFolder(path)`, `IsDeveloped(photoId)`. Screens and
  tests call the same operations.
- **Developed** (`Core/Developed/DevelopedFolders.cs`) is worked out from the Copies when asked, never stored on the
  Photo. In SQL on the library's connection, `in_developed_folder(path)` and the temporary view
  `developed_photos(photo_id)` give the same answer; anything offered for review or counted for a Session adds
  `DevelopedFolders.NotDeveloped("p.id")` (`p.id NOT IN (SELECT photo_id FROM developed_photos)`).
- **`IDrives`** (`Core/Scanning/Drives.cs`) is the one stand-in for the PC's drives ("is this a memory card", "is its drive there and ready", drive
  list, free space); tests use `FakeDrives` through `TempLibrary.Drive("card", memoryCard: true)`.
- **Pure logic** sits in `Core/Grouping` (Sessions, Sequences, `SessionSplit`) and is tested directly.
- **The photographer's changes to Sessions** go through `Core/Sessions/SessionEdits` (split, rename,
  merge; `SessionName` says which names a folder can carry). Each calls `MarkTouched`: a touched Session has `proposed_day` cleared, so the proposal never puts new
  Photos into it again; new Photos of that day get a Session of their own.
- **The review** is `Core/Review`: `ReviewState` (the Session's Photos, Sequences, current Photo and decisions; every
  review key is one call on it; its `Loupe` holds the spot looked at closely and the zoom, the same for every Photo,
  and is told the monitor's `ReviewLayout` (`Core/Display/ReviewLayout.cs`), which decides what F6 does).
  Every decision goes through one private `Apply` path as a `DecisionAction` (the Photo it was made on plus each
  `DecisionChange` with old and new `Decision`), which `IReviewStore` saves, with the next position, before it is
  shown; plain moves save the position. Undo (F9) sends the last action back through the same path with the old
  values, so a rule that leaves some Photos alone holds for undo too: the copied lock (`ReviewState.IsCopied`, a Kept
  Photo with a Copy in the Output folder, from `PhotoLibrary.IsCopiedToOutputFolder`; `MarkCopied` tells an open
  review) is that filter, and a decision key on a copied Photo does nothing at all. Recycle (Del, `ReviewState.Recycle`)
  first has the library recycle the Photo (`PhotoLibrary.RecyclePhoto`, which `OpenReview` passes in; ADR 0003: one
  Rejected Photo through Clean-up's own `CleanUpPlanner.PlanPhoto` and `CleanUpRemover`, without waiting for Finish),
  which refuses a locked or Developed Photo before changing anything (`RecycleRefusedException`), saves the Rejected
  mark and reports what went even if something stops it part way (`RecycleResult.Failure`); then the review saves
  the mark through the same path. Once a file has gone, `IsRecycled` locks the Photo for that review (no decision key
  changes it, and the mark is no action to undo; when nothing went, it goes on the undo history as a reject), and
  `HasNoFileLeft` (a Rejected Photo with no Copy, from `OpenReview`) keeps it locked in later reviews.
  `Core/Display/RecycleNote` words the note over the photo. `OpenReview` hands it a store that writes `photos.state` and
  `sessions.review_photo_id` (a Photo id, so the review reopens where it was left), `ImagePlan` (which images to load
  ahead and which to drop) and `PhotoImages` (reads an embedded JPEG from whichever Copy can be read, or says why none
  can). The screen is `App/Review/ReviewScreen`, shown over the list by `MainWindow`; `App/Review/ReviewImages`
  decodes off the screen thread, and `App/Review/PixelView` draws part of a Photo at true 100% (one photo pixel per
  physical screen pixel) around the `Loupe`'s spot.
- **Finish** is `Core/Finish`: `PhotoLibrary.PlanFinish(sessionId)` works out a `FinishPlan` (the Session's counts and
  a `CopyPlan`: subfolder, each Kept Photo's file and Sidecars with the name it arrives under, those already in the
  Output folder, those that cannot be reached, free space) and writes nothing; `PhotoLibrary.Finish(plan, progress, ct)`
  carries out exactly that plan. Files are written under a temporary name and then given their name without
  overwriting, and recorded as Copies in the Output folder (`IsCopiedToOutputFolder(photoId)`); a Finish that copied
  everything it planned sets `FinishedAt(sessionId)`. Beside `Copy`, the plan's `CleanUp` part (`CleanUpPlan`) lists
  per judged Photo the files Clean-up removes (`FileToRemove`, with Sidecars) and what each is compared with, the Copies
  left alone and why (`LeftAloneReason`: Output folder, Developed folder, memory card, Developed Photo, outside the
  Sources), those out of reach, and `WaitsForCopy` (Finish not run, or a Kept Photo not yet copied).
  `CanBeAnswered` and `HasFilesToRemove` are its two questions. `PhotoLibrary.CleanUp(plan, progress, ct)` carries it
  out: each file is compared byte for byte first (ADR 0002), sent to the `IRecycleBin` with its Sidecars, and its
  `copies` row deleted at once. The screen is `App/Finish/FinishScreen`; after a copy it works the plan out again.
- **Session state** (the list's "Not started / In review / Finished · clean-up waiting / Finished and cleaned up") is
  `PhotoLibrary.SessionStates()` (`Core/Sessions/SessionState.cs`, the spec's table in order). It reads the library
  only, so the list asks it on every refresh: "copied" is a Copy row in the Output folder (as the copied lock), and
  "Clean-up still has files to remove" is `CleanUpPlanner.HasFilesToRemove`, the plan's own protection rule (a Copy
  that is not left alone is to remove or out of reach, and both count).
- **`IRecycleBin`** (`Core/Finish/RecycleBin.cs`) is the one way a file is removed. The real one, `WindowsRecycleBin`,
  lives in the app, which passes it to `PhotoLibrary.Open(dir, drives, recycleBin)`; without one, `CleanUp` and
  `RecyclePhoto` throw.
  Tests use `RecordingRecycleBin` through `TempLibrary.RecycleBin`, which records each file and moves it aside inside
  the test's temporary tree.
- **CR3 reading** is `Core/Cr3/Cr3Reader`.
- **Schema changes** are numbered SQL files in `src/PhotoOrganizer.Core/Storage/Migrations`; see the README there.
- **Test helpers** in `tests/PhotoOrganizer.Tests/Support`: `TempLibrary` (temporary folder tree plus temporary
  database, a `FakeDrives` and a `RecordingRecycleBin`) and `SyntheticCr3` (writes small CR3 files with a given
  capture time, camera and orientation).
