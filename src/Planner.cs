using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;

namespace EpisodeOrganizer
{
    public static class Planner
    {
        public const int MinSeason = 1;
        public const int MaxSeason = 999;

        // MAX_PATH is 260 including the terminating null character.
        private const int MaxFilePathLength = 259;
        private const int MaxDirectoryPathLength = 248;

        private static readonly Regex EpisodeRegex = new Regex(
            @"(?<![A-Za-z0-9])Episode[\s._-]*#?(?<num>\d{1,4})(?!\d)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static OrganizePlan Build(OrganizeRequest rawRequest)
        {
            var plan = new OrganizePlan();
            if (rawRequest == null)
            {
                AddError(plan, "No request was provided.");
                return plan;
            }

            string name = (rawRequest.Name ?? string.Empty).Trim();
            int season = rawRequest.Season;
            plan.Name = name;
            plan.Season = season;
            plan.SeasonFolderName = "S" + season.ToString("00", CultureInfo.InvariantCulture);
            plan.Request = new OrganizeRequest { RootPath = rawRequest.RootPath, Name = name, Season = season };

            string root;
            bool rootReady = ValidateRoot(plan, rawRequest.RootPath, out root);
            bool nameReady = ValidateName(plan, name);
            bool seasonReady = true;
            if (season < MinSeason || season > MaxSeason)
            {
                AddError(plan, "Season must be a whole number from " + MinSeason + " to " + MaxSeason + ".");
                seasonReady = false;
            }

            if (!rootReady || !nameReady || !seasonReady) return plan;

            string parent = Path.GetDirectoryName(root);
            string sourceFolderName = Path.GetFileName(root);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(sourceFolderName))
            {
                AddError(plan, "The drive root or share root cannot be organized. Select a folder inside it.");
                return plan;
            }

            string finalRoot = Path.Combine(parent, name);
            plan.SourceRoot = root;
            plan.FinalRoot = finalRoot;
            plan.Request.RootPath = root;
            plan.Request.Name = name;
            plan.Request.Season = season;

            string seasonFolderName = plan.SeasonFolderName;
            string paddedSeasonPath = Path.Combine(root, seasonFolderName);
            string unpaddedSeasonName = "S" + season.ToString(CultureInfo.InvariantCulture);
            string legacySeasonPath = unpaddedSeasonName == seasonFolderName ? paddedSeasonPath : Path.Combine(root, unpaddedSeasonName);
            string sourceSeasonPath = paddedSeasonPath;
            string sourceSeasonName = seasonFolderName;
            if (!Directory.Exists(paddedSeasonPath) && !File.Exists(paddedSeasonPath)
                && legacySeasonPath != paddedSeasonPath && Directory.Exists(legacySeasonPath))
            {
                // Accept an existing unpadded season folder (for example "S1") and rename it to "S01" during apply.
                sourceSeasonPath = legacySeasonPath;
                sourceSeasonName = unpaddedSeasonName;
                plan.LegacySeasonFolderName = unpaddedSeasonName;
            }
            else if (Directory.Exists(paddedSeasonPath) && legacySeasonPath != paddedSeasonPath && Directory.Exists(legacySeasonPath))
            {
                AddError(plan, "Both '" + seasonFolderName + "' and '" + unpaddedSeasonName + "' exist in the selected folder. Merge or rename one of them before organizing.");
            }
            string finalSeasonPath = Path.Combine(finalRoot, seasonFolderName);
            plan.SourceSeasonPath = sourceSeasonPath;
            plan.FinalSeasonPath = finalSeasonPath;

            if (finalRoot.Length > MaxDirectoryPathLength)
            {
                AddError(plan, "The renamed folder path would be too long. Shorten the series name or move the folder closer to the drive root.");
            }
            if (finalSeasonPath.Length > MaxDirectoryPathLength)
            {
                AddError(plan, "The season folder path would be too long (" + finalSeasonPath.Length + " characters). Shorten the series name or move the folder closer to the drive root.");
            }

            plan.FolderRenameNeeded = !string.Equals(sourceFolderName, name, StringComparison.Ordinal);
            if (plan.FolderRenameNeeded)
            {
                bool caseOnly = string.Equals(sourceFolderName, name, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && (Directory.Exists(finalRoot) || File.Exists(finalRoot)))
                {
                    AddError(plan, "A folder or file named '" + name + "' already exists next to the selected folder. Choose another name or resolve that conflict first.");
                }
            }

            var existingTargetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(sourceSeasonPath))
            {
                AddError(plan, "A file named '" + seasonFolderName + "' already exists in the selected folder, so the season folder cannot be created. Rename or remove that file first.");
            }
            else if (Directory.Exists(sourceSeasonPath))
            {
                plan.TargetSeasonExisted = true;
                try
                {
                    FileAttributes seasonAttributes = File.GetAttributes(sourceSeasonPath);
                    if ((seasonAttributes & FileAttributes.ReparsePoint) != 0)
                    {
                        AddError(plan, "The existing season folder '" + sourceSeasonName + "' is a symbolic link or junction. Refusing to move files into it.");
                    }
                    else
                    {
                        foreach (string entry in Directory.GetFileSystemEntries(sourceSeasonPath))
                        {
                            existingTargetNames.Add(Path.GetFileName(entry));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AddError(plan, "Could not inspect the existing season folder '" + sourceSeasonName + "': " + ex.Message);
                }
            }

            CollectFoldersToDelete(plan, root, sourceSeasonPath, legacySeasonPath);

            var seenFinalNames = new Dictionary<string, FileChange>(StringComparer.OrdinalIgnoreCase);
            ScanDirectory(root, root, sourceSeasonPath, plan, existingTargetNames, seenFinalNames);

            if (plan.Files.Count == 0 && plan.ErrorCount == 0)
            {
                AddError(plan, "No files containing 'Episode <number>' were found outside the " + seasonFolderName + " folder, so there is nothing to organize.");
            }

            return plan;
        }

        private static bool ValidateRoot(OrganizePlan plan, string rawRoot, out string root)
        {
            root = string.Empty;
            try
            {
                root = PathUtil.NormalizeInputPath(rawRoot);
            }
            catch (Exception ex)
            {
                if (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is SecurityException)
                {
                    AddError(plan, "The folder path is not valid: " + ex.Message);
                    return false;
                }
                throw;
            }

            if (root.Length == 0)
            {
                AddError(plan, "Select a folder first.");
                return false;
            }
            if (File.Exists(root))
            {
                AddError(plan, "The selected path is a file, not a folder.");
                return false;
            }
            if (!Directory.Exists(root))
            {
                AddError(plan, "The selected folder does not exist: " + root);
                return false;
            }
            try
            {
                FileAttributes attributes = File.GetAttributes(root);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    AddError(plan, "The selected folder is itself a symbolic link or junction. Select the real folder instead.");
                    return false;
                }
            }
            catch (Exception ex)
            {
                AddError(plan, "Could not inspect the selected folder: " + ex.Message);
                return false;
            }

            if (PathUtil.IsSamePath(root, Path.GetPathRoot(root)))
            {
                AddError(plan, "The drive root or share root cannot be organized. Select a folder inside it.");
                return false;
            }

            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            int before = plan.ErrorCount;
            RejectUnder(plan, root, windows, "For safety, folders inside the Windows folder cannot be organized.");
            RejectUnder(plan, root, programFiles, "For safety, folders inside Program Files cannot be organized.");
            RejectUnder(plan, root, programFilesX86, "For safety, folders inside Program Files (x86) cannot be organized.");
            RejectUnder(plan, root, programData, "For safety, folders inside ProgramData cannot be organized.");

            if (!string.IsNullOrEmpty(profile))
            {
                string profileFull = SafeNormalize(profile);
                if (profileFull.Length > 0 && PathUtil.IsSamePath(root, profileFull))
                {
                    AddError(plan, "Choose a folder inside your user profile, not the user profile folder itself.");
                }
                string usersFolder = Path.GetDirectoryName(profileFull);
                if (!string.IsNullOrEmpty(usersFolder) && PathUtil.IsSamePath(root, usersFolder))
                {
                    AddError(plan, "Choose a folder inside your user profile, not the Users folder itself.");
                }
            }
            RejectExact(plan, root, appData, "For safety, the Application Data folder itself cannot be organized. Select a folder inside it.");
            RejectExact(plan, root, localAppData, "For safety, the Local Application Data folder itself cannot be organized. Select a folder inside it.");

            return plan.ErrorCount == before;
        }

