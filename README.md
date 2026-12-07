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
dotnet run --project src/PhotoOrganizer.App -- --data-dir <temp folder> [--scan <folder of CR3 files>]
```

- The library database lives in `%LOCALAPPDATA%\PhotoOrganizer` unless `--data-dir <folder>` or the environment
  variable `PHOTOORGANIZER_DATA_DIR` says otherwise. **Agents and test launches must always point it at a
  temporary folder**, never at the real library.
- With an empty library the app asks for a folder to scan; `--scan <folder>` answers that question up front.
- Esc quits.

## Layout

| Project | What it holds |
| --- | --- |
| `src/PhotoOrganizer.Core` | Everything below the screens: CR3 reading, content fingerprints, the SQLite library, scanning, grouping. No screen code. |
| `src/PhotoOrganizer.App` | The WPF screens only. Thin: they call `PhotoLibrary`. |
| `tests/PhotoOrganizer.Tests` | xUnit tests at the seams the spec names. |

- **`PhotoLibrary`** (`Core/PhotoLibrary.cs`) is the main seam: `Open(dataDirectory)`, `Scan(folder)`,
  `RecheckSources()` (run once on start), `LastSourceCheck()`, `Totals()`, `ListSessions()`, `ListSources()`.
  Screens and tests call the same operations.
- **Pure logic** sits in `Core/Grouping` (Sessions now, Sequences later) and is tested directly.
- **CR3 reading** is `Core/Cr3/Cr3Reader`.
- **Schema changes** are numbered SQL files in `src/PhotoOrganizer.Core/Storage/Migrations`; see the README there.
- **Test helpers** in `tests/PhotoOrganizer.Tests/Support`: `TempLibrary` (temporary folder tree plus temporary
  database) and `SyntheticCr3` (writes small CR3 files with a given capture time, camera and orientation).
