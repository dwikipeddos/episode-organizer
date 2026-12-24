using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EpisodeOrganizer
{
    internal static class PathUtil
    {
        public static string NormalizeInputPath(string raw)
        {
            if (raw == null) return string.Empty;
            string text = raw.Trim();
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"')
            {
                text = text.Substring(1, text.Length - 2).Trim();
            }
            if (text.Length == 0) return string.Empty;
            string full = Path.GetFullPath(text);
            return TrimTrailingSeparators(full);
        }

        public static string TrimTrailingSeparators(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return fullPath;
            string root = null;
            try { root = Path.GetPathRoot(fullPath); }
            catch (ArgumentException) { }

            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (root != null && string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath;
            }
            if (trimmed.Length == 0) return fullPath;
            // Keep "C:" from becoming a drive-relative path.
            if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed + Path.DirectorySeparatorChar;
            return trimmed;
        }

        public static bool IsSamePath(string left, string right)
        {
            if (left == null || right == null) return false;
            return string.Equals(TrimTrailingSeparators(left), TrimTrailingSeparators(right), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSameOrUnder(string path, string baseDirectory)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(baseDirectory)) return false;
            string candidate = TrimTrailingSeparators(path);
            string root = TrimTrailingSeparators(baseDirectory);
            if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        public static string GetRelativePath(string rootDirectory, string fullPath)
        {
            string root = TrimTrailingSeparators(rootDirectory);
            string candidate = TrimTrailingSeparators(fullPath);
            if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Path is not under the root directory.");
            }
            string relative = candidate.Substring(root.Length);
            return relative.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static bool IsInvalidName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name)) { error = "is empty."; return true; }
            if (name == "." || name == "..") { error = "cannot be '.' or '..'."; return true; }
            if (name.Length > 255) { error = "is longer than 255 characters."; return true; }
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
            {
                error = "cannot end with a dot or a space.";
                return true;
            }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "contains a character that Windows does not allow in a file or folder name.";
                return true;
            }
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsControl(name[i]))
                {
                    error = "contains a control character.";
                    return true;
                }
            }
            if (IsReservedDeviceName(name))
            {
                error = "is a reserved Windows device name (such as CON, PRN, AUX, NUL, COM1, or LPT1).";
                return true;
            }
            return false;
        }

        public static bool IsReservedDeviceName(string name)
        {
            string stem = name;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            stem = stem.TrimEnd(' ').ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL") return true;
            if (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)))
            {
                char digit = stem[3];
                return digit >= '1' && digit <= '9';
            }
            return false;
        }

        public static bool IsDirectoryEmpty(string directory)
        {
            return Directory.GetFileSystemEntries(directory).Length == 0;
        }

        /// <summary>
        /// Renames/moves a directory. Handles case-only renames (e.g. "abang" to "Abang"),
        /// which Directory.Move rejects on Windows because both paths compare equal.
        /// On failure the directory is left at its original path whenever possible.
        /// </summary>
        public static void MoveDirectory(string source, string destination)
        {
            source = TrimTrailingSeparators(source);
            destination = TrimTrailingSeparators(destination);
            if (string.Equals(source, destination, StringComparison.Ordinal)) return;

            bool caseOnly = string.Equals(source, destination, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly)
            {
                Directory.Move(source, destination);
                return;
            }

            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (IOException)
            {
                // Fall through to a two-step rename through a temporary sibling folder.
            }
            catch (UnauthorizedAccessException)
            {
                // Fall through to a two-step rename; the direct call can reject case-only moves.
            }

            string parent = Path.GetDirectoryName(source);
            string temporary = Path.Combine(parent, "~EpisodeOrganizer_" + Guid.NewGuid().ToString("N"));
            Directory.Move(source, temporary);
            try
            {
                Directory.Move(temporary, destination);
            }
            catch
            {
                try
                {
                    Directory.Move(temporary, source);
                }
                catch (Exception restoreError)
                {
                    throw new IOException(
                        "Could not rename the folder to its new capitalization, and could not restore it. " +
                        "The folder is currently at: " + temporary, restoreError);
                }
                throw;
            }
        }

        public static List<string> GetAncestorDirectories(string filePath, string stopAtRoot)
        {
            var result = new List<string>();
            string current = Path.GetDirectoryName(filePath);
            while (!string.IsNullOrEmpty(current) && IsSameOrUnder(current, stopAtRoot))
            {
                if (IsSamePath(current, stopAtRoot)) break;
                result.Add(current);
                string next = Path.GetDirectoryName(current);
                if (next == null || string.Equals(next, current, StringComparison.OrdinalIgnoreCase)) break;
                current = next;
            }
            return result;
        }
    }
}