        private static void RejectUnder(OrganizePlan plan, string root, string protectedDirectory, string message)
        {
            if (string.IsNullOrEmpty(protectedDirectory)) return;
            string protectedFull = SafeNormalize(protectedDirectory);
            if (protectedFull.Length == 0) return;
            if (PathUtil.IsSameOrUnder(root, protectedFull)) AddError(plan, message);
        }

        private static void RejectExact(OrganizePlan plan, string root, string protectedDirectory, string message)
        {
            if (string.IsNullOrEmpty(protectedDirectory)) return;
            string protectedFull = SafeNormalize(protectedDirectory);
            if (protectedFull.Length == 0) return;
            if (PathUtil.IsSamePath(root, protectedFull)) AddError(plan, message);
        }

        private static string SafeNormalize(string path)
        {
            try { return PathUtil.NormalizeInputPath(path); }
            catch (Exception) { return string.Empty; }
        }

        private static void CollectFoldersToDelete(OrganizePlan plan, string root, string sourceSeasonPath, string legacySeasonPath)
        {
            string[] subDirectories;
            try
            {
                subDirectories = Directory.GetDirectories(root);
            }
            catch (Exception)
            {
                // ScanDirectory reports folders that cannot be read.
                return;
            }

            Array.Sort(subDirectories, StringComparer.OrdinalIgnoreCase);
            foreach (string subDirectory in subDirectories)
            {
                if (PathUtil.IsSamePath(subDirectory, sourceSeasonPath)) continue;
                if (PathUtil.IsSamePath(subDirectory, legacySeasonPath)) continue;
                try
                {
                    FileAttributes attributes = File.GetAttributes(subDirectory);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception)
                {
                    continue;
                }

                // The executor never deletes a tree that contains a link, because that could remove
                // or partially delete data the user did not intend to touch. Keep the preview honest.
                bool unreadable = false;
                bool containsLink = TreeContainsLink(subDirectory, ref unreadable);
                if (unreadable) continue;
                if (containsLink)
                {
                    AddWarning(plan, "Folder '" + Path.GetFileName(subDirectory) + "' contains a symbolic link or junction and will not be deleted.");
                    continue;
                }
                plan.FoldersToDelete.Add(Path.GetFileName(subDirectory));
            }
        }

