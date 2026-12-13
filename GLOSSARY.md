# PhotoOrganizer

Helps a photographer cull raw photos before digital development: find every raw file, group the photos by occasion, and choose which ones are worth developing.

## Language

### Finding photos

**Source**:
A drive or folder the photographer lets the app scan for raw files. A memory card is a **Source** like any other.
_Avoid_: Import location, input folder

**Photo**:
A single capture made by the camera, however many files on disk hold it.
_Avoid_: Image, picture, shot, file

**Copy**:
One file on disk that holds a **Photo**. A **Photo** can have several **Copies**, or none once they have all been removed; the **Photo** and its state are still remembered.
_Avoid_: File, original

**Duplicate**:
A **Copy** of a **Photo** that already has another **Copy**, whatever the file is named. The photographer sees the **Photo** once.
_Avoid_: Similar photo, near-duplicate

**Sidecar**:
A file stored next to a **Copy** under the same name that holds edits made to it in a development program. A **Sidecar** always travels with its **Copy**.
_Avoid_: Edit file, settings file

**Developed folder**:
A folder the photographer marks as holding **Photos** that have already been developed. Its **Copies** are never reviewed and never removed by **Clean-up**.
_Avoid_: Processed folder, done folder, archive

### Grouping photos

**Session**:
A named group of **Photos** from one occasion, which becomes one subfolder of the **Output folder**. A trip is a **Session** that spans several days.
_Avoid_: Trip, shoot, album, event

**Sequence**:
A run of consecutive **Photos** from the same camera taken less than about half a second apart. Similar-looking **Photos** in a **Sequence** are not **Duplicates**.
_Avoid_: Burst, series, stack

### Choosing photos

**Developed**:
The state of a **Photo** that has a **Copy** in a **Developed folder**. A **Developed** **Photo** is not offered for review.
_Avoid_: Processed, done

**Undecided**:
The state of a **Photo** the photographer has not yet judged.

**Kept**:
The state of a **Photo** the photographer chose to develop. A **Sequence** may have any number of **Kept** **Photos**. Once **Finish** has copied a **Kept** **Photo** to the **Output folder**, its state no longer changes.
_Avoid_: Selected, picked, best

**Rejected**:
The state of a **Photo** the photographer chose not to develop. Rejecting marks the **Photo**; its **Copies** stay on disk until **Clean-up**. **Recycle** rejects it and sends at once those that **Clean-up** would remove.
_Avoid_: Deleted, removed

**Recycle**:
To reject a **Photo** during review and at once send to the Recycle Bin those of its **Copies** that **Clean-up** would remove.
_Avoid_: Delete, trash, discard

**Output folder**:
The folder that receives a **Copy** of every **Kept** **Photo**, in one subfolder per **Session**.
_Avoid_: Export folder, destination

**Finish**:
To copy a **Session**'s **Kept** **Photos** to the **Output folder**, after which **Clean-up** is offered for that **Session**. **Undecided** **Photos** stay in the **Session**, untouched, and **Finish** can be run again once more of them are judged.
_Avoid_: Export, complete

**Clean-up**:
The explicit step, separate from choosing, that removes from **Sources** every **Copy** of a **Rejected** **Photo** and every **Copy** of a **Kept** **Photo** that is safely in the **Output folder**. It never removes anything from a memory card, a **Developed folder** or the **Output folder**.
_Avoid_: Delete, purge
