# PhotoOrganizer

A full-screen Windows app that finds Canon CR3 raw files, groups them into Sessions and lets one photographer
choose which Photos to develop. Terms are defined in `GLOSSARY.md`; decisions are in `docs/adr/`.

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
- Session list: S scans the Sources again, W goes back to the drives and folders. Esc quits, or cancels a running scan.

## Layout

| Project | What it holds |
| --- | --- |
| `src/PhotoOrganizer.Core` | Everything below the screens: CR3 reading, content fingerprints, the SQLite library, scanning, grouping. No screen code. |
| `src/PhotoOrganizer.App` | The WPF screens only. Thin: they call `PhotoLibrary`. |
| `tests/PhotoOrganizer.Tests` | xUnit tests at the seams the spec names. |

- **`PhotoLibrary`** (`Core/PhotoLibrary.cs`) is the main seam: `Open(dataDirectory, drives)`, `Scan(folder)`,
  `RecheckSources(progress, ct)` (run on start and by the Scan button), `LastSourceCheck()`, `Totals()`,
  `ListSessions()`, `ListSources()`, `AddSource`/`RemoveSource`, `OutputFolder`/`SetOutputFolder`,
  `IsSkipped`/`SetSkipped`. Screens and tests call the same operations.
- **`IDrives`** (`Core/Scanning/Drives.cs`) is the one stand-in for the PC's drives ("is this a memory card", drive
  list, free space); tests use `FakeDrives` through `TempLibrary.Drive("card", memoryCard: true)`.
- **Pure logic** sits in `Core/Grouping` (Sessions now, Sequences later) and is tested directly.
- **CR3 reading** is `Core/Cr3/Cr3Reader`.
- **Schema changes** are numbered SQL files in `src/PhotoOrganizer.Core/Storage/Migrations`; see the README there.
- **Test helpers** in `tests/PhotoOrganizer.Tests/Support`: `TempLibrary` (temporary folder tree plus temporary
  database) and `SyntheticCr3` (writes small CR3 files with a given capture time, camera and orientation).