        private static bool TreeContainsLink(string directory, ref bool unreadable)
        {
            try
            {
                foreach (string file in Directory.GetFiles(directory))
                {
                    FileAttributes fileAttributes = File.GetAttributes(file);
                    if ((fileAttributes & FileAttributes.ReparsePoint) != 0) return true;
                }
                foreach (string subDirectory in Directory.GetDirectories(directory))
                {
                    FileAttributes attributes = File.GetAttributes(subDirectory);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
                    if (TreeContainsLink(subDirectory, ref unreadable)) return true;
                }
                return false;
            }
            catch (Exception)
            {
                unreadable = true;
                return true;
            }
        }

        private static bool ValidateName(OrganizePlan plan, string name)
        {
            if (name.Length == 0)
            {
                AddError(plan, "Enter a series name.");
                return false;
            }
            string error;
            if (PathUtil.IsInvalidName(name, out error))
            {
                AddError(plan, "The series name " + error);
                return false;
            }
            return true;
        }

        private static void ScanDirectory(
            string directory,
            string root,
            string excludedSeasonDirectory,
            OrganizePlan plan,
            HashSet<string> existingTargetNames,
            Dictionary<string, FileChange> seenFinalNames)
        {
            string[] subDirectories;
            string[] files;
            try
            {
                subDirectories = Directory.GetDirectories(directory);
                files = Directory.GetFiles(directory);
            }
            catch (Exception ex)
            {
                AddError(plan, "Could not read folder '" + SafeRelative(root, directory) + "': " + ex.Message);
                return;
            }

            Array.Sort(subDirectories, StringComparer.OrdinalIgnoreCase);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string subDirectory in subDirectories)
            {
                // Never scan the season folder we are collecting files into.
                if (PathUtil.IsSamePath(subDirectory, excludedSeasonDirectory)) continue;

                try
                {
                    FileAttributes attributes = File.GetAttributes(subDirectory);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        AddWarning(plan, "Skipped symbolic link or junction (not followed): " + SafeRelative(root, subDirectory));
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    AddError(plan, "Could not inspect folder '" + SafeRelative(root, subDirectory) + "': " + ex.Message);
                    continue;
                }

                ScanDirectory(subDirectory, root, excludedSeasonDirectory, plan, existingTargetNames, seenFinalNames);
            }

            foreach (string file in files)
            {
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(file);
                }
                catch (Exception ex)
                {
                    AddError(plan, "Could not inspect file '" + SafeRelative(root, file) + "': " + ex.Message);
                    continue;
                }

