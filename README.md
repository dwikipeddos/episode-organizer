# Episode Organizer

A small, portable Windows desktop app that renames a selected folder to a series name, renames files containing `Episode <number>`, moves those files into a zero-padded `S<season>` folder (for example `S01` or `S02`), and deletes every other folder inside the selected folder.

No installer, plugin, or extra runtime is needed. The app is a single `.exe` built on the .NET Framework 4.x that ships with Windows 10 and Windows 11.

## Run

Double-click:

```
EpisodeOrganizer.exe
```

1. Select the folder that contains the episode files.
2. Enter the **Series name** and **Season** number.
3. Review the preview. Nothing is changed until you click **Apply Changes** and confirm.
4. Use **Undo Last Run** to reverse the most recent successful run.

### Example

Starting folder:

```
C:\Abang\
  Season 1\
    Episode 10.mkv
    Episode 2 - The Beginning.srt
  Extras\
    Episode 3 [1080p].mkv
    cover.jpg
```

With series name `Jhon Cena` and season `3`, applying produces:

```
C:\Jhon Cena\
  S03\
    Jhon Cena S03E10.mkv
    Jhon Cena S03E02 - The Beginning.srt
    Jhon Cena S03E03 [1080p].mkv
```

`Season 1` and `Extras` are deleted with everything left inside them, including `Extras\cover.jpg`. A file placed directly in `C:\Abang` (for example `C:\Abang\cover.jpg`) would instead stay in the renamed folder at `C:\Jhon Cena\cover.jpg`.

### Folder cleanup

At the end of a successful run, after the files have been moved and the selected folder has been renamed, **every folder inside the selected folder except the target `S<season>` folder is deleted together with all files and subfolders inside it**. This includes folders that were only emptied by the move, folders that were already empty, and folders that still contain other files.

- The target `S<season>` folder is kept whether it was created by this run or already existed. It uses the zero-padded name (`S01`, `S02`, ...). It is never scanned or cleaned, so everything already inside it stays untouched.
- Files directly in the selected folder are not folders and stay where they are.
- A folder whose tree contains a symbolic link, junction, or linked file is skipped completely: nothing in that folder is deleted. The preview shows a warning, and the activity log explains why the folder was skipped.
- Cleanup is best-effort. If Windows refuses to delete an item (for example, a file is open in another program), the app reports the problem in the activity log and leaves whatever could not be deleted in place.

Undo restores moved files, recreates folders that were empty, and restores the original folder name. Undo cannot restore files that were deleted together with a folder; the undo confirmation, result, and details panel list the affected folders.

## Naming rules

### Folder

- The folder selected in the app is renamed to the series name, in the same parent folder.
- If the folder already has exactly that name, only the episode files are organized.
- A change of capitalization only (for example `abang` to `Abang`) is supported.
- If a different file or folder with the series name already exists next to the selected folder, the plan is blocked.

### Season folder

- The season folder is named `S` plus the season number padded to at least two digits: `S01`, `S02`, ... `S09`, `S10`, ... `S99`, `S100`, and so on. Season `10` or higher is not padded beyond its natural digits.
- If an unpadded season folder from an older version exists (for example `S1`) and the padded folder (`S01`) does not, the existing folder is used and renamed to `S01` during apply. Its existing contents stay in place and new files are added alongside them.
- If both `S1` and `S01` exist, the plan is blocked so neither folder is guessed at or deleted; merge or rename one of them first.
- Undo renames a migrated season folder back to its original unpadded name.

### Episode files

- The pattern is matched against the file name without its extension: the word `Episode` (case-insensitive), optional spaces, dots, underscores, dashes, or `#`, then 1 to 4 digits.
- Matches must not be preceded by a letter or digit, so `Episode10.mkv`, `episode_7.mkv`, `Episode 0005.mkv`, and `Episode #12.mkv` all match.
- Everything before and including the episode number is replaced with `<Name> S<season>E<episode>`.
- The season number is zero-padded to at least two digits (`S01`, `S02`, `S10`, `S100`), matching the season folder name.
- The episode number is zero-padded to at least two digits (`E01`, `E10`, `E100`).
- The extension is preserved exactly.
- Any trailing title or tag is preserved with light spacing cleanup:
  - `Episode 2 - The Beginning.srt` becomes `Name S03E02 - The Beginning.srt`
  - `Show.Name.Episode.010.1080p.WEB-DL.mkv` becomes `Name S03E10.1080p.WEB-DL.mkv`
  - `Episode 4 [1080p].mkv` becomes `Name S03E04 [1080p].mkv`
  - `Episode 6(2).mkv` becomes `Name S03E06 (2).mkv`

### Skipped files

The preview lists files that do not qualify for renaming:

