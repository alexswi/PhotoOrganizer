-- Issue #5: the folders the photographer marks as Developed folders. A Photo with a Copy inside one is Developed;
-- that is worked out from the Copies when asked (see DevelopedFolders.cs), never stored on the Photo, so marking or
-- unmarking a folder changes the list at once, whichever Copy a scan met first.

CREATE TABLE developed_folders (
    path    TEXT PRIMARY KEY COLLATE NOCASE      -- full path of the folder, as Folders.Normalize writes it
);