                string relative = PathUtil.GetRelativePath(root, file);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    plan.Skipped.Add(new SkippedFile { RelativePath = relative, Reason = "Symbolic link (not followed)." });
                    continue;
                }
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    plan.Skipped.Add(new SkippedFile { RelativePath = relative, Reason = "Hidden or system file." });
                    continue;
                }

                ProcessFile(file, relative, plan, existingTargetNames, seenFinalNames);
            }
        }

        private static void ProcessFile(
            string filePath,
            string relativePath,
            OrganizePlan plan,
            HashSet<string> existingTargetNames,
            Dictionary<string, FileChange> seenFinalNames)
        {
            string originalName = Path.GetFileName(filePath);
            string baseName = Path.GetFileNameWithoutExtension(originalName);
            string extension = Path.GetExtension(originalName);

            MatchCollection matches = EpisodeRegex.Matches(baseName);
            if (matches.Count == 0)
            {
                plan.Skipped.Add(new SkippedFile
                {
                    RelativePath = relativePath,
                    Reason = "Does not contain 'Episode <number>'."
                });
                return;
            }
            if (matches.Count > 1)
            {
                plan.Skipped.Add(new SkippedFile
                {
                    RelativePath = relativePath,
                    Reason = "Contains more than one 'Episode <number>' pattern; rename it manually."
                });
                return;
            }

            Match match = matches[0];
            int episode;
            if (!int.TryParse(match.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out episode))
            {
                plan.Skipped.Add(new SkippedFile
                {
                    RelativePath = relativePath,
                    Reason = "The episode number could not be read."
                });
                return;
            }

            string suffix = FormatSuffix(baseName.Substring(match.Index + match.Length));
            string finalBase = plan.Name
                + " " + plan.SeasonFolderName
                + "E" + episode.ToString("00", CultureInfo.InvariantCulture)
                + suffix;
            finalBase = finalBase.TrimEnd(' ', '.');
            if (finalBase.Length == 0)
            {
                AddError(plan, "Could not build a new name for '" + relativePath + "'.");
                return;
            }

            string finalName = finalBase + extension;
            string nameError = null;
            if (finalName.Length > 255 || PathUtil.IsInvalidName(finalName, out nameError))
            {
                AddError(plan, "The new name for '" + relativePath + "' is not valid: " + (nameError ?? "it is too long."));
                return;
            }

            string finalPath = Path.Combine(plan.FinalSeasonPath, finalName);
            if (finalPath.Length > MaxFilePathLength)
            {
                AddError(plan, "The new path for '" + relativePath + "' would be too long (" + finalPath.Length + " characters). Shorten the series name or move the folder closer to the drive root.");
                return;
            }

            var change = new FileChange
            {
                OriginalPath = filePath,
                FinalPath = finalPath,
                OriginalRelativePath = relativePath,
                FinalRelativePath = Path.Combine(plan.SeasonFolderName, finalName),
                OriginalName = originalName,
                FinalName = finalName,
                Episode = episode
            };

            if (seenFinalNames.ContainsKey(finalName))
            {
                AddError(plan, "Two files would get the same name '" + finalName + "': '" + seenFinalNames[finalName].OriginalRelativePath + "' and '" + relativePath + "'.");
            }
            else
            {
                seenFinalNames[finalName] = change;
            }

            if (existingTargetNames.Contains(finalName))
            {
                AddError(plan, "The season folder already contains a file or folder named '" + finalName + "'. Resolve that conflict first.");
            }

            plan.Files.Add(change);
        }

        private static string FormatSuffix(string rawSuffix)
        {
            string suffix = (rawSuffix ?? string.Empty).TrimStart();
            if (suffix.Length == 0) return string.Empty;
            char first = suffix[0];
            if (first == '.' || first == '_') return suffix;
            if (first == '-' || first == '\u2013' || first == '\u2014') return " " + suffix;
            if (first == '(' || first == '[' || first == '{' || first == '#') return " " + suffix;
            if (char.IsLetterOrDigit(first)) return " - " + suffix;
            return " " + suffix;
        }

        private static string SafeRelative(string root, string path)
        {
            try { return PathUtil.GetRelativePath(root, path); }
            catch (Exception) { return path; }
        }

        private static void AddError(OrganizePlan plan, string message)
        {
            plan.Issues.Add(new PlanIssue { Severity = PlanIssueSeverity.Error, Message = message });
        }

        private static void AddWarning(OrganizePlan plan, string message)
        {
            plan.Issues.Add(new PlanIssue { Severity = PlanIssueSeverity.Warning, Message = message });
        }
    }
}
