# Look-and-feel prototype

Throwaway. Five screens of PhotoOrganizer drawn as HTML, to settle what the app looks like before it is built. Nothing here is a starting point for the app, which is WPF.

- **Question:** what should the screens look like?
- **Verdict:** the look was accepted. It is written down in the spec (issue #1, "Look" and the screen decisions). One thing that was drawn was dropped and removed: a hint that a Session's date looks like a reset camera clock.

## What is here

| File | Screen | Drawn at |
| --- | --- | --- |
| `project/Main.dc.html` | Review on a 21:9 monitor: strip, whole photo, loupe | 3440×1440 |
| `project/ReviewNarrow.dc.html` | Review on a 16:9 monitor: strip and whole photo, F6 for 100% | 2560×1440 |
| `project/Sessions.dc.html` | Session list with the detail pane | 3440×1440 |
| `project/Finish.dc.html` | Finish summary | 2560×1440 |
| `project/FirstRun.dc.html` | First run, with the scan progress | 2560×1440 |
| `project/canvas.json` | Where each screen sits on the design canvas | |
| `photos/` | One real burst of eight frames: `fitN.jpg` (whole photo), `thumbN.jpg` (strip), `cropN.jpg` (the loupe area, 2400×1400 photo pixels) | |

## How to read it

The screens were made for a Claude Design canvas and only run there. Outside it, read each `.dc.html` as source:

- The markup between `<x-dc>` and `</x-dc>` is the screen. Every size, colour and piece of wording is in the inline styles and the text.
- `{{ name }}` is a value filled in by the script at the bottom of the file; `<sc-for>` repeats its content and `<sc-if>` shows it conditionally.
- The script's `renderVals()` holds the sample data and the little logic there is: marks, zoom, the scan progress toggle.
- Image addresses of the form `/_blob/<id>` point at the canvas's copies of the files in `photos/`, in order: thumbs 1 to 8, fits 1 to 8, crops 1 to 8.

## Limits

- It answers to clicks only. Every key in the legends is a button.
- All counts, names and paths are sample data.
- It was checked in a browser by clicking. It was not tried at full size on either monitor.
