using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace EpisodeOrganizer
{
    public sealed class JournalFile
    {
        public string OriginalPath { get; set; }
        public string FinalPath { get; set; }
    }

    public sealed class RunJournal
    {
        public string SourceRoot { get; set; }
        public string FinalRoot { get; set; }
        public string Name { get; set; }
        public int Season { get; set; }
        public string SeasonFolderName { get; set; }

        /// <summary>Original unpadded season folder name (for example "S1") when the run renamed it to SeasonFolderName ("S01").</summary>
        public string SeasonFolderRenamedFrom { get; set; }

        public bool RootRenamed { get; set; }
        public bool SeasonFolderCreated { get; set; }
        public DateTime CompletedUtc { get; set; }
        public List<JournalFile> Files { get; set; }
        public List<string> RemovedDirectories { get; set; }

        /// <summary>Relative paths (under FinalRoot) of non-empty folders that were deleted with their contents and cannot be restored by undo.</summary>
        public List<string> DeletedRelativeDirectories { get; set; }

        public RunJournal()
        {
            Files = new List<JournalFile>();
            RemovedDirectories = new List<string>();
            DeletedRelativeDirectories = new List<string>();
        }
    }

    public static class JournalStore
    {
        public static string DefaultJournalPath
        {
            get
            {
                string baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(baseDirectory))
                {
                    baseDirectory = Path.Combine(Path.GetTempPath(), "EpisodeOrganizer");
                }
                else
                {
                    baseDirectory = Path.Combine(baseDirectory, "EpisodeOrganizer");
                }
                return Path.Combine(baseDirectory, "last-run.xml");
            }
        }

        public static bool TryLoad(string path, out RunJournal journal)
        {
            journal = null;
            try
            {
                journal = Load(path);
                return journal != null;
            }
            catch (Exception)
            {
                journal = null;
                return false;
            }
        }

        /// <summary>Returns null when the journal file does not exist.</summary>
        public static RunJournal Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            var document = new XmlDocument();
            document.XmlResolver = null;
            document.Load(path);

            XmlElement root = document.DocumentElement;
            if (root == null || root.Name != "RunJournal") throw new InvalidDataException("The undo record is not valid.");

            XmlAttribute versionAttribute = root.Attributes["version"];
            if (versionAttribute != null && versionAttribute.Value != "1")
            {
                throw new InvalidDataException("The undo record was written by an unsupported version.");
            }

            var journal = new RunJournal();
            journal.SourceRoot = RequiredText(root, "SourceRoot");
            journal.FinalRoot = RequiredText(root, "FinalRoot");
            journal.Name = RequiredText(root, "Name");
            journal.Season = RequiredInt(root, "Season");
            journal.SeasonFolderName = RequiredText(root, "SeasonFolderName");
            string renamedFrom = OptionalText(root, "SeasonFolderRenamedFrom");
            if (!string.IsNullOrEmpty(renamedFrom)) journal.SeasonFolderRenamedFrom = renamedFrom;
            journal.RootRenamed = RequiredBool(root, "RootRenamed");
            journal.SeasonFolderCreated = RequiredBool(root, "SeasonFolderCreated");

            string completed = OptionalText(root, "CompletedUtc");
            DateTime completedUtc;
            if (!string.IsNullOrEmpty(completed) && DateTime.TryParse(completed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out completedUtc))
            {
                journal.CompletedUtc = completedUtc;
            }

            XmlNode filesNode = root.SelectSingleNode("Files");
            if (filesNode == null) throw new InvalidDataException("The undo record does not contain a file list.");
            foreach (XmlNode node in filesNode.SelectNodes("File"))
            {
                string original = OptionalText(node, "OriginalPath");
                string final = OptionalText(node, "FinalPath");
                if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(final))
                {
                    throw new InvalidDataException("The undo record contains an incomplete file entry.");
                }
                journal.Files.Add(new JournalFile { OriginalPath = original, FinalPath = final });
            }

            XmlNode removedNode = root.SelectSingleNode("RemovedDirectories");
            if (removedNode != null)
            {
                foreach (XmlNode node in removedNode.SelectNodes("Directory"))
                {
                    if (!string.IsNullOrEmpty(node.InnerText)) journal.RemovedDirectories.Add(node.InnerText);
                }
            }

            XmlNode deletedNode = root.SelectSingleNode("DeletedDirectories");
            if (deletedNode != null)
            {
                foreach (XmlNode node in deletedNode.SelectNodes("Directory"))
                {
                    if (!string.IsNullOrEmpty(node.InnerText)) journal.DeletedRelativeDirectories.Add(node.InnerText);
                }
            }

            if (journal.Files.Count == 0) throw new InvalidDataException("The undo record does not contain any files.");
            return journal;
        }

        public static void Save(RunJournal journal, string path)
        {
            if (journal == null) throw new ArgumentNullException("journal");
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("A journal path is required.", "path");

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var settings = new XmlWriterSettings();
                settings.Indent = true;
                settings.Encoding = new UTF8Encoding(false);
                settings.CloseOutput = true;

                using (XmlWriter writer = XmlWriter.Create(temporaryPath, settings))
                {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("RunJournal");
                    writer.WriteAttributeString("version", "1");
                    writer.WriteElementString("CompletedUtc", journal.CompletedUtc.ToString("o", CultureInfo.InvariantCulture));
                    writer.WriteElementString("SourceRoot", journal.SourceRoot ?? string.Empty);
                    writer.WriteElementString("FinalRoot", journal.FinalRoot ?? string.Empty);
                    writer.WriteElementString("Name", journal.Name ?? string.Empty);
                    writer.WriteElementString("Season", journal.Season.ToString(CultureInfo.InvariantCulture));
                    writer.WriteElementString("SeasonFolderName", journal.SeasonFolderName ?? string.Empty);
                    if (!string.IsNullOrEmpty(journal.SeasonFolderRenamedFrom))
                    {
                        writer.WriteElementString("SeasonFolderRenamedFrom", journal.SeasonFolderRenamedFrom);
                    }
                    writer.WriteElementString("RootRenamed", journal.RootRenamed ? "true" : "false");
                    writer.WriteElementString("SeasonFolderCreated", journal.SeasonFolderCreated ? "true" : "false");

                    writer.WriteStartElement("Files");
                    foreach (JournalFile file in journal.Files)
                    {
                        writer.WriteStartElement("File");
                        writer.WriteElementString("OriginalPath", file.OriginalPath ?? string.Empty);
                        writer.WriteElementString("FinalPath", file.FinalPath ?? string.Empty);
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();

                    writer.WriteStartElement("RemovedDirectories");
                    foreach (string removedDirectory in journal.RemovedDirectories)
                    {
                        writer.WriteElementString("Directory", removedDirectory ?? string.Empty);
                    }
                    writer.WriteEndElement();

                    writer.WriteStartElement("DeletedDirectories");
                    foreach (string deletedDirectory in journal.DeletedRelativeDirectories)
                    {
                        writer.WriteElementString("Directory", deletedDirectory ?? string.Empty);
                    }
                    writer.WriteEndElement();

                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }

                if (File.Exists(path)) File.Delete(path);
                File.Move(temporaryPath, path);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
                catch (Exception)
                {
                    // Best-effort cleanup of the temporary journal.
                }
            }
        }

        public static void Delete(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
        }

        private static string RequiredText(XmlNode parent, string name)
        {
            string value = OptionalText(parent, name);
            if (string.IsNullOrEmpty(value)) throw new InvalidDataException("The undo record is missing '" + name + "'.");
            return value;
        }

        private static string OptionalText(XmlNode parent, string name)
        {
            XmlNode node = parent.SelectSingleNode(name);
            return node == null ? null : node.InnerText;
        }

        private static int RequiredInt(XmlNode parent, string name)
        {
            string text = RequiredText(parent, name);
            int value;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                throw new InvalidDataException("The undo record contains an invalid '" + name + "' value.");
            }
            return value;
        }

        private static bool RequiredBool(XmlNode parent, string name)
        {
            string text = RequiredText(parent, name);
            bool value;
            if (!bool.TryParse(text, out value))
            {
                throw new InvalidDataException("The undo record contains an invalid '" + name + "' value.");
            }
            return value;
        }
    }
}
