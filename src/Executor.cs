using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EpisodeOrganizer
{
    public sealed class Executor
    {
        private readonly string _journalPath;

        public Executor()
            : this(JournalStore.DefaultJournalPath)
        {
        }

        public Executor(string journalPath)
        {
            _journalPath = journalPath;
        }

        public string JournalPath
        {
            get { return _journalPath; }
        }

        public ExecutionResult Apply(OrganizePlan plan)
        {
            var result = new ExecutionResult();
            if (plan == null)
            {
                result.ErrorMessage = "No plan was provided.";
                return result;
            }

            OrganizePlan live;
            try
            {
                live = Planner.Build(plan.Request);
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "Could not check the folder before applying: " + ex.Message;
                return result;
            }

            if (!live.IsValid)
            {
                result.ErrorMessage = "Nothing was changed because the folder no longer passes the safety checks.";
                result.Details = BuildIssueSummary(live);
                return result;
            }

            result.SourceRoot = live.SourceRoot;
            result.FinalRoot = live.FinalRoot;
            result.FinalSeasonPath = live.FinalSeasonPath;
            result.Name = live.Name;
            result.Season = live.Season;

            string sourceRoot = live.SourceRoot;
            string sourceSeasonPath = live.SourceSeasonPath;
            bool createdSeason = false;
            var moved = new List<FileChange>();
            var removedDirectories = new List<string>();
            var permanentlyDeletedDirectories = new List<string>();
            var log = new StringBuilder();

            try
            {
                if (!Directory.Exists(sourceRoot))
                {
                    throw new DirectoryNotFoundException("The selected folder no longer exists: " + sourceRoot);
                }
                if (File.Exists(sourceSeasonPath))
                {
                    throw new IOException("A file named '" + live.SeasonFolderName + "' is blocking the season folder.");
                }
                if (Directory.Exists(sourceSeasonPath))
                {
                    FileAttributes seasonAttributes = File.GetAttributes(sourceSeasonPath);
                    if ((seasonAttributes & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new IOException("The existing season folder is a symbolic link or junction: " + sourceSeasonPath);
                    }
                }
                else
                {
                    Directory.CreateDirectory(sourceSeasonPath);
                    createdSeason = true;
                    log.AppendLine("Created folder: " + live.SeasonFolderName);
                }

                foreach (FileChange change in live.Files)
                {
                    string destination = Path.Combine(sourceSeasonPath, change.FinalName);
                    if (!File.Exists(change.OriginalPath))
                    {
                        throw new IOException("The source file no longer exists: " + change.OriginalPath);
                    }
                    if (File.Exists(destination) || Directory.Exists(destination))
                    {
                        throw new IOException("The destination already exists: " + destination);
                    }

                    File.Move(change.OriginalPath, destination);
                    moved.Add(change);
                    log.AppendLine("Moved: " + change.OriginalRelativePath + " -> " + change.FinalRelativePath);
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                result.RollbackAttempted = true;
                var rollbackErrors = new List<string>();
                bool rollbackComplete = RollbackMovedFiles(live, moved, removedDirectories, createdSeason, sourceSeasonPath, log, rollbackErrors);
                result.RollbackComplete = rollbackComplete;
                result.RollbackErrors.AddRange(rollbackErrors);
                result.FilesMoved = rollbackComplete ? 0 : moved.Count;
                result.Details = log.ToString();
                return result;
            }

            // An existing unpadded season folder (for example "S1") is renamed to the padded name ("S01")
            // before the root folder rename. This keeps the folder layout consistent with the file names.
            string paddedSeasonPath = Path.Combine(sourceRoot, live.SeasonFolderName);
            bool seasonFolderRenamedForPadding = false;
            if (!string.IsNullOrEmpty(live.LegacySeasonFolderName))
            {
                try
                {
                    PathUtil.MoveDirectory(sourceSeasonPath, paddedSeasonPath);
                    seasonFolderRenamedForPadding = true;
                    log.AppendLine("Renamed season folder: " + live.LegacySeasonFolderName + " -> " + live.SeasonFolderName);
                }
                catch (Exception ex)
                {
                    result.ErrorMessage = ex.Message;
                    result.RollbackAttempted = true;
                    var rollbackErrors = new List<string>();
                    bool rollbackComplete = RollbackMovedFiles(live, moved, removedDirectories, createdSeason, sourceSeasonPath, log, rollbackErrors);
                    result.RollbackComplete = rollbackComplete;
                    result.RollbackErrors.AddRange(rollbackErrors);
                    result.FilesMoved = rollbackComplete ? 0 : moved.Count;
                    result.Details = log.ToString();
                    return result;
                }
            }

            // The folder rename is performed last, so every earlier step still uses the original folder path.
            if (live.FolderRenameNeeded)
            {
                try
                {
                    PathUtil.MoveDirectory(sourceRoot, live.FinalRoot);
                    log.AppendLine("Renamed folder: " + Path.GetFileName(sourceRoot) + " -> " + live.Name);
                }
                catch (Exception ex)
                {
                    result.ErrorMessage = ex.Message;
                    result.RollbackAttempted = true;
                    var rollbackErrors = new List<string>();
                    string rollbackSeasonPath = seasonFolderRenamedForPadding ? paddedSeasonPath : sourceSeasonPath;
                    bool rollbackComplete = RollbackMovedFiles(live, moved, removedDirectories, createdSeason, rollbackSeasonPath, log, rollbackErrors);
                    if (seasonFolderRenamedForPadding)
                    {
                        try
                        {
                            PathUtil.MoveDirectory(paddedSeasonPath, sourceSeasonPath);
                            log.AppendLine("Restored season folder name: " + live.LegacySeasonFolderName);
                        }
                        catch (Exception restoreSeasonError)
                        {
                            rollbackComplete = false;
                            rollbackErrors.Add("Could not restore the season folder name '" + live.LegacySeasonFolderName + "': " + restoreSeasonError.Message);
                        }
                    }
                    result.RollbackComplete = rollbackComplete;
                    result.RollbackErrors.AddRange(rollbackErrors);
                    result.FilesMoved = rollbackComplete ? 0 : moved.Count;
                    result.Details = log.ToString();
                    return result;
                }
            }

            // Folder cleanup is the very last filesystem step. Once a non-empty folder is deleted,
            // its contents cannot be rolled back, so nothing may fail into rollback after this point.
            string activeRoot = live.FolderRenameNeeded ? live.FinalRoot : sourceRoot;
            string activeSeasonPath = Path.Combine(activeRoot, live.SeasonFolderName);
            DeleteOtherFolders(activeRoot, activeSeasonPath, sourceRoot, removedDirectories, permanentlyDeletedDirectories, log);

            result.Success = true;
            result.FilesMoved = moved.Count;
            result.DirectoriesRemoved = removedDirectories.Count + permanentlyDeletedDirectories.Count;
            result.PermanentlyDeletedDirectories = permanentlyDeletedDirectories.Count;
            result.RootRenamed = live.FolderRenameNeeded;
            result.Details = log.ToString();

            RunJournal journal = BuildJournal(live, createdSeason, removedDirectories, permanentlyDeletedDirectories);
            try
            {
                JournalStore.Save(journal, _journalPath);
                result.JournalSaved = true;
            }
            catch (Exception ex)
            {
                result.JournalSaved = false;
                result.JournalWarning = "The changes were applied, but the undo record could not be saved: " + ex.Message;
                try
                {
                    JournalStore.Delete(_journalPath);
                }
                catch (Exception deleteError)
                {
                    result.JournalWarning += " The previous undo record could not be cleared either: " + deleteError.Message;
                }
            }

            return result;
        }

        public UndoResult UndoLast()
        {
            var result = new UndoResult();
            RunJournal journal;
            try
            {
                journal = JournalStore.Load(_journalPath);
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "The undo record could not be read: " + ex.Message;
                return result;
            }
            if (journal == null)
            {
                result.ErrorMessage = "There is no previous run to undo.";
                return result;
            }

            result.Name = journal.Name;
            result.Season = journal.Season;
            result.SourceRoot = journal.SourceRoot;
            result.FinalRoot = journal.FinalRoot;
            for (int i = 0; i < journal.DeletedRelativeDirectories.Count; i++)
            {
                result.PermanentlyDeletedFoldersNotRestored.Add(journal.DeletedRelativeDirectories[i]);
            }

            if (!Path.IsPathRooted(journal.SourceRoot) || !Path.IsPathRooted(journal.FinalRoot))
            {
                result.ErrorMessage = "Undo could not start because the undo record contains invalid paths.";
                return result;
            }

            string sourceRoot = PathUtil.TrimTrailingSeparators(journal.SourceRoot);
            string finalRoot = PathUtil.TrimTrailingSeparators(journal.FinalRoot);
            bool rootNeedsRestore = journal.RootRenamed && !string.Equals(sourceRoot, finalRoot, StringComparison.Ordinal);

            var issues = new List<string>();
            if (!Directory.Exists(finalRoot))
            {
                issues.Add("The renamed folder no longer exists: " + finalRoot);
            }
            if (rootNeedsRestore)
            {
                bool caseOnly = string.Equals(sourceRoot, finalRoot, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && (Directory.Exists(sourceRoot) || File.Exists(sourceRoot)))
                {
                    issues.Add("The original folder location is already occupied: " + sourceRoot);
                }
            }
            if (!string.IsNullOrEmpty(journal.SeasonFolderRenamedFrom))
            {
                string legacySeasonDirectory = Path.Combine(finalRoot, journal.SeasonFolderRenamedFrom);
                if (Directory.Exists(legacySeasonDirectory) || File.Exists(legacySeasonDirectory))
                {
                    issues.Add("The original season folder location is already occupied: " + legacySeasonDirectory);
                }
            }

            var seenOriginals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JournalFile file in journal.Files)
            {
                if (string.IsNullOrEmpty(file.OriginalPath) || string.IsNullOrEmpty(file.FinalPath)
                    || !Path.IsPathRooted(file.OriginalPath) || !Path.IsPathRooted(file.FinalPath)
                    || !PathUtil.IsSameOrUnder(file.OriginalPath, sourceRoot)
                    || !PathUtil.IsSameOrUnder(file.FinalPath, finalRoot))
                {
                    issues.Add("The undo record contains a file path that does not match its folders.");
                    continue;
                }
                if (!seenOriginals.Add(file.OriginalPath))
                {
                    issues.Add("The undo record lists the same original file more than once: " + file.OriginalPath);
                }
                if (!File.Exists(file.FinalPath))
                {
                    issues.Add("The file to undo is missing: " + file.FinalPath);
                }
                if (File.Exists(file.OriginalPath) || Directory.Exists(file.OriginalPath))
                {
                    issues.Add("The original location is already occupied: " + file.OriginalPath);
                    continue;
                }

                string checkDirectory = Path.GetDirectoryName(file.OriginalPath);
                while (!string.IsNullOrEmpty(checkDirectory) && PathUtil.IsSameOrUnder(checkDirectory, sourceRoot))
                {
                    if (PathUtil.IsSamePath(checkDirectory, sourceRoot)) break;
                    if (File.Exists(checkDirectory))
                    {
                        issues.Add("A file is blocking a folder needed for the original path: " + checkDirectory);
                        break;
                    }
                    string parent = Path.GetDirectoryName(checkDirectory);
                    if (parent == null || string.Equals(parent, checkDirectory, StringComparison.OrdinalIgnoreCase)) break;
                    checkDirectory = parent;
                }
            }

            var seenRemovedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string removedDirectory in journal.RemovedDirectories)
            {
                if (string.IsNullOrEmpty(removedDirectory)) continue;
                string fullRemovedDirectory;
                try
                {
                    fullRemovedDirectory = Path.GetFullPath(removedDirectory);
                }
                catch (Exception)
                {
                    issues.Add("The undo record contains an empty-folder path that is not valid.");
                    continue;
                }
                if (!PathUtil.IsSameOrUnder(fullRemovedDirectory, sourceRoot) || PathUtil.IsSamePath(fullRemovedDirectory, sourceRoot))
                {
                    issues.Add("The undo record contains an empty-folder path that does not match its folders.");
                    continue;
                }
                if (!seenRemovedDirectories.Add(fullRemovedDirectory)) continue;

                string relativeDirectory = PathUtil.GetRelativePath(sourceRoot, fullRemovedDirectory);
                string finalDirectory = Path.Combine(finalRoot, relativeDirectory);
                string blockingFile = FindFileBlockingDirectory(finalDirectory, finalRoot);
                if (blockingFile != null)
                {
                    issues.Add("A file is blocking a folder that needs to be restored: " + blockingFile);
                }
            }

            if (issues.Count > 0)
            {
                result.ErrorMessage = "Undo could not start because the folder no longer matches the last run, so nothing was changed.";
                result.Details = JoinIssues(issues);
                return result;
            }

            var log = new StringBuilder();
            var undone = new List<JournalFile>();
            bool rootRestored = false;
            try
            {
                if (rootNeedsRestore)
                {
                    PathUtil.MoveDirectory(finalRoot, sourceRoot);
                    rootRestored = true;
                    log.AppendLine("Restored folder: " + Path.GetFileName(sourceRoot));
                }

                foreach (JournalFile file in journal.Files)
                {
                    string currentPath;
                    if (rootRestored)
                    {
                        currentPath = Path.Combine(sourceRoot, PathUtil.GetRelativePath(finalRoot, file.FinalPath));
                    }
                    else
                    {
                        currentPath = file.FinalPath;
                    }

                    if (!File.Exists(currentPath))
                    {
                        throw new FileNotFoundException("The file to restore is missing: " + currentPath, currentPath);
                    }
                    string originalDirectory = Path.GetDirectoryName(file.OriginalPath);
                    if (!string.IsNullOrEmpty(originalDirectory) && !Directory.Exists(originalDirectory))
                    {
                        Directory.CreateDirectory(originalDirectory);
                    }
                    if (File.Exists(file.OriginalPath) || Directory.Exists(file.OriginalPath))
                    {
                        throw new IOException("The original location is already occupied: " + file.OriginalPath);
                    }

                    File.Move(currentPath, file.OriginalPath);
                    undone.Add(file);
                    log.AppendLine("Restored: " + PathUtil.GetRelativePath(sourceRoot, file.OriginalPath));
                }

                var directories = new List<string>(journal.RemovedDirectories);
                directories.Sort(delegate(string left, string right) { return left.Length.CompareTo(right.Length); });
                foreach (string directory in directories)
                {
                    if (string.IsNullOrEmpty(directory)) continue;
                    if (!Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                        log.AppendLine("Recreated empty folder: " + directory);
                    }
                }

                string activeRoot = rootRestored ? sourceRoot : finalRoot;
                string seasonDirectory = Path.Combine(activeRoot, journal.SeasonFolderName);
                if (journal.SeasonFolderCreated && Directory.Exists(seasonDirectory) && PathUtil.IsDirectoryEmpty(seasonDirectory))
                {
                    Directory.Delete(seasonDirectory, false);
                    log.AppendLine("Removed folder: " + journal.SeasonFolderName);
                }
                if (!string.IsNullOrEmpty(journal.SeasonFolderRenamedFrom) && Directory.Exists(seasonDirectory))
                {
                    string legacySeasonDirectory = Path.Combine(activeRoot, journal.SeasonFolderRenamedFrom);
                    PathUtil.MoveDirectory(seasonDirectory, legacySeasonDirectory);
                    log.AppendLine("Restored season folder name: " + journal.SeasonFolderRenamedFrom);
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                result.RollbackAttempted = true;
                var rollbackErrors = new List<string>();

                for (int i = undone.Count - 1; i >= 0; i--)
                {
                    JournalFile file = undone[i];
                    string backPath = rootRestored
                        ? Path.Combine(sourceRoot, PathUtil.GetRelativePath(finalRoot, file.FinalPath))
                        : file.FinalPath;
                    try
                    {
                        if (!File.Exists(file.OriginalPath))
                        {
                            if (File.Exists(backPath)) continue;
                            rollbackErrors.Add("Could not find the restored file to move back: " + file.OriginalPath);
                            continue;
                        }
                        string backDirectory = Path.GetDirectoryName(backPath);
                        if (!string.IsNullOrEmpty(backDirectory) && !Directory.Exists(backDirectory))
                        {
                            Directory.CreateDirectory(backDirectory);
                        }
                        if (File.Exists(backPath) || Directory.Exists(backPath))
                        {
                            rollbackErrors.Add("Cannot move the file back because the destination is occupied: " + backPath);
                            continue;
                        }
                        File.Move(file.OriginalPath, backPath);
                        log.AppendLine("Rolled back undo step: " + backPath);
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add("Could not roll back undo step for '" + file.OriginalPath + "': " + rollbackError.Message);
                    }
                }

                if (rootRestored)
                {
                    try
                    {
                        PathUtil.MoveDirectory(sourceRoot, finalRoot);
                        rootRestored = false;
                        log.AppendLine("Restored folder after failed undo: " + Path.GetFileName(finalRoot));
                    }
                    catch (Exception rootError)
                    {
                        rollbackErrors.Add("Could not restore the renamed folder's location: " + rootError.Message);
                    }
                }

                result.RollbackComplete = rollbackErrors.Count == 0;
                result.RollbackErrors.AddRange(rollbackErrors);
                result.FilesRestored = result.RollbackComplete ? 0 : undone.Count;
                result.Details = log.ToString();
                return result;
            }

            result.Success = true;
            result.FilesRestored = journal.Files.Count;
            result.Details = log.ToString();

            try
            {
                JournalStore.Delete(_journalPath);
                result.JournalCleared = true;
            }
            catch (Exception deleteError)
            {
                result.JournalCleared = false;
                result.Details += Environment.NewLine + "The undo finished, but the old undo record could not be removed: " + deleteError.Message;
            }

            return result;
        }

        /// <summary>
        /// Deletes every top-level folder under the final root except the target season folder.
        /// A folder whose tree contains no files is removed and recorded for undo (it can be recreated empty).
        /// A folder that contains any file is deleted with all of its contents and recorded as permanently deleted.
        /// Linked folders (symbolic links/junctions) are never followed or deleted.
        /// </summary>
        private static void DeleteOtherFolders(
            string activeRoot,
            string activeSeasonPath,
            string sourceRoot,
            List<string> removedDirectories,
            List<string> permanentlyDeletedDirectories,
            StringBuilder log)
        {
            string[] topDirectories;
            try
            {
                topDirectories = Directory.GetDirectories(activeRoot);
            }
            catch (IOException ex)
            {
                log.AppendLine("Could not list folders for cleanup: " + ex.Message);
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                log.AppendLine("Could not list folders for cleanup: " + ex.Message);
                return;
            }

            Array.Sort(topDirectories, StringComparer.OrdinalIgnoreCase);
            foreach (string topDirectory in topDirectories)
            {
                // Never touch the season folder or anything inside it.
                if (PathUtil.IsSamePath(topDirectory, activeSeasonPath)) continue;

                string relativeTop = PathUtil.GetRelativePath(activeRoot, topDirectory);
                bool topIsLink;
                try
                {
                    topIsLink = IsReparseDirectory(topDirectory);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                if (topIsLink)
                {
                    log.AppendLine("Skipped folder cleanup (symbolic link or junction): " + relativeTop);
                    continue;
                }

                bool treeHasFiles;
                bool treeHasLinks = false;
                var emptyDirectories = new List<string>();
                try
                {
                    treeHasFiles = InspectFolderTree(topDirectory, ref treeHasLinks, emptyDirectories);
                }
                catch (IOException ex)
                {
                    log.AppendLine("Skipped folder cleanup (could not inspect '" + relativeTop + "'): " + ex.Message);
                    continue;
                }
                catch (UnauthorizedAccessException ex)
                {
                    log.AppendLine("Skipped folder cleanup (could not inspect '" + relativeTop + "'): " + ex.Message);
                    continue;
                }

                // Never delete part of a tree that contains a linked folder or file. Skipping the
                // whole tree keeps linked targets (and everything else in it) untouched.
                if (treeHasLinks)
                {
                    log.AppendLine("Skipped folder cleanup (contains a linked folder or file): " + relativeTop);
                    continue;
                }

                var deleteErrors = new List<string>();
                bool fullyDeleted = DeleteFolderTree(topDirectory, activeRoot, deleteErrors);
                if (!fullyDeleted)
                {
                    log.AppendLine("Could not fully delete folder: " + relativeTop);
                    foreach (string deleteError in deleteErrors)
                    {
                        log.AppendLine("  " + deleteError);
                    }
                    continue;
                }

                if (treeHasFiles)
                {
                    permanentlyDeletedDirectories.Add(relativeTop);
                    log.AppendLine("Deleted folder and all of its contents: " + relativeTop);
                }

                // Empty folder trees are recorded deepest-first, so undo recreates parents before children.
                // For a folder deleted with its files, only its originally empty subfolders are recorded.
                foreach (string emptyDirectory in emptyDirectories)
                {
                    string relative = PathUtil.GetRelativePath(activeRoot, emptyDirectory);
                    removedDirectories.Add(Path.Combine(sourceRoot, relative));
                    log.AppendLine("Removed empty folder: " + relative);
                }
            }
        }

        private static bool IsReparseDirectory(string path)
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != 0;
        }

        /// <summary>
        /// Inspects a folder tree without following links. Returns true when the tree contains any
        /// normal file, and sets hasLinks when any symbolic link, junction, or linked file exists.
        /// Directories whose whole subtree contains no files are added deepest-first to emptyDirectories.
        /// Throws when a folder cannot be read so the caller can skip the whole tree instead of
        /// deleting part of it.
        /// </summary>
        private static bool InspectFolderTree(string directory, ref bool hasLinks, List<string> emptyDirectories)
        {
            bool hasFiles = false;
            foreach (string file in Directory.GetFiles(directory))
            {
                FileAttributes fileAttributes = File.GetAttributes(file);
                if ((fileAttributes & FileAttributes.ReparsePoint) != 0) hasLinks = true;
                else hasFiles = true;
            }
            foreach (string subDirectory in Directory.GetDirectories(directory))
            {
                if (IsReparseDirectory(subDirectory))
                {
                    hasLinks = true;
                    continue;
                }
                if (InspectFolderTree(subDirectory, ref hasLinks, emptyDirectories)) hasFiles = true;
            }
            if (!hasFiles) emptyDirectories.Add(directory);
            return hasFiles;
        }

        /// <summary>
        /// Deletes all files and empty normal folders inside a folder, deepest-first.
        /// Linked folders are left in place and make the parent non-deletable.
        /// </summary>
        private static bool DeleteFolderTree(
            string directory,
            string activeRoot,
            List<string> errors)
        {
            string[] subDirectories;
            string[] files;
            try
            {
                subDirectories = Directory.GetDirectories(directory);
                files = Directory.GetFiles(directory);
            }
            catch (IOException ex)
            {
                errors.Add("Could not read folder '" + PathUtil.GetRelativePath(activeRoot, directory) + "': " + ex.Message);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                errors.Add("Could not read folder '" + PathUtil.GetRelativePath(activeRoot, directory) + "': " + ex.Message);
                return false;
            }

            Array.Sort(subDirectories, StringComparer.OrdinalIgnoreCase);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            bool success = true;
            foreach (string subDirectory in subDirectories)
            {
                string relativeSub = PathUtil.GetRelativePath(activeRoot, subDirectory);
                bool isLink;
                try
                {
                    isLink = IsReparseDirectory(subDirectory);
                }
                catch (IOException ex)
                {
                    errors.Add("Could not inspect folder '" + relativeSub + "': " + ex.Message);
                    success = false;
                    continue;
                }
                catch (UnauthorizedAccessException ex)
                {
                    errors.Add("Could not inspect folder '" + relativeSub + "': " + ex.Message);
                    success = false;
                    continue;
                }
                if (isLink)
                {
                    errors.Add("Skipped linked folder (not followed or deleted): " + relativeSub);
                    success = false;
                    continue;
                }
                if (!DeleteFolderTree(subDirectory, activeRoot, errors))
                {
                    success = false;
                }
            }

            foreach (string file in files)
            {
                string relativeFile = PathUtil.GetRelativePath(activeRoot, file);
                try
                {
                    FileAttributes attributes = File.GetAttributes(file);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        errors.Add("Skipped linked file (not deleted): " + relativeFile);
                        success = false;
                        continue;
                    }
                    if ((attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }
                    File.Delete(file);
                }
                catch (IOException ex)
                {
                    errors.Add("Could not delete file '" + relativeFile + "': " + ex.Message);
                    success = false;
                }
                catch (UnauthorizedAccessException ex)
                {
                    errors.Add("Could not delete file '" + relativeFile + "': " + ex.Message);
                    success = false;
                }
            }

            if (!success) return false;

            try
            {
                if (!Directory.Exists(directory)) return true;
                if (IsReparseDirectory(directory)) return false;
                if (!PathUtil.IsDirectoryEmpty(directory)) return false;
                Directory.Delete(directory, false);
                return true;
            }
            catch (IOException ex)
            {
                errors.Add("Could not delete folder '" + PathUtil.GetRelativePath(activeRoot, directory) + "': " + ex.Message);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                errors.Add("Could not delete folder '" + PathUtil.GetRelativePath(activeRoot, directory) + "': " + ex.Message);
                return false;
            }
        }

        private static bool RollbackMovedFiles(
            OrganizePlan live,
            List<FileChange> moved,
            List<string> removedDirectories,
            bool createdSeason,
            string currentSeasonPath,
            StringBuilder log,
            List<string> errors)
        {
            bool complete = true;

            for (int i = moved.Count - 1; i >= 0; i--)
            {
                FileChange change = moved[i];
                string currentPath = Path.Combine(currentSeasonPath, change.FinalName);
                try
                {
                    if (!File.Exists(currentPath))
                    {
                        if (File.Exists(change.OriginalPath)) continue;
                        complete = false;
                        errors.Add("Could not find the moved file to restore it: " + currentPath);
                        continue;
                    }
                    string originalDirectory = Path.GetDirectoryName(change.OriginalPath);
                    if (!string.IsNullOrEmpty(originalDirectory) && !Directory.Exists(originalDirectory))
                    {
                        Directory.CreateDirectory(originalDirectory);
                    }
                    if (File.Exists(change.OriginalPath) || Directory.Exists(change.OriginalPath))
                    {
                        complete = false;
                        errors.Add("Could not restore '" + change.OriginalRelativePath + "': the original location is already occupied.");
                        continue;
                    }

                    File.Move(currentPath, change.OriginalPath);
                    log.AppendLine("Rolled back: " + change.OriginalRelativePath);
                }
                catch (Exception ex)
                {
                    complete = false;
                    errors.Add("Could not restore '" + change.OriginalRelativePath + "': " + ex.Message);
                }
            }

            var ordered = new List<string>(removedDirectories);
            ordered.Sort(delegate(string left, string right) { return left.Length.CompareTo(right.Length); });
            foreach (string directory in ordered)
            {
                try
                {
                    if (!Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                        log.AppendLine("Recreated empty folder: " + directory);
                    }
                }
                catch (Exception ex)
                {
                    complete = false;
                    errors.Add("Could not recreate folder '" + directory + "': " + ex.Message);
                }
            }

            if (createdSeason)
            {
                try
                {
                    if (Directory.Exists(currentSeasonPath) && PathUtil.IsDirectoryEmpty(currentSeasonPath))
                    {
                        Directory.Delete(currentSeasonPath, false);
                        log.AppendLine("Removed folder: " + live.SeasonFolderName);
                    }
                }
                catch (Exception ex)
                {
                    complete = false;
                    errors.Add("Could not remove the newly created season folder '" + currentSeasonPath + "': " + ex.Message);
                }
            }

            return complete;
        }

        private static RunJournal BuildJournal(
            OrganizePlan live,
            bool seasonFolderCreated,
            List<string> removedDirectories,
            List<string> permanentlyDeletedDirectories)
        {
            var journal = new RunJournal();
            journal.CompletedUtc = DateTime.UtcNow;
            journal.SourceRoot = live.SourceRoot;
            journal.FinalRoot = live.FinalRoot;
            journal.Name = live.Name;
            journal.Season = live.Season;
            journal.SeasonFolderName = live.SeasonFolderName;
            journal.SeasonFolderRenamedFrom = live.LegacySeasonFolderName;
            journal.RootRenamed = live.FolderRenameNeeded;
            journal.SeasonFolderCreated = seasonFolderCreated;
            journal.RemovedDirectories = new List<string>(removedDirectories);
            journal.DeletedRelativeDirectories = new List<string>(permanentlyDeletedDirectories);

            foreach (FileChange change in live.Files)
            {
                journal.Files.Add(new JournalFile
                {
                    OriginalPath = change.OriginalPath,
                    FinalPath = Path.Combine(live.FinalRoot, live.SeasonFolderName, change.FinalName)
                });
            }
            return journal;
        }

        private static string FindFileBlockingDirectory(string directory, string stopAtRoot)
        {
            string current = directory;
            while (!string.IsNullOrEmpty(current) && PathUtil.IsSameOrUnder(current, stopAtRoot))
            {
                if (File.Exists(current)) return current;
                if (PathUtil.IsSamePath(current, stopAtRoot)) break;
                string parent = Path.GetDirectoryName(current);
                if (parent == null || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
            return null;
        }

        private static string BuildIssueSummary(OrganizePlan plan)
        {
            var errors = new List<string>();
            foreach (PlanIssue issue in plan.Issues)
            {
                if (issue.Severity == PlanIssueSeverity.Error) errors.Add(issue.Message);
            }
            return JoinIssues(errors);
        }

        private static string JoinIssues(List<string> issues)
        {
            var builder = new StringBuilder();
            int shown = Math.Min(issues.Count, 12);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) builder.AppendLine();
                builder.Append("- ").Append(issues[i]);
            }
            if (issues.Count > shown)
            {
                builder.AppendLine();
                builder.Append("- ... and ").Append(issues.Count - shown).Append(" more.");
            }
            return builder.ToString();
        }
    }
}