- Files that do not contain `Episode <number>`.
- Files with more than one `Episode <number>` match (ambiguous; rename manually first).
- Files where the number has more than 4 digits.
- Hidden or system files.
- Symbolic links (file or folder) and junctions. Linked folders are never followed.

What happens to a skipped file depends on where it is:

- **Directly in the selected folder:** it is left in place.
- **Inside the `S<season>` folder:** it is not scanned and is left in place.
- **Inside a folder that is kept because it contains a link:** it is left in place.
- **Inside any other folder:** the folder is deleted, so the skipped file is deleted with it. The preview warns about these files separately, and the confirmation dialog repeats the count.

The target `S<season>` folder itself is never scanned, so files already inside it are not renamed or moved. If the target season folder already exists, new files are merged into it and its existing contents are kept.

## Safety behavior

- **Preview first.** The app builds a plan showing the folder rename, every file rename/move, and every top-level folder that will be deleted with all of its contents before anything is touched.
- **No overwrites.** If a destination file/folder already exists, two source files would end up with the same new name, a file blocks the season folder name, or the renamed folder would collide, the plan is blocked before any change.
- **Revalidated at apply time.** The plan is rebuilt when you confirm, so changes made to the folder after the preview are caught before any operation starts.
- **Rollback on failure.** If an error occurs while files are being moved or while the folder is being renamed, completed moves and folder changes are reversed. If rollback cannot finish, the app lists exactly what needs manual attention.
- **Deletion happens last.** Folder deletion runs only after all moves and the folder rename have succeeded, so a failed rename or move never deletes anything. Once deletion starts, it is not rolled back; anything Windows will not delete is reported in the activity log.
- **Undo.** The most recent successful run can be undone. Undo restores original file names/locations, recreates folders that were empty, restores the original folder name (and an unpadded season folder name such as `S1` if it was migrated to `S01`), and removes an `S<season>` folder that the run created. Files deleted with a folder that contained files cannot be restored.
- **Undo preflight.** Undo refuses to start if an original file location is now occupied, a destination file is missing, the original folder location is occupied, or a file is blocking a removed empty folder that needs to be recreated. The undo record is kept so undo can be retried after the conflict is cleared.
- **Undo rollback.** If undo fails partway, the partial undo is rolled back and the organized state is preserved; the record stays available for retry.

The undo record for the last run is stored at:

```
%LOCALAPPDATA%\EpisodeOrganizer\last-run.xml
```

It is deleted after a successful undo. Only one run is remembered; applying a new run replaces the previous undo record.

### Protected locations

The app refuses to organize a drive root, a share root, or folders inside `Windows`, `Program Files`, `Program Files (x86)`, or `ProgramData`. It also refuses the user profile folder itself, the `Users` folder itself, the `Application Data` and `Local Application Data` folders themselves (their subfolders are allowed), and symbolic-link/junction folders selected as the root.

### Input limits

- Series name is trimmed. Names containing characters Windows does not allow, reserved device names (such as `CON` or `LPT1`), or a trailing dot/space are rejected.
- Season must be a whole number from `1` to `999`; it is written with at least two digits (`01`, `02`, ... `10`, ... `999`).
- Paths that would exceed classic Windows path limits (259 characters for a file, 248 for a folder) are rejected with a message to shorten the name or move the folder closer to the drive root.

## Build

From this folder:

```
build.cmd
```

The script uses the C# compiler bundled with .NET Framework 4.x (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, falling back to the 32-bit framework folder) and writes `EpisodeOrganizer.exe` next to the script. No Visual Studio, SDK, NuGet package, or network access is required.

## Tests

The console test harness covers the planning, path handling, journal, executor, rollback, and undo logic:

```
tests\runtests.cmd
```

It compiles `tests\TestRunner.exe` and runs checks in a disposable folder under `%TEMP%`; it does not touch real media folders or the real `%LOCALAPPDATA%` undo record.

## Project layout

```
EpisodeOrganizer\
  EpisodeOrganizer.exe     ready-to-run app
  build.cmd                builds the app with the built-in .NET Framework compiler
  app.manifest             execution level and DPI/compatibility settings
  README.md
  src\
    Program.cs             entry point and unexpected-error handling
    MainForm.cs            WinForms UI, preview, confirmation, apply/undo flows
    Models.cs              request, plan, journal, and result types
    PathUtil.cs            path normalization, validation, and directory moves
    Planner.cs             validation, folder scan, episode pattern matching
    JournalStore.cs        undo journal save/load/delete
    Executor.cs            apply, rollback, undo, and undo rollback
    AssemblyInfo.cs        assembly metadata
  tests\
    TestRunner.cs          console test suite
    runtests.cmd           builds and runs the test suite
```
