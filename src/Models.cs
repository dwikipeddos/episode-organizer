using System;
using System.Collections.Generic;

namespace EpisodeOrganizer
{
    public sealed class OrganizeRequest
    {
        public string RootPath { get; set; }
        public string Name { get; set; }
        public int Season { get; set; }
    }

    public enum PlanIssueSeverity
    {
        Warning,
        Error
    }

    public sealed class PlanIssue
    {
        public PlanIssueSeverity Severity { get; set; }
        public string Message { get; set; }
    }

    public sealed class FileChange
    {
        public string OriginalPath { get; set; }
        public string FinalPath { get; set; }
        public string OriginalRelativePath { get; set; }
        public string FinalRelativePath { get; set; }
        public string OriginalName { get; set; }
        public string FinalName { get; set; }
        public int Episode { get; set; }
    }

    public sealed class SkippedFile
    {
        public string RelativePath { get; set; }
        public string Reason { get; set; }
    }

    public sealed class OrganizePlan
    {
        public OrganizePlan()
        {
            Files = new List<FileChange>();
            Skipped = new List<SkippedFile>();
            Issues = new List<PlanIssue>();
            FoldersToDelete = new List<string>();
            Request = new OrganizeRequest();
        }

        public OrganizeRequest Request { get; set; }

        public string SourceRoot { get; set; }
        public string FinalRoot { get; set; }
        public string Name { get; set; }
        public int Season { get; set; }
        public string SeasonFolderName { get; set; }

        /// <summary>Full path of the season folder after the run (under FinalRoot).</summary>
        public string FinalSeasonPath { get; set; }

        /// <summary>Full path of the season folder before the run (under SourceRoot).</summary>
        public string SourceSeasonPath { get; set; }

        /// <summary>Unpadded legacy season folder name (for example "S1") that will be renamed to SeasonFolderName ("S01"), or null.</summary>
        public string LegacySeasonFolderName { get; set; }

        public bool FolderRenameNeeded { get; set; }
        public bool TargetSeasonExisted { get; set; }

        public List<FileChange> Files { get; set; }
        public List<SkippedFile> Skipped { get; set; }
        public List<PlanIssue> Issues { get; set; }

        /// <summary>Names of top-level folders that will be deleted (all folders except the target season folder and skipped links).</summary>
        public List<string> FoldersToDelete { get; set; }

        public int ErrorCount
        {
            get
            {
                int count = 0;
                foreach (PlanIssue issue in Issues)
                {
                    if (issue.Severity == PlanIssueSeverity.Error) count++;
                }
                return count;
            }
        }

        public int WarningCount
        {
            get
            {
                int count = 0;
                foreach (PlanIssue issue in Issues)
                {
                    if (issue.Severity == PlanIssueSeverity.Warning) count++;
                }
                return count;
            }
        }

        public bool HasErrors
        {
            get { return ErrorCount > 0; }
        }

        public bool IsValid
        {
            get { return Files.Count > 0 && ErrorCount == 0; }
        }

        public string FirstError
        {
            get
            {
                foreach (PlanIssue issue in Issues)
                {
                    if (issue.Severity == PlanIssueSeverity.Error) return issue.Message;
                }
                return null;
            }
        }
    }

    public sealed class ExecutionResult
    {
        public ExecutionResult()
        {
            RollbackErrors = new List<string>();
        }

        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Details { get; set; }
        public int FilesMoved { get; set; }
        public int DirectoriesRemoved { get; set; }
        public int PermanentlyDeletedDirectories { get; set; }
        public bool RootRenamed { get; set; }
        public bool RollbackAttempted { get; set; }
        public bool RollbackComplete { get; set; }
        public List<string> RollbackErrors { get; set; }
        public bool JournalSaved { get; set; }
        public string JournalWarning { get; set; }
        public string SourceRoot { get; set; }
        public string FinalRoot { get; set; }
        public string FinalSeasonPath { get; set; }
        public string Name { get; set; }
        public int Season { get; set; }
    }

    public sealed class UndoResult
    {
        public UndoResult()
        {
            RollbackErrors = new List<string>();
            PermanentlyDeletedFoldersNotRestored = new List<string>();
        }

        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Details { get; set; }
        public int FilesRestored { get; set; }
        public List<string> PermanentlyDeletedFoldersNotRestored { get; set; }
        public bool JournalCleared { get; set; }
        public bool RollbackAttempted { get; set; }
        public bool RollbackComplete { get; set; }
        public List<string> RollbackErrors { get; set; }
        public string SourceRoot { get; set; }
        public string FinalRoot { get; set; }
        public string Name { get; set; }
        public int Season { get; set; }
    }
}
