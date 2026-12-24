using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using EpisodeOrganizer;

internal static class TestRunner
{
    private static int _passed;
    private static int _failed;
    private static string _baseTemp;

    private static int Main()
    {
        _baseTemp = Path.Combine(Path.GetTempPath(), "EpisodeOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_baseTemp);
        try
        {
            Run("Basic organize, validation result, and undo", BasicOrganizeAndUndo);
            Run("All folders except the season folder are deleted, and undo restores what it can", AllEmptyFoldersRemovedExceptSeason);
            Run("Failed folder rename rolls back moved files and leaves all folders intact", ApplyRollbackRestoresEmptyFolders);
            Run("Existing season folder is excluded, merged, preserved with its contents, and kept on undo", ExistingSeasonFolderMergeAndUndo);
            Run("Season folder names are zero-padded and legacy unpadded folders are migrated", SeasonPaddingAndLegacyMigration);
            Run("Name parsing rules and skipped files", ParsingRulesAndSkipped);
            Run("Collisions, blocked destinations, and live revalidation", CollisionsAndBlockedDestinations);
            Run("Input validation and protected locations", InputValidation);
            Run("Case-only folder rename and already-correct folder name", CaseOnlyAndSameName);
            Run("Junctions and hidden files are skipped", ReparseAndHiddenFiles);
            Run("Folder trees containing links are not deleted at all", LinkedFolderTreeIsSkipped);
            Run("Undo refuses conflicts and keeps the journal usable", UndoConflictHandling);
            Run("Failed apply rolls back moved files", ApplyRollbackOnLockedFile);
            Run("Failed undo rolls back restored files and folder rename", UndoRollbackOnLockedFile);
            Run("Corrupt or missing journal", CorruptJournal);
        }
        finally
        {
            SafeDelete(_baseTemp);
        }

        Console.WriteLine();
        Console.WriteLine("Passed checks: " + _passed);
        Console.WriteLine("Failed checks: " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        int before = _failed;
        Console.WriteLine("TEST: " + name);
        try
        {
            test();
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("  EXCEPTION: " + ex);
        }
        Console.WriteLine(_failed == before ? "  ok" : "  FAILED");
    }

    // ------------------------------------------------------------------
    // Tests
    // ------------------------------------------------------------------

    private static void BasicOrganizeAndUndo()
    {
        string caseRoot = NewCaseRoot("basic");
        try
        {
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, @"Season 1\Episode 10.mkv", "ten");
            WriteFile(source, @"Season 1\Episode 2 - The Beginning.srt", "two");
            WriteFile(source, @"Season 2\Show.Name.Episode.010.1080p.WEB-DL.mkv", "ten-hd");
            WriteFile(source, "Episode 3.mp4", "three");
            WriteFile(source, "cover.jpg", "cover");
            WriteFile(source, @"Extras\Episode 4 [1080p].mkv", "four");
            WriteFile(source, @"A\B\Episode 5.mkv", "five");
            WriteFile(source, @"Misc\Episode 6(2).mkv", "six-extra");
            WriteFile(source, @"Misc\Episode #12.mkv", "twelve");
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 3));
            Check(plan.IsValid, "plan should be valid", plan);
            Check(plan.FolderRenameNeeded, "folder rename should be needed");
            AreEqual(source, plan.SourceRoot, "SourceRoot");
            AreEqual(Path.Combine(caseRoot, "Jhon Cena"), plan.FinalRoot, "FinalRoot");
            AreEqual(Path.Combine(plan.FinalRoot, "S03"), plan.FinalSeasonPath, "FinalSeasonPath");
            Check(!plan.TargetSeasonExisted, "target season folder should not exist yet");
            AreEqual("8", plan.Files.Count.ToString(), "file count");
            AreEqual("1", plan.Skipped.Count.ToString(), "skipped count");
            AreEqual("cover.jpg", plan.Skipped[0].RelativePath, "skipped path");
            AreEqual("Jhon Cena S03E10.mkv", FindChange(plan, @"Season 1\Episode 10.mkv").FinalName, "Episode 10");
            AreEqual("Jhon Cena S03E02 - The Beginning.srt", FindChange(plan, @"Season 1\Episode 2 - The Beginning.srt").FinalName, "Episode 2 title");
            AreEqual("Jhon Cena S03E10.1080p.WEB-DL.mkv", FindChange(plan, @"Season 2\Show.Name.Episode.010.1080p.WEB-DL.mkv").FinalName, "prefix dropped and suffix kept");
            AreEqual("Jhon Cena S03E03.mp4", FindChange(plan, "Episode 3.mp4").FinalName, "Episode 3");
            AreEqual("Jhon Cena S03E04 [1080p].mkv", FindChange(plan, @"Extras\Episode 4 [1080p].mkv").FinalName, "bracket suffix");
            AreEqual("Jhon Cena S03E05.mkv", FindChange(plan, @"A\B\Episode 5.mkv").FinalName, "Episode 5");
            AreEqual("Jhon Cena S03E06 (2).mkv", FindChange(plan, @"Misc\Episode 6(2).mkv").FinalName, "parenthesis suffix");
            AreEqual("Jhon Cena S03E12.mkv", FindChange(plan, @"Misc\Episode #12.mkv").FinalName, "hash before number");
            AreEqual(@"S03\Jhon Cena S03E05.mkv", FindChange(plan, @"A\B\Episode 5.mkv").FinalRelativePath, "FinalRelativePath");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            Check(!result.RollbackAttempted, "rollback should not be needed");
            AreEqual("8", result.FilesMoved.ToString(), "FilesMoved");
            Check(result.RootRenamed, "RootRenamed");
            Check(result.JournalSaved, "JournalSaved");
            Check(!Directory.Exists(source), "source folder should be renamed away");
            Check(Directory.Exists(plan.FinalRoot), "final folder should exist");
            Check(Directory.Exists(plan.FinalSeasonPath), "season folder should exist");

            string season = plan.FinalSeasonPath;
            AreEqual("ten", ReadFile(Path.Combine(season, "Jhon Cena S03E10.mkv")), "S03E10 content");
            AreEqual("two", ReadFile(Path.Combine(season, "Jhon Cena S03E02 - The Beginning.srt")), "S03E02 content");
            AreEqual("ten-hd", ReadFile(Path.Combine(season, "Jhon Cena S03E10.1080p.WEB-DL.mkv")), "S03E10 HD content");
            AreEqual("three", ReadFile(Path.Combine(season, "Jhon Cena S03E03.mp4")), "S03E03 content");
            AreEqual("four", ReadFile(Path.Combine(season, "Jhon Cena S03E04 [1080p].mkv")), "S03E04 content");
            AreEqual("five", ReadFile(Path.Combine(season, "Jhon Cena S03E05.mkv")), "S03E05 content");
            AreEqual("six-extra", ReadFile(Path.Combine(season, "Jhon Cena S03E06 (2).mkv")), "S03E06 content");
            AreEqual("twelve", ReadFile(Path.Combine(season, "Jhon Cena S03E12.mkv")), "S03E12 content");
            AreEqual("8", Directory.GetFiles(season).Length.ToString(), "season folder file count");
            AreEqual("cover", ReadFile(Path.Combine(plan.FinalRoot, "cover.jpg")), "unmatched root file stays in place");
            Check(!Directory.Exists(Path.Combine(plan.FinalRoot, "Extras")), "emptied Extras folder should be removed");
            Check(!Directory.Exists(Path.Combine(plan.FinalRoot, "Season 1")), "emptied Season 1 folder should be removed");
            Check(!Directory.Exists(Path.Combine(plan.FinalRoot, "Season 2")), "emptied Season 2 folder should be removed");
            Check(!Directory.Exists(Path.Combine(plan.FinalRoot, "A")), "emptied nested A folder tree should be removed");
            Check(!Directory.Exists(Path.Combine(plan.FinalRoot, "Misc")), "emptied Misc folder should be removed");
            Check(!File.Exists(Path.Combine(plan.FinalRoot, "Episode 3.mp4")), "root episode file should have moved into S03");

            RunJournal journal;
            Check(JournalStore.TryLoad(journalPath, out journal), "journal should load");
            Check(journal != null && journal.Files.Count == 8, "journal should contain 8 files");
            Check(journal != null && journal.RootRenamed && journal.SeasonFolderCreated, "journal flags");
            if (journal != null)
            {
                AreEqual(Path.Combine(plan.FinalRoot, "S03", "Jhon Cena S03E10.mkv"), FindJournalFile(journal, @"Season 1\Episode 10.mkv", source).FinalPath, "journal FinalPath");
            }

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            AreEqual("8", undo.FilesRestored.ToString(), "FilesRestored");
            Check(undo.JournalCleared, "JournalCleared");
            Check(!Directory.Exists(plan.FinalRoot), "renamed folder should be gone after undo");
            Check(Directory.Exists(source), "original folder should be back");
            AreEqual("ten", ReadFile(Path.Combine(source, @"Season 1\Episode 10.mkv")), "restored Episode 10");
            AreEqual("two", ReadFile(Path.Combine(source, @"Season 1\Episode 2 - The Beginning.srt")), "restored Episode 2");
            AreEqual("three", ReadFile(Path.Combine(source, "Episode 3.mp4")), "restored Episode 3");
            AreEqual("five", ReadFile(Path.Combine(source, @"A\B\Episode 5.mkv")), "restored Episode 5");
            AreEqual("six-extra", ReadFile(Path.Combine(source, @"Misc\Episode 6(2).mkv")), "restored Episode 6");
            AreEqual("twelve", ReadFile(Path.Combine(source, @"Misc\Episode #12.mkv")), "restored Episode 12");
            AreEqual("cover", ReadFile(Path.Combine(source, "cover.jpg")), "unmatched file stayed in root");
            AreEqual("four", ReadFile(Path.Combine(source, @"Extras\Episode 4 [1080p].mkv")), "restored Episode 4");
            Check(!Directory.Exists(Path.Combine(source, "S03")), "created season folder should be removed on undo");
            Check(Directory.Exists(Path.Combine(source, @"Season 1")), "Season 1 folder should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"Season 2")), "Season 2 folder should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"A\B")), "A\\B folder should be recreated");
            Check(Directory.Exists(Path.Combine(source, "Misc")), "Misc folder should be recreated");
            Check(Directory.Exists(Path.Combine(source, "Extras")), "Extras folder should be recreated");
            Check(!File.Exists(journalPath), "journal should be deleted after undo");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void AllEmptyFoldersRemovedExceptSeason()
    {
        string caseRoot = NewCaseRoot("deletefolders");
        try
        {
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, @"Season 1\Episode 1.mkv", "one");
            WriteFile(source, "Episode 2.mkv", "two");
            WriteFile(source, "root-notes.txt", "rootkeep");
            WriteFile(source, @"Keep\notes.txt", "notes");
            WriteFile(source, @"Mixed\Episode 3.mkv", "three");
            WriteFile(source, @"Mixed\cover.txt", "cover");
            WriteFile(source, @"S02\Already Here.txt", "already");
            WriteFile(source, @"S02\Season Extra\Episode 9.mkv", "season-only");
            Directory.CreateDirectory(Path.Combine(source, @"S02\Existing Empty"));
            Directory.CreateDirectory(Path.Combine(source, @"Loose Empty\Nested Empty"));
            Directory.CreateDirectory(Path.Combine(source, @"Keep\Empty Inside\Deep"));
            Directory.CreateDirectory(Path.Combine(source, @"Keep\Another Empty"));
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 2));
            Check(plan.IsValid, "plan should be valid", plan);
            Check(plan.TargetSeasonExisted, "existing S02 should be detected");
            AreEqual("3", plan.Files.Count.ToString(), "file count");
            Check(ContainsDirectoryEntry(plan.FoldersToDelete, "Season 1"), "plan should list Season 1 for deletion");
            Check(ContainsDirectoryEntry(plan.FoldersToDelete, "Keep"), "plan should list non-empty Keep for deletion");
            Check(ContainsDirectoryEntry(plan.FoldersToDelete, "Mixed"), "plan should list Mixed for deletion");
            Check(ContainsDirectoryEntry(plan.FoldersToDelete, "Loose Empty"), "plan should list Loose Empty for deletion");
            Check(!ContainsDirectoryEntry(plan.FoldersToDelete, "S02"), "plan must not list the existing season folder for deletion");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);

            string finalRoot = Path.Combine(caseRoot, "Jhon Cena");
            Check(Directory.Exists(finalRoot), "renamed folder should exist");
            Check(!Directory.Exists(Path.Combine(finalRoot, "Season 1")), "emptied Season 1 folder should be removed");
            Check(!Directory.Exists(Path.Combine(finalRoot, "Keep")), "non-empty Keep folder should be deleted with its contents");
            Check(!Directory.Exists(Path.Combine(finalRoot, "Mixed")), "Mixed folder should be deleted after its episode was moved");
            Check(!Directory.Exists(Path.Combine(finalRoot, "Loose Empty")), "pre-existing empty root folder should be removed");
            Check(File.Exists(Path.Combine(finalRoot, "root-notes.txt")), "unmatched file directly in the root should stay");
            Check(Directory.Exists(Path.Combine(finalRoot, "S02")), "season folder should remain");
            Check(Directory.Exists(Path.Combine(finalRoot, @"S02\Existing Empty")), "empty folder inside the season folder should remain");
            Check(File.Exists(Path.Combine(finalRoot, @"S02\Already Here.txt")), "existing season folder file should remain");
            AreEqual("season-only", ReadFile(Path.Combine(finalRoot, @"S02\Season Extra\Episode 9.mkv")), "existing season folder subfolder contents should remain untouched");
            AreEqual("two", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E02.mkv")), "episode 2 moved into S02");
            AreEqual("one", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E01.mkv")), "episode 1 moved into S02");
            AreEqual("three", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E03.mkv")), "episode 3 moved into S02");
            Check(!File.Exists(Path.Combine(finalRoot, @"Mixed\cover.txt")), "unmatched file inside a deleted folder should be deleted");
            Check(!File.Exists(Path.Combine(finalRoot, @"Keep\notes.txt")), "unmatched file inside a deleted folder should be deleted");
            AreEqual("2", result.PermanentlyDeletedDirectories.ToString(), "two folders should be permanently deleted with contents");
            AreEqual("8", result.DirectoriesRemoved.ToString(), "removed count should include permanently deleted and empty folders");

            RunJournal journal;
            Check(JournalStore.TryLoad(journalPath, out journal), "journal should load");
            Check(journal != null && journal.DeletedRelativeDirectories.Count == 2, "journal should record both permanently deleted folders");
            Check(journal != null && journal.RemovedDirectories.Count == 6, "journal should record every removed empty folder");
            if (journal != null)
            {
                Check(ContainsDirectoryEntry(journal.DeletedRelativeDirectories, "Keep"), "journal should record Keep as permanently deleted");
                Check(ContainsDirectoryEntry(journal.DeletedRelativeDirectories, "Mixed"), "journal should record Mixed as permanently deleted");
                Check(ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"Season 1")), "journal should record emptied Season 1");
                Check(ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"Loose Empty")), "journal should record pre-existing empty root folder");
                Check(ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"Loose Empty\Nested Empty")), "journal should record pre-existing nested empty folder");
                Check(ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"Keep\Empty Inside\Deep")), "journal should record pre-existing deep empty folder");
                Check(ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"Keep\Another Empty")), "journal should record pre-existing sibling empty folder");
                Check(!ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, "Keep")), "Keep itself is not an empty folder");
                Check(!ContainsDirectoryEntry(journal.RemovedDirectories, Path.Combine(source, @"S02\Existing Empty")), "journal must not record anything inside the season folder");
            }

            // A file occupying a removed empty folder's original place must block undo before any change.
            WriteFile(finalRoot, "Loose Empty", "blocker");
            UndoResult blocked = executor.UndoLast();
            Check(!blocked.Success, "undo should refuse when a file blocks recreating a removed empty folder");
            Check(!blocked.RollbackAttempted, "blocked undo should not start changing files");
            Check(blocked.Details != null && blocked.Details.Contains("blocking a folder that needs to be restored"), "blocked undo details should mention the blocking file");
            Check(Directory.Exists(finalRoot) && !Directory.Exists(source), "blocked undo should leave the organized folder in place");
            AreEqual("one", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E01.mkv")), "organized file should remain after blocked undo");
            Check(File.Exists(journalPath), "journal should remain after blocked undo");
            File.Delete(Path.Combine(finalRoot, "Loose Empty"));

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            AreEqual("2", undo.PermanentlyDeletedFoldersNotRestored.Count.ToString(), "undo should report the two permanently deleted folders");
            Check(undo.PermanentlyDeletedFoldersNotRestored.Contains("Keep") && undo.PermanentlyDeletedFoldersNotRestored.Contains("Mixed"), "undo should list Keep and Mixed as not restored");
            Check(Directory.Exists(source), "original folder should be restored");
            Check(!Directory.Exists(finalRoot), "renamed folder should be removed by undo");
            Check(Directory.Exists(Path.Combine(source, "Season 1")), "emptied Season 1 should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"Loose Empty\Nested Empty")), "pre-existing empty root folders should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"Keep\Empty Inside\Deep")), "pre-existing empty nested folders should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"Keep\Another Empty")), "pre-existing sibling empty folder should be recreated");
            Check(Directory.Exists(Path.Combine(source, @"S02\Existing Empty")), "existing season folder empty subfolder should remain");
            Check(Directory.Exists(Path.Combine(source, @"S02\Season Extra")), "existing season folder subfolder should remain");
            AreEqual("already", ReadFile(Path.Combine(source, @"S02\Already Here.txt")), "existing season folder file should remain");
            AreEqual("season-only", ReadFile(Path.Combine(source, @"S02\Season Extra\Episode 9.mkv")), "existing season folder subfolder contents should remain untouched");
            AreEqual("one", ReadFile(Path.Combine(source, @"Season 1\Episode 1.mkv")), "episode 1 restored");
            AreEqual("two", ReadFile(Path.Combine(source, "Episode 2.mkv")), "episode 2 restored");
            AreEqual("three", ReadFile(Path.Combine(source, @"Mixed\Episode 3.mkv")), "episode 3 restored into its recreated folder");
            AreEqual("rootkeep", ReadFile(Path.Combine(source, "root-notes.txt")), "unmatched root file still present");
            Check(!File.Exists(Path.Combine(source, @"Keep\notes.txt")), "permanently deleted notes.txt must not be restored");
            Check(!File.Exists(Path.Combine(source, @"Mixed\cover.txt")), "permanently deleted cover.txt must not be restored");
            Check(!File.Exists(Path.Combine(source, @"S02\Jhon Cena S02E01.mkv")), "merged episode removed from pre-existing S02 on undo");
            Check(!File.Exists(Path.Combine(source, @"S02\Jhon Cena S02E02.mkv")), "merged episode 2 removed from pre-existing S02 on undo");
            Check(!File.Exists(Path.Combine(source, @"S02\Jhon Cena S02E03.mkv")), "merged episode 3 removed from pre-existing S02 on undo");
            Check(!File.Exists(journalPath), "journal should be removed after undo");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void ApplyRollbackRestoresEmptyFolders()
    {
        string caseRoot = NewCaseRoot("renamefailrollback");
        try
        {
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, @"Season 1\Episode 1.mkv", "one");
            WriteFile(source, "notes.txt", "notes");
            Directory.CreateDirectory(Path.Combine(source, @"Preexisting Empty\Deep"));
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 2));
            Check(plan.IsValid, "plan should be valid", plan);

            // The locked root file prevents the folder rename. Folder deletion happens only after a
            // successful rename, so nothing may be deleted when the rename fails.
            ExecutionResult result;
            using (var lockStream = new FileStream(Path.Combine(source, "notes.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = executor.Apply(plan);
            }

            Check(!result.Success, "apply should fail when the folder rename is blocked");
            Check(result.RollbackAttempted, "rollback should be attempted");
            Check(result.RollbackComplete, "rollback should complete: " + string.Join("; ", result.RollbackErrors.ToArray()));
            AreEqual("0", result.DirectoriesRemoved.ToString(), "no folders should be removed when the rename fails");
            AreEqual("0", result.PermanentlyDeletedDirectories.ToString(), "no folders should be permanently deleted when the rename fails");
            if (result.Details != null)
            {
                Check(!result.Details.Contains("Removed empty folder"), "no empty folder cleanup should run before a successful rename");
                Check(!result.Details.Contains("Deleted folder"), "no folder should be deleted before a successful rename");
                Check(result.Details.Contains("Rolled back: Season 1\\Episode 1.mkv"), "rollback should restore the moved file");
            }
            else
            {
                Check(false, "result details should include the activity log");
            }
            Check(Directory.Exists(source), "original folder should still exist after rollback");
            Check(!Directory.Exists(Path.Combine(caseRoot, "Jhon Cena")), "renamed folder should not exist");
            AreEqual("one", ReadFile(Path.Combine(source, @"Season 1\Episode 1.mkv")), "moved file should be restored");
            Check(Directory.Exists(Path.Combine(source, @"Preexisting Empty\Deep")), "pre-existing empty folders should be untouched");
            AreEqual("notes", ReadFile(Path.Combine(source, "notes.txt")), "untouched file should be unchanged");
            Check(!Directory.Exists(Path.Combine(source, "S02")), "newly created season folder should be removed on rollback");
            Check(!File.Exists(journalPath), "no journal should be written for a failed run");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void ExistingSeasonFolderMergeAndUndo()
    {
        string caseRoot = NewCaseRoot("existing");
        try
        {
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, "Episode 1.mkv", "one");
            WriteFile(source, @"S03\Already Here.txt", "keep");
            WriteFile(source, @"S03\Episode 2.mkv", "existing-in-season");
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Show", 3));
            Check(plan.IsValid, "plan should be valid", plan);
            Check(plan.TargetSeasonExisted, "existing S03 should be detected");
            AreEqual("1", plan.Files.Count.ToString(), "only files outside S03 are planned");
            AreEqual("0", plan.Skipped.Count.ToString(), "existing S03 contents are not listed as skipped");
            AreEqual("Show S03E01.mkv", plan.Files[0].FinalName, "final name");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Show");
            string season = Path.Combine(finalRoot, "S03");
            AreEqual("keep", ReadFile(Path.Combine(season, "Already Here.txt")), "existing file kept");
            AreEqual("existing-in-season", ReadFile(Path.Combine(season, "Episode 2.mkv")), "existing S03 episode untouched");
            AreEqual("one", ReadFile(Path.Combine(season, "Show S03E01.mkv")), "new file merged");
            AreEqual("3", Directory.GetFiles(season).Length.ToString(), "S03 file count");

            RunJournal journal;
            Check(JournalStore.TryLoad(journalPath, out journal), "journal should load");
            Check(journal != null && !journal.SeasonFolderCreated, "journal should say S03 already existed");

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            Check(Directory.Exists(source), "original folder restored");
            Check(!Directory.Exists(finalRoot), "renamed folder removed");
            Check(Directory.Exists(Path.Combine(source, "S03")), "pre-existing S03 folder must remain");
            AreEqual("keep", ReadFile(Path.Combine(source, @"S03\Already Here.txt")), "existing file still kept");
            AreEqual("existing-in-season", ReadFile(Path.Combine(source, @"S03\Episode 2.mkv")), "existing S03 episode still there");
            AreEqual("one", ReadFile(Path.Combine(source, "Episode 1.mkv")), "moved file restored");
            Check(!File.Exists(Path.Combine(source, @"S03\Show S03E01.mkv")), "merged file removed from S03 on undo");
            AreEqual("2", Directory.GetFiles(Path.Combine(source, "S03")).Length.ToString(), "S03 file count after undo");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void SeasonPaddingAndLegacyMigration()
    {
        string caseRoot = NewCaseRoot("seasonpadding");
        try
        {
            // Existing unpadded "S1" is treated as the season folder and renamed to "S01".
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, "Episode 1.mkv", "one");
            WriteFile(source, @"S1\Already Here.txt", "keep");
            WriteFile(source, @"S1\Episode 2.mkv", "existing-in-season");
            WriteFile(source, @"Extras\junk.txt", "junk");
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Show", 1));
            Check(plan.IsValid, "legacy season plan should be valid", plan);
            AreEqual("S01", plan.SeasonFolderName, "padded SeasonFolderName");
            AreEqual("S1", plan.LegacySeasonFolderName, "legacy folder detected");
            Check(plan.TargetSeasonExisted, "legacy S1 should count as an existing season folder");
            AreEqual(Path.Combine(source, "S1"), plan.SourceSeasonPath, "SourceSeasonPath points at legacy S1");
            AreEqual(Path.Combine(caseRoot, "Show", "S01"), plan.FinalSeasonPath, "FinalSeasonPath is padded S01");
            AreEqual("1", plan.Files.Count.ToString(), "only files outside S1 are planned");
            AreEqual("Show S01E01.mkv", plan.Files[0].FinalName, "padded final name");
            AreEqual(@"S01\Show S01E01.mkv", plan.Files[0].FinalRelativePath, "padded FinalRelativePath");
            Check(ContainsDirectoryEntry(plan.FoldersToDelete, "Extras"), "Extras should be listed for deletion");
            Check(!ContainsDirectoryEntry(plan.FoldersToDelete, "S1"), "legacy S1 must not be listed for deletion");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Show");
            string paddedSeason = Path.Combine(finalRoot, "S01");
            Check(Directory.Exists(paddedSeason), "padded S01 folder should exist");
            Check(!Directory.Exists(Path.Combine(finalRoot, "S1")), "legacy S1 folder should have been renamed away");
            Check(!Directory.Exists(Path.Combine(finalRoot, "Extras")), "other folders should be deleted");
            AreEqual("keep", ReadFile(Path.Combine(paddedSeason, "Already Here.txt")), "existing season file kept");
            AreEqual("existing-in-season", ReadFile(Path.Combine(paddedSeason, "Episode 2.mkv")), "existing season episode untouched");
            AreEqual("one", ReadFile(Path.Combine(paddedSeason, "Show S01E01.mkv")), "new episode merged with padded name");
            Check(result.Details != null && result.Details.Contains("Renamed season folder: S1 -> S01"), "activity log should mention the season folder rename");

            RunJournal journal;
            Check(JournalStore.TryLoad(journalPath, out journal), "journal should load");
            Check(journal != null && journal.SeasonFolderName == "S01" && journal.SeasonFolderRenamedFrom == "S1", "journal should record the season folder rename");
            Check(journal != null && !journal.SeasonFolderCreated, "journal should not claim S01 was created");

            // A recreated S1 blocks undo before anything changes.
            Directory.CreateDirectory(Path.Combine(finalRoot, "S1"));
            UndoResult blocked = executor.UndoLast();
            Check(!blocked.Success, "undo should refuse when the original season folder name is occupied");
            Check(!blocked.RollbackAttempted, "blocked undo should not start changing files");
            Check(blocked.Details != null && blocked.Details.Contains("original season folder location is already occupied"), "blocked undo should explain the season folder conflict");
            Check(Directory.Exists(paddedSeason) && File.Exists(Path.Combine(paddedSeason, "Show S01E01.mkv")), "organized folder should stay intact after blocked undo");
            Directory.Delete(Path.Combine(finalRoot, "S1"));

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            Check(Directory.Exists(source), "original folder should be restored");
            Check(!Directory.Exists(finalRoot), "renamed folder should be removed");
            Check(Directory.Exists(Path.Combine(source, "S1")), "legacy S1 folder name should be restored");
            Check(!Directory.Exists(Path.Combine(source, "S01")), "padded S01 folder should be gone after undo");
            AreEqual("keep", ReadFile(Path.Combine(source, @"S1\Already Here.txt")), "existing season file kept after undo");
            AreEqual("existing-in-season", ReadFile(Path.Combine(source, @"S1\Episode 2.mkv")), "existing season episode untouched after undo");
            AreEqual("one", ReadFile(Path.Combine(source, "Episode 1.mkv")), "moved episode restored");
            Check(!File.Exists(Path.Combine(source, @"S1\Show S01E01.mkv")), "merged episode removed from S1 on undo");
            Check(!File.Exists(journalPath), "journal should be removed after undo");

            // Season 10+ keeps its natural two (or three) digits.
            string source10 = Path.Combine(caseRoot, "Ten");
            WriteFile(source10, "Episode 1.mkv", "x");
            OrganizePlan plan10 = Planner.Build(Request(source10, "Show", 10));
            Check(plan10.IsValid, "season 10 plan should be valid", plan10);
            AreEqual("S10", plan10.SeasonFolderName, "season 10 folder name");
            Check(plan10.LegacySeasonFolderName == null, "season 10 has no legacy name");
            AreEqual("Show S10E01.mkv", plan10.Files[0].FinalName, "season 10 file name");

            string source100 = Path.Combine(caseRoot, "Hundred");
            WriteFile(source100, "Episode 1.mkv", "x");
            OrganizePlan plan100 = Planner.Build(Request(source100, "Show", 100));
            Check(plan100.IsValid, "season 100 plan should be valid", plan100);
            AreEqual("S100", plan100.SeasonFolderName, "season 100 folder name");
            AreEqual("Show S100E01.mkv", plan100.Files[0].FinalName, "season 100 file name");

            // Both S1 and S01 present is blocked rather than guessing or deleting one.
            string conflict = Path.Combine(caseRoot, "Conflict");
            WriteFile(conflict, "Episode 1.mkv", "one");
            WriteFile(conflict, @"S1\old.txt", "old");
            WriteFile(conflict, @"S01\new.txt", "new");
            OrganizePlan conflictPlan = Planner.Build(Request(conflict, "Show", 1));
            Check(!conflictPlan.IsValid, "plan should be invalid when both S1 and S01 exist");
            Check(conflictPlan.FirstError != null && conflictPlan.FirstError.Contains("Both 'S01' and 'S1' exist"), "conflict error text");
            Check(!ContainsDirectoryEntry(conflictPlan.FoldersToDelete, "S1") && !ContainsDirectoryEntry(conflictPlan.FoldersToDelete, "S01"), "neither S1 nor S01 should be listed for deletion in a conflict");

            // A failed root rename rolls back the migrated season folder name as well.
            string rollbackSource = Path.Combine(caseRoot, "Rollback");
            WriteFile(rollbackSource, "Episode 1.mkv", "one");
            WriteFile(rollbackSource, @"S1\existing.txt", "existing");
            WriteFile(rollbackSource, "notes.txt", "notes");
            string rollbackJournal = Path.Combine(caseRoot, "_journalRollback", "last-run.xml");
            var rollbackExecutor = new Executor(rollbackJournal);
            OrganizePlan rollbackPlan = Planner.Build(Request(rollbackSource, "Show", 1));
            Check(rollbackPlan.IsValid, "rollback plan should be valid", rollbackPlan);
            ExecutionResult rollbackResult;
            using (var lockStream = new FileStream(Path.Combine(rollbackSource, "notes.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                rollbackResult = rollbackExecutor.Apply(rollbackPlan);
            }
            Check(!rollbackResult.Success, "apply should fail when the root rename is blocked");
            Check(rollbackResult.RollbackAttempted && rollbackResult.RollbackComplete, "rollback should complete: " + string.Join("; ", rollbackResult.RollbackErrors.ToArray()));
            Check(Directory.Exists(Path.Combine(rollbackSource, "S1")), "legacy S1 name should be restored after rollback");
            Check(!Directory.Exists(Path.Combine(rollbackSource, "S01")), "padded S01 should be gone after rollback");
            AreEqual("existing", ReadFile(Path.Combine(rollbackSource, @"S1\existing.txt")), "existing season file untouched after rollback");
            AreEqual("one", ReadFile(Path.Combine(rollbackSource, "Episode 1.mkv")), "moved episode restored after rollback");
            AreEqual("notes", ReadFile(Path.Combine(rollbackSource, "notes.txt")), "root file untouched after rollback");
            Check(rollbackResult.Details != null && rollbackResult.Details.Contains("Restored season folder name: S1"), "rollback log should mention the restored season folder name");
            Check(!File.Exists(rollbackJournal), "no journal should be written for a failed run");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void ParsingRulesAndSkipped()
    {
        string caseRoot = NewCaseRoot("parsing");
        try
        {
            string source = Path.Combine(caseRoot, "Parser");
            WriteFile(source, "Episode10.mkv", "a");
            WriteFile(source, "my_episode_7.mkv", "b");
            WriteFile(source, "Episode 0005.mkv", "c");
            WriteFile(source, "Episode - 9 - Title.mkv", "d");
            WriteFile(source, "episode.11.720p.mkv", "e");
            WriteFile(source, "Episode 10 Episode 11.mkv", "multi");
            WriteFile(source, "Episode.mkv", "no-number");
            WriteFile(source, "Episode 12345.mkv", "too-many-digits");
            string hiddenPath = Path.Combine(source, "Episode 99.mkv");
            WriteFile(source, "Episode 99.mkv", "hidden");
            File.SetAttributes(hiddenPath, FileAttributes.Hidden);
            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);

            OrganizePlan plan = Planner.Build(Request(source, "Show", 1));
            Check(plan.IsValid, "plan should be valid", plan);
            AreEqual("5", plan.Files.Count.ToString(), "matched file count");
            AreEqual("Show S01E10.mkv", FindChange(plan, "Episode10.mkv").FinalName, "no separator");
            AreEqual("Show S01E07.mkv", FindChange(plan, "my_episode_7.mkv").FinalName, "underscore prefix");
            AreEqual("Show S01E05.mkv", FindChange(plan, "Episode 0005.mkv").FinalName, "leading zeros");
            AreEqual("Show S01E09 - Title.mkv", FindChange(plan, "Episode - 9 - Title.mkv").FinalName, "dash separators and title");
            AreEqual("Show S01E11.720p.mkv", FindChange(plan, "episode.11.720p.mkv").FinalName, "dot suffix");
            Check(HasSkipped(plan, "Episode 10 Episode 11.mkv"), "multiple Episode patterns should be skipped");
            Check(HasSkipped(plan, "Episode.mkv"), "Episode without a number should be skipped");
            Check(HasSkipped(plan, "Episode 12345.mkv"), "more than four digits should be skipped");
            Check(HasSkipped(plan, "Episode 99.mkv"), "hidden file should be skipped");
            AreEqual("4", plan.Skipped.Count.ToString(), "skipped count");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Show");
            string season = Path.Combine(finalRoot, "S01");
            AreEqual("5", Directory.GetFiles(season).Length.ToString(), "S01 file count");
            Check(File.Exists(Path.Combine(finalRoot, "Episode 10 Episode 11.mkv")), "ambiguous file left at root");
            Check(File.Exists(Path.Combine(finalRoot, "Episode.mkv")), "no-number file left at root");
            Check(File.Exists(Path.Combine(finalRoot, "Episode 12345.mkv")), "five-digit file left at root");
            Check(File.Exists(Path.Combine(finalRoot, "Episode 99.mkv")), "hidden file left at root");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void CollisionsAndBlockedDestinations()
    {
        string caseRoot = NewCaseRoot("collisions");
        try
        {
            // 1. Existing file in target season folder.
            string s1 = Path.Combine(caseRoot, "Abang1");
            WriteFile(s1, "Episode 10.mkv", "new");
            WriteFile(s1, @"S03\Jhon Cena S03E10.mkv", "old");
            var ex1 = new Executor(Path.Combine(caseRoot, "_journal1", "last-run.xml"));
            OrganizePlan p1 = Planner.Build(Request(s1, "Jhon Cena", 3));
            Check(!p1.IsValid, "existing destination name should block plan");
            Check(p1.FirstError != null && p1.FirstError.Contains("already contains"), "existing destination error text");
            ExecutionResult r1 = ex1.Apply(p1);
            Check(!r1.Success, "apply should refuse invalid live plan");
            Check(!r1.RollbackAttempted, "no operations should start for an invalid live plan");
            AreEqual("new", ReadFile(Path.Combine(s1, "Episode 10.mkv")), "source untouched");
            AreEqual("old", ReadFile(Path.Combine(s1, @"S03\Jhon Cena S03E10.mkv")), "existing file untouched");
            Check(Directory.Exists(s1) && !Directory.Exists(Path.Combine(caseRoot, "Jhon Cena")), "no folder rename happened");

            // 2. Duplicate final names.
            string s2 = Path.Combine(caseRoot, "Abang2");
            WriteFile(s2, @"A\Episode 5.mkv", "a");
            WriteFile(s2, @"B\Episode 5.mkv", "b");
            OrganizePlan p2 = Planner.Build(Request(s2, "Jhon Cena", 3));
            Check(!p2.IsValid, "duplicate final names should block plan");
            Check(p2.FirstError != null && p2.FirstError.Contains("Two files would get the same name"), "duplicate error text");

            // 3. A file blocks the season folder name.
            string s3 = Path.Combine(caseRoot, "Abang3");
            WriteFile(s3, "Episode 1.mkv", "one");
            WriteFile(s3, "S03", "blocker");
            OrganizePlan p3 = Planner.Build(Request(s3, "Jhon Cena", 3));
            Check(!p3.IsValid, "file blocking season folder should block plan");
            Check(p3.FirstError != null && p3.FirstError.Contains("A file named 'S03' already exists"), "season-folder blocker error text");
            ExecutionResult r3 = new Executor(Path.Combine(caseRoot, "_journal3", "last-run.xml")).Apply(p3);
            Check(!r3.Success && File.Exists(Path.Combine(s3, "Episode 1.mkv")), "blocked plan changes nothing");

            // 4. Folder rename target already exists (directory and file variants).
            string s4 = Path.Combine(caseRoot, "Abang4");
            WriteFile(s4, "Episode 1.mkv", "one");
            Directory.CreateDirectory(Path.Combine(caseRoot, "Jhon Cena"));
            OrganizePlan p4 = Planner.Build(Request(s4, "Jhon Cena", 3));
            Check(!p4.IsValid && p4.FirstError != null && p4.FirstError.Contains("already exists next to the selected folder"), "existing sibling folder should block plan");
            Directory.Delete(Path.Combine(caseRoot, "Jhon Cena"));
            File.WriteAllText(Path.Combine(caseRoot, "Jhon Cena"), "sibling file");
            OrganizePlan p4b = Planner.Build(Request(s4, "Jhon Cena", 3));
            Check(!p4b.IsValid, "existing sibling file should block plan");
            File.Delete(Path.Combine(caseRoot, "Jhon Cena"));

            // 5. Live revalidation: conflict appears after the preview was built.
            string s5 = Path.Combine(caseRoot, "Abang5");
            WriteFile(s5, "Episode 1.mkv", "one");
            var ex5 = new Executor(Path.Combine(caseRoot, "_journal5", "last-run.xml"));
            OrganizePlan p5 = Planner.Build(Request(s5, "Jhon Cena", 3));
            Check(p5.IsValid, "initial plan should be valid", p5);
            WriteFile(s5, @"S03\Jhon Cena S03E01.mkv", "blocker");
            ExecutionResult r5 = ex5.Apply(p5);
            Check(!r5.Success, "stale plan must be rejected at apply time");
            Check(!r5.RollbackAttempted, "stale plan should fail before any operation");
            AreEqual("one", ReadFile(Path.Combine(s5, "Episode 1.mkv")), "source still untouched after stale plan");
            AreEqual("blocker", ReadFile(Path.Combine(s5, @"S03\Jhon Cena S03E01.mkv")), "blocker untouched");
            Check(!Directory.Exists(Path.Combine(caseRoot, "Jhon Cena")), "stale plan did not rename folder");
            Check(r5.Details != null && r5.Details.Contains("already contains"), "stale plan details mention conflict");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void InputValidation()
    {
        string caseRoot = NewCaseRoot("validation");
        try
        {
            string source = Path.Combine(caseRoot, "Source");
            WriteFile(source, "Episode 1.mkv", "one");
            WriteFile(source, "notes.txt", "note");

            ExpectInvalid(Request(source, "", 1), "Enter a series name", "empty name");
            ExpectInvalid(Request(source, "   ", 1), "Enter a series name", "blank name");
            ExpectInvalid(Request(source, "CON", 1), "reserved", "reserved name CON");
            ExpectInvalid(Request(source, "lpt1.txt", 1), "reserved", "reserved name with extension");
            ExpectInvalid(Request(source, "Bad:Name", 1), "does not allow", "colon in name");
            ExpectInvalid(Request(source, "Bad/Name", 1), "does not allow", "slash in name");
            ExpectInvalid(Request(source, "Trailing.", 1), "cannot end with a dot or a space", "trailing dot");
            ExpectInvalid(Request(source, "A", 0), "Season must be", "season zero");
            ExpectInvalid(Request(source, "A", 1000), "Season must be", "season too large");
            ExpectInvalid(Request(Path.Combine(caseRoot, "Missing"), "A", 1), "does not exist", "missing folder");
            ExpectInvalid(Request(Path.Combine(source, "Episode 1.mkv"), "A", 1), "not a folder", "file instead of folder");
            ExpectInvalid(Request(Path.GetPathRoot(caseRoot), "A", 1), "drive root or share root", "drive root");
            string newName = new string('a', 256);
            ExpectInvalid(Request(source, newName, 1), "longer than 255", "too-long name");

            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windows)) ExpectInvalid(Request(windows, "A", 1), "Windows folder", "Windows protected tree");
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles)) ExpectInvalid(Request(programFiles, "A", 1), "Program Files", "Program Files protected tree");
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrEmpty(programData)) ExpectInvalid(Request(programData, "A", 1), "ProgramData", "ProgramData protected tree");
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) ExpectInvalid(Request(profile, "A", 1), "user profile folder itself", "user profile root");
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData)) ExpectInvalid(Request(localAppData, "A", 1), "Local Application Data folder itself", "LocalAppData root");

            string emptyFolder = Path.Combine(caseRoot, "Empty");
            Directory.CreateDirectory(emptyFolder);
            OrganizePlan emptyPlan = Planner.Build(Request(emptyFolder, "A", 1));
            Check(!emptyPlan.IsValid, "empty folder should be invalid");
            Check(emptyPlan.FirstError != null && emptyPlan.FirstError.Contains("No files containing"), "empty folder error text");

            OrganizeRequest quoted = Request("\"" + source + "\"", "  Jhon Cena  ", 2);
            OrganizePlan valid = Planner.Build(quoted);
            Check(valid.IsValid, "quoted folder and padded name should be normalized and valid", valid);
            AreEqual(source, valid.SourceRoot, "quoted root normalized");
            AreEqual("Jhon Cena", valid.Name, "name trimmed");
            AreEqual("Jhon Cena S02E01.mkv", valid.Files[0].FinalName, "normalized final name");

            Check(Planner.Build(null) != null && !Planner.Build(null).IsValid, "null request is invalid");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void CaseOnlyAndSameName()
    {
        string caseRoot = NewCaseRoot("case");
        try
        {
            // Case-only folder rename.
            string sourceA = Path.Combine(caseRoot, "One", "abang");
            WriteFile(sourceA, "Episode 1.mkv", "one");
            string finalA = Path.Combine(caseRoot, "One", "Abang");
            string journalA = Path.Combine(caseRoot, "_journalA", "last-run.xml");
            var executorA = new Executor(journalA);
            OrganizePlan planA = Planner.Build(Request(sourceA, "Abang", 1));
            Check(planA.IsValid, "case-only rename plan should be valid", planA);
            Check(planA.FolderRenameNeeded, "case-only rename is still a rename");
            AreEqual(finalA, planA.FinalRoot, "case-only FinalRoot");
            ExecutionResult rA = executorA.Apply(planA);
            Check(rA.Success, "case-only apply should succeed: " + rA.ErrorMessage);
            Check(ContainsExactDirectory(Path.Combine(caseRoot, "One"), "Abang"), "folder should have exact new capitalization");
            Check(!ContainsExactDirectory(Path.Combine(caseRoot, "One"), "abang"), "old capitalization should be gone");
            AreEqual("one", ReadFile(Path.Combine(finalA, @"S01\Abang S01E01.mkv")), "case-only file result");
            Check(!File.Exists(Path.Combine(caseRoot, "One", "~EpisodeOrganizer")) && Directory.GetDirectories(Path.Combine(caseRoot, "One")).Length == 1, "no temporary folder should remain");
            UndoResult uA = executorA.UndoLast();
            Check(uA.Success, "case-only undo should succeed: " + uA.ErrorMessage);
            Check(ContainsExactDirectory(Path.Combine(caseRoot, "One"), "abang"), "original capitalization should be restored");
            Check(!ContainsExactDirectory(Path.Combine(caseRoot, "One"), "Abang"), "new capitalization should be gone after undo");
            AreEqual("one", ReadFile(Path.Combine(sourceA, "Episode 1.mkv")), "case-only original file restored");
            Check(!Directory.Exists(Path.Combine(sourceA, "S01")), "season folder removed after case-only undo");

            // Folder already has the requested name.
            string sourceB = Path.Combine(caseRoot, "Two", "Jhon Cena");
            WriteFile(sourceB, "Episode 2.mkv", "two");
            string journalB = Path.Combine(caseRoot, "_journalB", "last-run.xml");
            var executorB = new Executor(journalB);
            OrganizePlan planB = Planner.Build(Request(sourceB, "Jhon Cena", 3));
            Check(planB.IsValid, "same-name plan should be valid", planB);
            Check(!planB.FolderRenameNeeded, "same-name folder should not need a rename");
            ExecutionResult rB = executorB.Apply(planB);
            Check(rB.Success, "same-name apply should succeed: " + rB.ErrorMessage);
            Check(!rB.RootRenamed, "same-name apply should not report root rename");
            Check(Directory.Exists(sourceB), "same-name folder remains");
            AreEqual("two", ReadFile(Path.Combine(sourceB, @"S03\Jhon Cena S03E02.mkv")), "same-name file result");
            RunJournal jB;
            Check(JournalStore.TryLoad(journalB, out jB) && jB != null && !jB.RootRenamed, "journal should record no root rename");
            UndoResult uB = executorB.UndoLast();
            Check(uB.Success, "same-name undo should succeed: " + uB.ErrorMessage);
            AreEqual("two", ReadFile(Path.Combine(sourceB, "Episode 2.mkv")), "same-name original restored");
            Check(!Directory.Exists(Path.Combine(sourceB, "S03")), "same-name created season folder removed");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void ReparseAndHiddenFiles()
    {
        string caseRoot = NewCaseRoot("reparse");
        try
        {
            string source = Path.Combine(caseRoot, "Shows", "Pilot");
            string outside = Path.Combine(caseRoot, "Outside");
            WriteFile(source, "Episode 1.mkv", "inside");
            WriteFile(outside, "Episode 99.mkv", "outside");
            string junction = Path.Combine(source, "linked");
            bool madeJunction = TryCreateJunction(junction, outside);
            if (!madeJunction) Console.WriteLine("  (junction creation not available; continuing with remaining checks)");

            string journal = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journal);
            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 2));
            Check(plan.IsValid, "plan should be valid", plan);
            AreEqual("1", plan.Files.Count.ToString(), "only the real folder file should be planned");
            Check(FindChange(plan, "Episode 1.mkv") != null, "real file planned");
            bool sawLinkWarning = false;
            foreach (PlanIssue issue in plan.Issues)
            {
                if (issue.Severity == PlanIssueSeverity.Warning && issue.Message.Contains("Skipped symbolic link or junction")) sawLinkWarning = true;
            }
            if (madeJunction) Check(sawLinkWarning, "junction should produce a warning");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            AreEqual("outside", ReadFile(Path.Combine(outside, "Episode 99.mkv")), "file outside the selected tree must not be touched");
            string finalRoot = Path.Combine(caseRoot, "Shows", "Jhon Cena");
            AreEqual("inside", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E01.mkv")), "real file moved");
            if (madeJunction)
            {
                Check(File.Exists(Path.Combine(finalRoot, @"linked\Episode 99.mkv")), "junction moved along with root folder (outside target still intact)");
                Check(!ContainsDirectoryEntry(plan.FoldersToDelete, "linked"), "linked folder should not be listed for deletion");
                Check(result.Details != null && result.Details.Contains("Skipped folder cleanup (symbolic link or junction): linked"), "activity log should mention the skipped linked folder");
            }

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            AreEqual("inside", ReadFile(Path.Combine(source, "Episode 1.mkv")), "real file restored");
            AreEqual("outside", ReadFile(Path.Combine(outside, "Episode 99.mkv")), "outside file still intact after undo");
            if (madeJunction) Check(Directory.Exists(junction), "junction restored with folder");
        }
        finally
        {
            // Remove junctions first so recursive cleanup never follows them.
            string[] links = { Path.Combine(caseRoot, @"Shows\Pilot\linked"), Path.Combine(caseRoot, @"Shows\Jhon Cena\linked") };
            foreach (string link in links)
            {
                try
                {
                    if (Directory.Exists(link))
                    {
                        FileAttributes attributes = File.GetAttributes(link);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) Directory.Delete(link, false);
                    }
                }
                catch (Exception) { }
            }
            SafeDelete(caseRoot);
        }
    }

    private static void LinkedFolderTreeIsSkipped()
    {
        string caseRoot = NewCaseRoot("linkedtree");
        string source = Path.Combine(caseRoot, "Abang");
        string outside = Path.Combine(caseRoot, "Outside");
        try
        {
            WriteFile(source, "Episode 1.mkv", "one");
            WriteFile(source, @"Pack\Episode 5.mkv", "five");
            WriteFile(source, @"Pack\extra.txt", "extra");
            WriteFile(outside, "outside.txt", "outside");
            Directory.CreateDirectory(Path.Combine(source, @"Pack\Sub"));
            bool madeJunction = TryCreateJunction(Path.Combine(source, @"Pack\Sub\linked"), outside);
            if (!madeJunction)
            {
                Console.WriteLine("  (junction creation not available; continuing with remaining checks)");
                return;
            }

            string journalPath = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journalPath);
            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 2));
            Check(plan.IsValid, "plan should be valid", plan);
            Check(!ContainsDirectoryEntry(plan.FoldersToDelete, "Pack"), "plan should not list a folder containing a link for deletion");
            Check(FilterIssues(plan, "contains a symbolic link or junction and will not be deleted").Count > 0, "plan should warn that the linked folder tree will not be deleted");

            ExecutionResult result = executor.Apply(plan);
            Check(result.Success, "apply should succeed: " + result.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Jhon Cena");
            AreEqual("one", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E01.mkv")), "root episode moved");
            Check(Directory.Exists(Path.Combine(finalRoot, @"Pack\Sub\linked")), "linked folder should remain untouched");
            AreEqual("outside", ReadFile(Path.Combine(outside, "outside.txt")), "linked target should remain untouched");
            AreEqual("extra", ReadFile(Path.Combine(finalRoot, @"Pack\extra.txt")), "other files in a linked folder tree should not be deleted");
            AreEqual("five", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E05.mkv")), "unrelated episode in the skipped folder tree is still moved");
            Check(!File.Exists(Path.Combine(finalRoot, @"Pack\Episode 5.mkv")), "moved episode should no longer be in the skipped folder tree");
            Check(plan.Files.Count == 2 && FindChange(plan, @"Pack\Episode 5.mkv").FinalName == "Jhon Cena S02E05.mkv", "both episodes should be planned");
            AreEqual("0", result.PermanentlyDeletedDirectories.ToString(), "no folder should be permanently deleted");
            AreEqual("0", result.DirectoriesRemoved.ToString(), "nothing should be removed from the linked folder tree");
            Check(result.Details != null && result.Details.Contains("Skipped folder cleanup (contains a linked folder or file): Pack"), "activity log should explain the skipped folder");

            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should succeed: " + undo.ErrorMessage);
            AreEqual("one", ReadFile(Path.Combine(source, "Episode 1.mkv")), "root episode restored");
            AreEqual("five", ReadFile(Path.Combine(source, @"Pack\Episode 5.mkv")), "episode restored into the linked folder tree after undo");
            AreEqual("extra", ReadFile(Path.Combine(source, @"Pack\extra.txt")), "untouched file in linked folder tree still in place after undo");
            Check(Directory.Exists(Path.Combine(source, @"Pack\Sub\linked")), "linked folder still in place after undo");
        }
        finally
        {
            RemoveJunctionIfPresent(Path.Combine(source, @"Pack\Sub\linked"));
            RemoveJunctionIfPresent(Path.Combine(caseRoot, @"Jhon Cena\Pack\Sub\linked"));
            SafeDelete(caseRoot);
        }
    }

    private static List<PlanIssue> FilterIssues(OrganizePlan plan, string fragment)
    {
        var matches = new List<PlanIssue>();
        foreach (PlanIssue issue in plan.Issues)
        {
            if (issue.Message != null && issue.Message.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) matches.Add(issue);
        }
        return matches;
    }

    private static void UndoConflictHandling()
    {
        string caseRoot = NewCaseRoot("undoconflict");
        try
        {
            string source = Path.Combine(caseRoot, "Show");
            WriteFile(source, @"Season 1\Episode 1.mkv", "one");
            string journal = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journal);
            OrganizePlan plan = Planner.Build(Request(source, "Show", 2));
            Check(plan.IsValid, "plan should be valid", plan);
            ExecutionResult apply = executor.Apply(plan);
            Check(apply.Success, "apply should succeed: " + apply.ErrorMessage);
            string finalFile = Path.Combine(source, @"S02\Show S02E01.mkv");
            AreEqual("one", ReadFile(finalFile), "organized file");

            // Occupy the original file location.
            WriteFile(source, @"Season 1\Episode 1.mkv", "conflict");
            UndoResult blocked = executor.UndoLast();
            Check(!blocked.Success, "undo should refuse when original path is occupied");
            Check(!blocked.RollbackAttempted, "blocked undo should not start changing files");
            Check(blocked.Details != null && blocked.Details.Contains("already occupied"), "blocked undo details mention occupied path");
            AreEqual("one", ReadFile(finalFile), "organized file untouched after refused undo");
            AreEqual("conflict", ReadFile(Path.Combine(source, @"Season 1\Episode 1.mkv")), "conflict file untouched");
            Check(File.Exists(journal), "journal should remain after refused undo");

            // Remove the conflict; the same journal must still work.
            File.Delete(Path.Combine(source, @"Season 1\Episode 1.mkv"));
            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo should work after conflict is removed: " + undo.ErrorMessage);
            AreEqual("one", ReadFile(Path.Combine(source, @"Season 1\Episode 1.mkv")), "original file restored");
            Check(!Directory.Exists(Path.Combine(source, "S02")), "season folder removed");

            // Original folder location occupied after a folder rename.
            string source2 = Path.Combine(caseRoot, "Second", "Abang");
            WriteFile(source2, @"Season 1\Episode 3.mkv", "three");
            var executor2 = new Executor(Path.Combine(caseRoot, "_journal2", "last-run.xml"));
            OrganizePlan plan2 = Planner.Build(Request(source2, "Jhon Cena", 4));
            Check(plan2.IsValid, "second plan should be valid", plan2);
            ExecutionResult apply2 = executor2.Apply(plan2);
            Check(apply2.Success, "second apply should succeed: " + apply2.ErrorMessage);
            string finalRoot2 = Path.Combine(caseRoot, "Second", "Jhon Cena");
            AreEqual("three", ReadFile(Path.Combine(finalRoot2, @"S04\Jhon Cena S04E03.mkv")), "second organized file");
            Directory.CreateDirectory(Path.Combine(caseRoot, "Second", "Abang"));
            UndoResult blocked2 = executor2.UndoLast();
            Check(!blocked2.Success, "undo should refuse when original folder location is occupied");
            Check(blocked2.Details != null && blocked2.Details.Contains("original folder location is already occupied"), "root conflict details");
            Check(Directory.Exists(finalRoot2) && File.Exists(Path.Combine(finalRoot2, @"S04\Jhon Cena S04E03.mkv")), "second final folder untouched");
            Check(Directory.Exists(Path.Combine(caseRoot, "Second", "Abang")), "occupying folder untouched");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void ApplyRollbackOnLockedFile()
    {
        string caseRoot = NewCaseRoot("applyrollback");
        try
        {
            string source = Path.Combine(caseRoot, "Rollback");
            WriteFile(source, @"A\Episode 1.mkv", "first");
            WriteFile(source, @"B\Episode 2.mkv", "second");
            string lockedFile = Path.Combine(source, @"B\Episode 2.mkv");
            string journal = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journal);

            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 2));
            Check(plan.IsValid, "plan should be valid even while a file is locked", plan);
            ExecutionResult result;
            using (var lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = executor.Apply(plan);
            }
            Check(!result.Success, "apply should fail on the locked file");
            Check(result.RollbackAttempted, "rollback should be attempted");
            Check(result.RollbackComplete, "rollback should complete: " + string.Join("; ", result.RollbackErrors.ToArray()));
            AreEqual("first", ReadFile(Path.Combine(source, @"A\Episode 1.mkv")), "first file restored after rollback");
            AreEqual("second", ReadFile(Path.Combine(source, @"B\Episode 2.mkv")), "locked second file still in place");
            Check(Directory.Exists(Path.Combine(source, "A")) && Directory.Exists(Path.Combine(source, "B")), "source folders still exist");
            Check(!Directory.Exists(Path.Combine(source, "S02")), "newly created season folder removed on rollback");
            Check(!Directory.Exists(Path.Combine(caseRoot, "Jhon Cena")), "folder was not renamed");
            Check(!File.Exists(journal), "no journal should be written for a failed run");

            // Retry after the lock is released.
            ExecutionResult retry = executor.Apply(plan);
            Check(retry.Success, "retry after unlock should succeed: " + retry.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Jhon Cena");
            AreEqual("first", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E01.mkv")), "first file moved on retry");
            AreEqual("second", ReadFile(Path.Combine(finalRoot, @"S02\Jhon Cena S02E02.mkv")), "second file moved on retry");
            UndoResult undo = executor.UndoLast();
            Check(undo.Success, "undo after retry should succeed: " + undo.ErrorMessage);
            Check(Directory.Exists(source) && !Directory.Exists(finalRoot), "root restored after retry undo");
            AreEqual("first", ReadFile(Path.Combine(source, @"A\Episode 1.mkv")), "first file restored after retry undo");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void UndoRollbackOnLockedFile()
    {
        string caseRoot = NewCaseRoot("undorollback");
        try
        {
            string source = Path.Combine(caseRoot, "Abang");
            WriteFile(source, @"A\Episode 1.mkv", "first");
            WriteFile(source, @"B\Episode 2.mkv", "second");
            string journal = Path.Combine(caseRoot, "_journal", "last-run.xml");
            var executor = new Executor(journal);
            OrganizePlan plan = Planner.Build(Request(source, "Jhon Cena", 3));
            Check(plan.IsValid, "plan should be valid", plan);
            ExecutionResult apply = executor.Apply(plan);
            Check(apply.Success, "apply should succeed: " + apply.ErrorMessage);
            string finalRoot = Path.Combine(caseRoot, "Jhon Cena");
            string secondFinal = Path.Combine(finalRoot, @"S03\Jhon Cena S03E02.mkv");

            UndoResult undo;
            using (var lockStream = new FileStream(secondFinal, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                undo = executor.UndoLast();
            }
            Check(!undo.Success, "undo should fail on the locked file");
            Check(undo.RollbackAttempted, "undo rollback should be attempted");
            Check(undo.RollbackComplete, "undo rollback should complete: " + string.Join("; ", undo.RollbackErrors.ToArray()));
            Check(Directory.Exists(finalRoot), "organized folder should be back after undo rollback");
            Check(!Directory.Exists(source), "original folder name should be gone after undo rollback");
            AreEqual("first", ReadFile(Path.Combine(finalRoot, @"S03\Jhon Cena S03E01.mkv")), "first file back in season folder after undo rollback");
            AreEqual("second", ReadFile(secondFinal), "second file untouched after undo rollback");
            Check(File.Exists(journal), "journal kept after failed undo");

            UndoResult retry = executor.UndoLast();
            Check(retry.Success, "undo retry should succeed: " + retry.ErrorMessage);
            Check(Directory.Exists(source) && !Directory.Exists(finalRoot), "root restored after undo retry");
            AreEqual("first", ReadFile(Path.Combine(source, @"A\Episode 1.mkv")), "first restored after undo retry");
            AreEqual("second", ReadFile(Path.Combine(source, @"B\Episode 2.mkv")), "second restored after undo retry");
            Check(!Directory.Exists(Path.Combine(source, "S03")), "season folder removed after undo retry");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    private static void CorruptJournal()
    {
        string caseRoot = NewCaseRoot("corrupt");
        try
        {
            string journal = Path.Combine(caseRoot, "_journal", "last-run.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(journal));
            var executor = new Executor(journal);

            UndoResult missing = executor.UndoLast();
            Check(!missing.Success && missing.ErrorMessage != null && missing.ErrorMessage.Contains("no previous run"), "missing journal message");

            File.WriteAllText(journal, "this is not xml");
            RunJournal loaded;
            Check(!JournalStore.TryLoad(journal, out loaded), "corrupt journal should not load");
            UndoResult corrupt = executor.UndoLast();
            Check(!corrupt.Success, "undo with corrupt journal should fail");
            Check(!corrupt.RollbackAttempted, "corrupt journal should not start operations");
            Check(corrupt.ErrorMessage != null && corrupt.ErrorMessage.Contains("could not be read"), "corrupt journal error message");
            Check(File.Exists(journal), "corrupt journal remains for inspection");
        }
        finally
        {
            SafeDelete(caseRoot);
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static OrganizeRequest Request(string root, string name, int season)
    {
        var request = new OrganizeRequest();
        request.RootPath = root;
        request.Name = name;
        request.Season = season;
        return request;
    }

    private static void ExpectInvalid(OrganizeRequest request, string expectedFragment, string label)
    {
        OrganizePlan plan = Planner.Build(request);
        bool ok = !plan.IsValid;
        bool found = false;
        foreach (PlanIssue issue in plan.Issues)
        {
            if (issue.Severity == PlanIssueSeverity.Error && issue.Message != null && issue.Message.IndexOf(expectedFragment, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                found = true;
                break;
            }
        }
        Check(ok && found, label + " should be invalid with message containing '" + expectedFragment + "'", plan);
    }

    private static FileChange FindChange(OrganizePlan plan, string originalRelativePath)
    {
        foreach (FileChange change in plan.Files)
        {
            if (string.Equals(change.OriginalRelativePath, originalRelativePath, StringComparison.Ordinal)) return change;
        }
        _failed++;
        Console.WriteLine("  FAIL: no planned change for '" + originalRelativePath + "'");
        return new FileChange();
    }

    private static JournalFile FindJournalFile(RunJournal journal, string originalRelativePath, string sourceRoot)
    {
        foreach (JournalFile file in journal.Files)
        {
            if (string.Equals(file.OriginalPath, Path.Combine(sourceRoot, originalRelativePath), StringComparison.OrdinalIgnoreCase)) return file;
        }
        return new JournalFile();
    }

    private static bool HasSkipped(OrganizePlan plan, string relativePath)
    {
        foreach (SkippedFile skipped in plan.Skipped)
        {
            if (string.Equals(skipped.RelativePath, relativePath, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool ContainsDirectoryEntry(List<string> directories, string path)
    {
        foreach (string directory in directories)
        {
            if (string.Equals(directory, path, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string NewCaseRoot(string label)
    {
        string root = Path.Combine(_baseTemp, label + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void WriteFile(string root, string relativePath, string content)
    {
        string full = Path.Combine(root, relativePath);
        string parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(full, content);
    }

    private static string ReadFile(string path)
    {
        if (!File.Exists(path)) return "<missing: " + path + ">";
        return File.ReadAllText(path);
    }

    private static bool ContainsExactDirectory(string parent, string name)
    {
        foreach (string directory in Directory.GetDirectories(parent))
        {
            if (string.Equals(Path.GetFileName(directory), name, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool TryCreateJunction(string link, string target)
    {
        try
        {
            var info = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"");
            info.CreateNoWindow = true;
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (Process process = Process.Start(info))
            {
                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 && Directory.Exists(link);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void RemoveJunctionIfPresent(string link)
    {
        try
        {
            if (!Directory.Exists(link)) return;
            FileAttributes attributes = File.GetAttributes(link);
            if ((attributes & FileAttributes.ReparsePoint) != 0) Directory.Delete(link, false);
        }
        catch (Exception) { }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return;
            }
            if (!Directory.Exists(path)) return;
            foreach (string file in Directory.GetFiles(path))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                catch (Exception) { }
            }
            foreach (string directory in Directory.GetDirectories(path))
            {
                FileAttributes attributes = File.GetAttributes(directory);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    try { Directory.Delete(directory, false); } catch (Exception) { }
                }
                else
                {
                    SafeDelete(directory);
                }
            }
            try { Directory.Delete(path, false); } catch (Exception) { }
        }
        catch (Exception) { }
    }

    private static void Check(bool condition, string message)
    {
        if (condition)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("  FAIL: " + message);
        }
    }

    private static void Check(bool condition, string message, OrganizePlan plan)
    {
        if (condition)
        {
            _passed++;
            return;
        }
        _failed++;
        Console.WriteLine("  FAIL: " + message);
        foreach (PlanIssue issue in plan.Issues)
        {
            Console.WriteLine("        issue: [" + issue.Severity + "] " + issue.Message);
        }
    }

    private static void AreEqual(string expected, string actual, string label)
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("  FAIL: " + label + " expected '" + expected + "' but was '" + actual + "'");
        }
    }
}
