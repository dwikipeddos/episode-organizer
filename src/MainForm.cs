using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EpisodeOrganizer
{
    public sealed class MainForm : Form
    {
        private static readonly Color TextColor = Color.FromArgb(31, 41, 55);
        private static readonly Color MutedColor = Color.FromArgb(100, 116, 139);
        private static readonly Color ErrorColor = Color.FromArgb(185, 28, 28);
        private static readonly Color ReadyColor = Color.FromArgb(21, 128, 61);
        private static readonly Color WarningColor = Color.FromArgb(180, 83, 9);

        private readonly TextBox _folderBox = new TextBox();
        private readonly TextBox _nameBox = new TextBox();
        private readonly NumericUpDown _seasonBox = new NumericUpDown();
        private readonly Button _browseButton = new Button();
        private readonly Button _applyButton = new Button();
        private readonly Button _undoButton = new Button();
        private readonly DataGridView _previewGrid = new DataGridView();
        private readonly RichTextBox _detailsBox = new RichTextBox();
        private readonly Timer _previewTimer = new Timer();
        private readonly Executor _executor = new Executor();

        private Font _detailBoldFont;
        private Font _detailRegularFont;
        private int _previewVersion;
        private bool _busy;
        private bool _suppressPreview;
        private bool _undoAvailable;
        private OrganizePlan _currentPlan;

        public MainForm()
        {
            BuildUi();

            _detailRegularFont = new Font(Font, FontStyle.Regular);
            _detailBoldFont = new Font(Font, FontStyle.Bold);
            _previewGrid.ColumnHeadersDefaultCellStyle.Font = _detailBoldFont;
            _detailsBox.Font = _detailRegularFont;
            _applyButton.Font = _detailBoldFont;

            _previewTimer.Interval = 350;
            _previewTimer.Tick += PreviewTimer_Tick;

            _suppressPreview = true;
            _seasonBox.Value = 1;
            _suppressPreview = false;

            _folderBox.TextChanged += InputChanged;
            _nameBox.TextChanged += InputChanged;
            _seasonBox.ValueChanged += InputChanged;
            _browseButton.Click += BrowseButton_Click;
            _applyButton.Click += ApplyButton_Click;
            _undoButton.Click += UndoButton_Click;
            FormClosing += MainForm_FormClosing;

            RunJournal ignored;
            _undoAvailable = JournalStore.TryLoad(_executor.JournalPath, out ignored);
            UpdateButtonStates();
            ShowWelcomeDetails();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_detailBoldFont != null) _detailBoldFont.Dispose();
                if (_detailRegularFont != null) _detailRegularFont.Dispose();
                _previewTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildUi()
        {
            SuspendLayout();

            Text = "Episode Organizer";
            Font = new Font("Segoe UI", 9.75F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1040, 720);
            MinimumSize = new Size(900, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(241, 245, 249);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.Padding = new Padding(18, 12, 18, 12);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 148F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 214F));

            // ---------- Input area ----------
            var top = new TableLayoutPanel();
            top.Dock = DockStyle.Fill;
            top.Margin = new Padding(0);
            top.Padding = new Padding(0);
            top.ColumnCount = 4;
            top.RowCount = 4;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var titleLabel = new Label();
            titleLabel.Text = "Episode Organizer";
            titleLabel.AutoSize = true;
            titleLabel.Font = new Font("Segoe UI", 16F, FontStyle.Bold, GraphicsUnit.Point);
            titleLabel.ForeColor = Color.FromArgb(15, 23, 42);
            titleLabel.Margin = new Padding(0, 0, 0, 0);
            top.Controls.Add(titleLabel, 0, 0);
            top.SetColumnSpan(titleLabel, 4);

            var subtitleLabel = new Label();
            subtitleLabel.Text = "Rename the folder to the series name, rename each episode, and collect them in a season folder.";
            subtitleLabel.AutoSize = true;
            subtitleLabel.ForeColor = Color.FromArgb(71, 85, 105);
            subtitleLabel.Margin = new Padding(1, 2, 0, 4);
            top.Controls.Add(subtitleLabel, 0, 1);
            top.SetColumnSpan(subtitleLabel, 4);

            var folderLabel = MakeLabel("Folder:");
            folderLabel.Margin = new Padding(0, 14, 10, 4);
            top.Controls.Add(folderLabel, 0, 2);

            _folderBox.Dock = DockStyle.Fill;
            _folderBox.Margin = new Padding(0, 11, 10, 4);
            _folderBox.BorderStyle = BorderStyle.FixedSingle;
            top.Controls.Add(_folderBox, 1, 2);
            top.SetColumnSpan(_folderBox, 2);

            _browseButton.Text = "Browse...";
            _browseButton.AutoSize = false;
            _browseButton.Width = 92;
            _browseButton.Height = 28;
            _browseButton.Margin = new Padding(0, 10, 0, 4);
            _browseButton.Anchor = AnchorStyles.Left;
            top.Controls.Add(_browseButton, 3, 2);

            var nameLabel = MakeLabel("Series name:");
            nameLabel.Margin = new Padding(0, 14, 10, 4);
            top.Controls.Add(nameLabel, 0, 3);

            _nameBox.Dock = DockStyle.Fill;
            _nameBox.Margin = new Padding(0, 11, 10, 4);
            _nameBox.BorderStyle = BorderStyle.FixedSingle;
            top.Controls.Add(_nameBox, 1, 3);

            var seasonLabel = MakeLabel("Season:");
            seasonLabel.Margin = new Padding(16, 14, 8, 4);
            top.Controls.Add(seasonLabel, 2, 3);

            _seasonBox.Minimum = Planner.MinSeason;
            _seasonBox.Maximum = Planner.MaxSeason;
            _seasonBox.Width = 84;
            _seasonBox.TextAlign = HorizontalAlignment.Right;
            _seasonBox.Margin = new Padding(0, 11, 0, 4);
            _seasonBox.Anchor = AnchorStyles.Left;
            top.Controls.Add(_seasonBox, 3, 3);

            // ---------- Preview grid ----------
            _previewGrid.Dock = DockStyle.Fill;
            _previewGrid.Margin = new Padding(0, 8, 0, 8);
            _previewGrid.ReadOnly = true;
            _previewGrid.AllowUserToAddRows = false;
            _previewGrid.AllowUserToDeleteRows = false;
            _previewGrid.AllowUserToResizeRows = false;
            _previewGrid.AllowUserToOrderColumns = false;
            _previewGrid.RowHeadersVisible = false;
            _previewGrid.MultiSelect = false;
            _previewGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _previewGrid.BackgroundColor = Color.White;
            _previewGrid.BorderStyle = BorderStyle.FixedSingle;
            _previewGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _previewGrid.GridColor = Color.FromArgb(226, 232, 240);
            _previewGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _previewGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _previewGrid.ColumnHeadersHeight = 34;
            _previewGrid.RowTemplate.Height = 28;
            _previewGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _previewGrid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 234, 254);
            _previewGrid.DefaultCellStyle.SelectionForeColor = TextColor;
            _previewGrid.DefaultCellStyle.ForeColor = TextColor;
            _previewGrid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(241, 245, 249);
            _previewGrid.ColumnHeadersDefaultCellStyle.ForeColor = TextColor;
            _previewGrid.EnableHeadersVisualStyles = false;

            var actionColumn = new DataGridViewTextBoxColumn();
            actionColumn.Name = "Action";
            actionColumn.HeaderText = "Action";
            actionColumn.ReadOnly = true;
            actionColumn.FillWeight = 17F;
            actionColumn.MinimumWidth = 100;
            actionColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

            var currentColumn = new DataGridViewTextBoxColumn();
            currentColumn.Name = "Current";
            currentColumn.HeaderText = "Current location (inside selected folder)";
            currentColumn.ReadOnly = true;
            currentColumn.FillWeight = 41.5F;
            currentColumn.MinimumWidth = 180;
            currentColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

            var newColumn = new DataGridViewTextBoxColumn();
            newColumn.Name = "New";
            newColumn.HeaderText = "New location (inside renamed folder)";
            newColumn.ReadOnly = true;
            newColumn.FillWeight = 41.5F;
            newColumn.MinimumWidth = 180;
            newColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

            _previewGrid.Columns.Add(actionColumn);
            _previewGrid.Columns.Add(currentColumn);
            _previewGrid.Columns.Add(newColumn);

            // ---------- Details and buttons ----------
            var bottom = new TableLayoutPanel();
            bottom.Dock = DockStyle.Fill;
            bottom.Margin = new Padding(0);
            bottom.Padding = new Padding(0);
            bottom.ColumnCount = 1;
            bottom.RowCount = 2;
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

            _detailsBox.Dock = DockStyle.Fill;
            _detailsBox.Margin = new Padding(0, 0, 0, 8);
            _detailsBox.ReadOnly = true;
            _detailsBox.BorderStyle = BorderStyle.FixedSingle;
            _detailsBox.BackColor = Color.FromArgb(248, 250, 252);
            _detailsBox.ForeColor = TextColor;
            _detailsBox.DetectUrls = false;
            _detailsBox.WordWrap = true;
            _detailsBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            bottom.Controls.Add(_detailsBox, 0, 0);

            var buttonBar = new FlowLayoutPanel();
            buttonBar.Dock = DockStyle.Fill;
            buttonBar.FlowDirection = FlowDirection.RightToLeft;
            buttonBar.WrapContents = false;
            buttonBar.Margin = new Padding(0);
            buttonBar.Padding = new Padding(0);
            buttonBar.BackColor = Color.Transparent;

            _applyButton.Text = "Apply Changes";
            _applyButton.AutoSize = false;
            _applyButton.Width = 150;
            _applyButton.Height = 36;
            _applyButton.FlatStyle = FlatStyle.Flat;
            _applyButton.FlatAppearance.BorderSize = 0;
            _applyButton.BackColor = Color.FromArgb(37, 99, 235);
            _applyButton.ForeColor = Color.White;
            _applyButton.Margin = new Padding(8, 0, 0, 0);
            _applyButton.Cursor = Cursors.Hand;
            buttonBar.Controls.Add(_applyButton);

            _undoButton.Text = "Undo Last Run";
            _undoButton.AutoSize = false;
            _undoButton.Width = 142;
            _undoButton.Height = 36;
            _undoButton.FlatStyle = FlatStyle.Flat;
            _undoButton.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            _undoButton.BackColor = Color.White;
            _undoButton.ForeColor = TextColor;
            _undoButton.Margin = new Padding(8, 0, 0, 0);
            _undoButton.Cursor = Cursors.Hand;
            buttonBar.Controls.Add(_undoButton);

            bottom.Controls.Add(buttonBar, 0, 1);

            root.Controls.Add(top, 0, 0);
            root.Controls.Add(_previewGrid, 0, 1);
            root.Controls.Add(bottom, 0, 2);
            Controls.Add(root);

            ResumeLayout(true);
        }

        private static Label MakeLabel(string text)
        {
            var label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            label.ForeColor = TextColor;
            return label;
        }

        private void InputChanged(object sender, EventArgs e)
        {
            RequestPreview();
        }

        private void RequestPreview()
        {
            if (_suppressPreview || _busy) return;

            _previewVersion++;
            _currentPlan = null;
            _previewTimer.Stop();
            _previewTimer.Start();

            _previewGrid.Rows.Clear();
            _applyButton.Enabled = false;
            ClearDetails();
            AppendDetailLine("Checking folder...", MutedColor, false);
        }

        private async void PreviewTimer_Tick(object sender, EventArgs e)
        {
            _previewTimer.Stop();
            if (_busy) return;
            await RefreshPreviewAsync();
        }

        private async Task RefreshPreviewAsync()
        {
            int version = _previewVersion;
            var request = new OrganizeRequest();
            request.RootPath = _folderBox.Text;
            request.Name = _nameBox.Text;
            request.Season = (int)_seasonBox.Value;

            _previewGrid.Rows.Clear();
            _applyButton.Enabled = false;
            ClearDetails();
            AppendDetailLine("Checking folder...", MutedColor, false);

            OrganizePlan plan = null;
            string unexpectedError = null;
            try
            {
                plan = await Task.Run(() => Planner.Build(request));
            }
            catch (Exception ex)
            {
                unexpectedError = ex.Message;
            }

            if (IsDisposed || Disposing || version != _previewVersion || _busy) return;

            if (unexpectedError != null)
            {
                _currentPlan = null;
                _previewGrid.Rows.Clear();
                ClearDetails();
                AppendDetailLine("The folder could not be checked.", ErrorColor, true);
                AppendDetailLine(unexpectedError, ErrorColor, false);
                UpdateButtonStates();
                return;
            }

            _currentPlan = plan;
            RenderPlan(plan);
            UpdateButtonStates();
        }

        private void RenderPlan(OrganizePlan plan)
        {
            _previewGrid.Rows.Clear();
            ClearDetails();

            if (!string.IsNullOrEmpty(plan.SourceRoot) && plan.FolderRenameNeeded && !string.IsNullOrEmpty(plan.Name))
            {
                string currentFolderName = Path.GetFileName(plan.SourceRoot);
                int rowIndex = _previewGrid.Rows.Add("Rename folder", currentFolderName, plan.Name);
                _previewGrid.Rows[rowIndex].Cells[1].ToolTipText = plan.SourceRoot;
                _previewGrid.Rows[rowIndex].Cells[2].ToolTipText = plan.FinalRoot;
            }

            if (!string.IsNullOrEmpty(plan.SourceRoot) && !string.IsNullOrEmpty(plan.LegacySeasonFolderName) && !string.IsNullOrEmpty(plan.SeasonFolderName))
            {
                int seasonRow = _previewGrid.Rows.Add("Rename season folder", plan.LegacySeasonFolderName, plan.SeasonFolderName);
                _previewGrid.Rows[seasonRow].Cells[1].ToolTipText = Path.Combine(plan.SourceRoot, plan.LegacySeasonFolderName);
                _previewGrid.Rows[seasonRow].Cells[2].ToolTipText = Path.Combine(plan.FinalRoot, plan.SeasonFolderName);
            }

            if (!string.IsNullOrEmpty(plan.SourceRoot))
            {
                foreach (string folder in plan.FoldersToDelete)
                {
                    int rowIndex = _previewGrid.Rows.Add("Delete folder", folder, "(deleted with all contents)");
                    _previewGrid.Rows[rowIndex].Cells[1].ToolTipText = Path.Combine(plan.SourceRoot, folder);
                    _previewGrid.Rows[rowIndex].Cells[2].ToolTipText = "Permanently deleted, including any files inside it.";
                }
            }

            foreach (FileChange change in plan.Files)
            {
                int rowIndex = _previewGrid.Rows.Add("Rename + move", change.OriginalRelativePath, change.FinalRelativePath);
                _previewGrid.Rows[rowIndex].Cells[1].ToolTipText = change.OriginalPath;
                _previewGrid.Rows[rowIndex].Cells[2].ToolTipText = change.FinalPath;
            }
            if (_previewGrid.Rows.Count > 0) _previewGrid.ClearSelection();

            if (!plan.IsValid)
            {
                AppendDetailLine("Not ready - nothing can be applied yet.", ErrorColor, true);
            }
            else
            {
                AppendDetailLine("Ready to apply. Review the preview, then click Apply Changes.", ReadyColor, true);
            }

            if (!string.IsNullOrEmpty(plan.SourceRoot))
            {
                if (plan.FolderRenameNeeded && !string.IsNullOrEmpty(plan.FinalRoot))
                {
                    AppendDetailLine("Folder: " + plan.SourceRoot, TextColor, false);
                    AppendDetailLine("     -> " + plan.FinalRoot, TextColor, false);
                }
                else
                {
                    AppendDetailLine("Folder: " + plan.SourceRoot + "  (name stays the same)", TextColor, false);
                }
            }
            if (!string.IsNullOrEmpty(plan.FinalSeasonPath))
            {
                string seasonNote;
                if (!plan.TargetSeasonExisted) seasonNote = "  (will be created)";
                else if (!string.IsNullOrEmpty(plan.LegacySeasonFolderName)) seasonNote = "  (existing '" + plan.LegacySeasonFolderName + "' will be renamed to '" + plan.SeasonFolderName + "'; new files are added)";
                else seasonNote = "  (already exists; new files are added)";
                AppendDetailLine("Season folder: " + plan.FinalSeasonPath + seasonNote, TextColor, false);
            }
            AppendDetailLine(
                plan.Files.Count + " file(s) will be renamed and moved into " + plan.SeasonFolderName + ".",
                TextColor,
                false);

            var keptSkipped = new List<SkippedFile>();
            var deletedSkipped = new List<SkippedFile>();
            foreach (SkippedFile skipped in plan.Skipped)
            {
                if (IsInsideFolderToDelete(plan, skipped.RelativePath)) deletedSkipped.Add(skipped);
                else keptSkipped.Add(skipped);
            }

            if (!string.IsNullOrEmpty(plan.SeasonFolderName))
            {
                if (plan.FoldersToDelete.Count > 0)
                {
                    AppendDetailLine(
                        "DELETED: every folder except '" + plan.SeasonFolderName + "' and everything inside those folders (" + plan.FoldersToDelete.Count + " top-level folder(s)).",
                        WarningColor,
                        false);
                }
                else
                {
                    AppendDetailLine("No other folders will be deleted.", MutedColor, false);
                }
            }
            if (keptSkipped.Count > 0)
            {
                AppendDetailLine(keptSkipped.Count + " unmatched or skipped file(s) outside those folders will be left where they are.", MutedColor, false);
            }
            if (deletedSkipped.Count > 0)
            {
                AppendDetailLine(deletedSkipped.Count + " unmatched file(s) inside folders that will be deleted will be deleted with those folders.", WarningColor, false);
            }

            foreach (PlanIssue issue in plan.Issues)
            {
                if (issue.Severity == PlanIssueSeverity.Error)
                {
                    AppendDetailLine("ERROR: " + issue.Message, ErrorColor, false);
                }
            }
            foreach (PlanIssue issue in plan.Issues)
            {
                if (issue.Severity == PlanIssueSeverity.Warning)
                {
                    AppendDetailLine("Warning: " + issue.Message, WarningColor, false);
                }
            }

            if (keptSkipped.Count > 0)
            {
                AppendDetailLine(string.Empty, TextColor, false);
                AppendDetailLine("Skipped files (left where they are):", MutedColor, true);
                int shown = Math.Min(keptSkipped.Count, 20);
                for (int i = 0; i < shown; i++)
                {
                    SkippedFile skipped = keptSkipped[i];
                    AppendDetailLine("  - " + skipped.RelativePath + "  (" + skipped.Reason + ")", MutedColor, false);
                }
                if (keptSkipped.Count > shown)
                {
                    AppendDetailLine("  ... and " + (keptSkipped.Count - shown) + " more skipped file(s).", MutedColor, false);
                }
            }
            if (deletedSkipped.Count > 0)
            {
                AppendDetailLine(string.Empty, TextColor, false);
                AppendDetailLine("Unmatched files inside folders that will be deleted (deleted with those folders):", WarningColor, true);
                int shown = Math.Min(deletedSkipped.Count, 20);
                for (int i = 0; i < shown; i++)
                {
                    SkippedFile skipped = deletedSkipped[i];
                    AppendDetailLine("  - " + skipped.RelativePath + "  (" + skipped.Reason + ")", WarningColor, false);
                }
                if (deletedSkipped.Count > shown)
                {
                    AppendDetailLine("  ... and " + (deletedSkipped.Count - shown) + " more unmatched file(s).", WarningColor, false);
                }
            }

            if (plan.IsValid)
            {
                AppendDetailLine(string.Empty, TextColor, false);
                AppendDetailLine("No files are changed until you click Apply Changes.", MutedColor, false);
            }
        }

        private void UpdateButtonStates()
        {
            _folderBox.Enabled = !_busy;
            _nameBox.Enabled = !_busy;
            _seasonBox.Enabled = !_busy;
            _browseButton.Enabled = !_busy;

            bool applyEnabled = !_busy && _currentPlan != null && _currentPlan.IsValid;
            _applyButton.Enabled = applyEnabled;
            _applyButton.BackColor = applyEnabled ? Color.FromArgb(37, 99, 235) : Color.FromArgb(148, 163, 184);
            _applyButton.ForeColor = applyEnabled ? Color.White : Color.FromArgb(241, 245, 249);
            _applyButton.Cursor = applyEnabled ? Cursors.Hand : Cursors.Default;

            bool undoEnabled = !_busy && _undoAvailable;
            _undoButton.Enabled = undoEnabled;
            _undoButton.BackColor = undoEnabled ? Color.White : Color.FromArgb(241, 245, 249);
            _undoButton.ForeColor = undoEnabled ? TextColor : Color.FromArgb(148, 163, 184);
            _undoButton.FlatAppearance.BorderColor = undoEnabled ? Color.FromArgb(203, 213, 225) : Color.FromArgb(226, 232, 240);
            _undoButton.Cursor = undoEnabled ? Cursors.Hand : Cursors.Default;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            UpdateButtonStates();
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            if (_busy) return;
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Select the folder containing the episode files";
                dialog.ShowNewFolderButton = false;
                string current = _folderBox.Text.Trim().Trim('"');
                if (Directory.Exists(current)) dialog.SelectedPath = current;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _folderBox.Text = dialog.SelectedPath;
                }
            }
        }

        private async void ApplyButton_Click(object sender, EventArgs e)
        {
            if (_busy || _currentPlan == null || !_currentPlan.IsValid) return;

            OrganizePlan plan = _currentPlan;
            int keptSkippedCount = 0;
            int deletedSkippedCount = 0;
            foreach (SkippedFile skipped in plan.Skipped)
            {
                if (IsInsideFolderToDelete(plan, skipped.RelativePath)) deletedSkippedCount++;
                else keptSkippedCount++;
            }

            string confirmation = "Apply these changes?" + Environment.NewLine + Environment.NewLine;
            if (plan.FolderRenameNeeded)
            {
                confirmation += "Rename folder:" + Environment.NewLine
                    + "  " + plan.SourceRoot + Environment.NewLine
                    + "  -> " + plan.FinalRoot + Environment.NewLine + Environment.NewLine;
            }
            if (!string.IsNullOrEmpty(plan.LegacySeasonFolderName))
            {
                confirmation += "Rename season folder:" + Environment.NewLine
                    + "  " + plan.LegacySeasonFolderName + " -> " + plan.SeasonFolderName + Environment.NewLine + Environment.NewLine;
            }
            confirmation += "Rename and move " + plan.Files.Count + " file(s) into:" + Environment.NewLine
                + "  " + plan.FinalSeasonPath + Environment.NewLine + Environment.NewLine
                + "WARNING: Every other folder inside the selected folder will be permanently deleted," + Environment.NewLine
                + "including all files inside those folders. Only '" + plan.SeasonFolderName + "' is kept." + Environment.NewLine + Environment.NewLine;
            if (plan.FoldersToDelete.Count > 0)
            {
                confirmation += "Folders to delete:" + Environment.NewLine;
                int shownFolders = Math.Min(plan.FoldersToDelete.Count, 10);
                for (int i = 0; i < shownFolders; i++)
                {
                    confirmation += "  - " + plan.FoldersToDelete[i] + Environment.NewLine;
                }
                if (plan.FoldersToDelete.Count > shownFolders)
                {
                    confirmation += "  ... and " + (plan.FoldersToDelete.Count - shownFolders) + " more folder(s)." + Environment.NewLine;
                }
                confirmation += Environment.NewLine;
            }
            if (deletedSkippedCount > 0)
            {
                confirmation += deletedSkippedCount + " unmatched file(s) inside folders that will be deleted will be deleted with those folders." + Environment.NewLine;
            }
            if (keptSkippedCount > 0)
            {
                confirmation += keptSkippedCount + " unmatched or skipped file(s) outside those folders will be left where they are.";
            }
            confirmation = confirmation.TrimEnd();

            DialogResult answer = MessageBox.Show(
                this,
                confirmation,
                "Apply changes",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.OK) return;

            _previewTimer.Stop();
            _previewVersion++;
            _currentPlan = null;
            SetBusy(true);

            ExecutionResult result;
            try
            {
                result = await Task.Run(() => _executor.Apply(plan));
            }
            catch (Exception ex)
            {
                result = new ExecutionResult();
                result.Success = false;
                result.ErrorMessage = "Unexpected error: " + ex.Message;
            }

            if (IsDisposed || Disposing) return;
            SetBusy(false);

            if (result.Success)
            {
                _undoAvailable = result.JournalSaved;
                _currentPlan = null;
                _suppressPreview = true;
                try
                {
                    _folderBox.Text = result.FinalRoot;
                }
                finally
                {
                    _suppressPreview = false;
                }
                _previewGrid.Rows.Clear();
                ShowSuccessDetails(result, keptSkippedCount, deletedSkippedCount);
                UpdateButtonStates();

                string message = "Done." + Environment.NewLine + Environment.NewLine
                    + result.FilesMoved + " file(s) were renamed and moved into:" + Environment.NewLine
                    + result.FinalSeasonPath;
                if (result.PermanentlyDeletedDirectories > 0)
                {
                    message += Environment.NewLine + Environment.NewLine
                        + result.PermanentlyDeletedDirectories + " other folder(s) were deleted together with all of their contents." + Environment.NewLine
                        + "Undo cannot restore files that were deleted with those folders.";
                }
                if (!result.JournalSaved)
                {
                    message += Environment.NewLine + Environment.NewLine + "Note: the undo record could not be saved for this run.";
                }
                MessageBox.Show(this, message, "Apply complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                ShowFailureDetails(result);
                string message = BuildApplyFailureMessage(result);
                MessageBox.Show(this, message, "Apply failed", MessageBoxButtons.OK, MessageBoxIcon.Error);

                if (result.RollbackAttempted && !result.RollbackComplete)
                {
                    UpdateButtonStates();
                }
                else
                {
                    await RefreshPreviewAsync();
                }
            }
        }

        private async void UndoButton_Click(object sender, EventArgs e)
        {
            if (_busy || !_undoAvailable) return;

            RunJournal journal;
            if (!JournalStore.TryLoad(_executor.JournalPath, out journal))
            {
                _undoAvailable = false;
                UpdateButtonStates();
                MessageBox.Show(this, "There is no valid previous run to undo.", "Undo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string confirmation = "Undo the last run?" + Environment.NewLine + Environment.NewLine
                + journal.Files.Count + " file(s) will be moved back to their original names and folders.";
            if (journal.RootRenamed)
            {
                confirmation += Environment.NewLine + "The folder will be renamed back to:" + Environment.NewLine + "  " + journal.SourceRoot;
            }
            if (journal.DeletedRelativeDirectories.Count > 0)
            {
                confirmation += Environment.NewLine + Environment.NewLine + "Note: files inside " + journal.DeletedRelativeDirectories.Count
                    + " other folder(s) were permanently deleted by that run. Undo cannot restore those files.";
            }
            confirmation += Environment.NewLine + Environment.NewLine + "Only the most recent run can be undone.";

            DialogResult answer = MessageBox.Show(
                this,
                confirmation,
                "Undo last run",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.OK) return;

            _previewTimer.Stop();
            _previewVersion++;
            _currentPlan = null;
            SetBusy(true);

            UndoResult result;
            try
            {
                result = await Task.Run(() => _executor.UndoLast());
            }
            catch (Exception ex)
            {
                result = new UndoResult();
                result.Success = false;
                result.ErrorMessage = "Unexpected error: " + ex.Message;
            }

            if (IsDisposed || Disposing) return;

            if (result.Success)
            {
                _currentPlan = null;
                _undoAvailable = false;
                _suppressPreview = true;
                try
                {
                    _folderBox.Text = result.SourceRoot;
                    _nameBox.Text = result.Name ?? string.Empty;
                    int season = result.Season;
                    if (season < _seasonBox.Minimum) season = (int)_seasonBox.Minimum;
                    if (season > _seasonBox.Maximum) season = (int)_seasonBox.Maximum;
                    _seasonBox.Value = season;
                }
                finally
                {
                    _suppressPreview = false;
                }
                SetBusy(false);
                _previewGrid.Rows.Clear();
                ShowUndoSuccessDetails(result);
                UpdateButtonStates();

                string undoMessage = "Undo complete." + Environment.NewLine + Environment.NewLine
                    + result.FilesRestored + " file(s) were restored to their original names and folders.";
                if (result.PermanentlyDeletedFoldersNotRestored.Count > 0)
                {
                    undoMessage += Environment.NewLine + Environment.NewLine
                        + "Note: files inside " + result.PermanentlyDeletedFoldersNotRestored.Count
                        + " other folder(s) were permanently deleted by the original run and could not be restored.";
                }
                MessageBox.Show(
                    this,
                    undoMessage,
                    "Undo complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                RequestPreview();
            }
            else
            {
                _undoAvailable = result.RollbackAttempted && result.RollbackComplete;
                SetBusy(false);
                ShowUndoFailureDetails(result);
                MessageBox.Show(this, BuildUndoFailureMessage(result), "Undo failed", MessageBoxButtons.OK, MessageBoxIcon.Error);

                if (result.RollbackAttempted && !result.RollbackComplete)
                {
                    UpdateButtonStates();
                }
                else
                {
                    await RefreshPreviewAsync();
                }
            }
        }

        private string BuildApplyFailureMessage(ExecutionResult result)
        {
            string error = result.ErrorMessage ?? "An unknown error occurred.";
            if (!result.RollbackAttempted)
            {
                return "Nothing was changed." + Environment.NewLine + Environment.NewLine + error;
            }
            if (result.RollbackComplete)
            {
                return "The operation failed. All changes made before the failure were rolled back, so nothing was changed."
                    + Environment.NewLine + Environment.NewLine + error;
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("The operation failed, and automatic rollback was incomplete.");
            builder.AppendLine("Some files or folders may still need manual attention.");
            builder.AppendLine();
            builder.AppendLine(error);
            int shown = Math.Min(result.RollbackErrors.Count, 5);
            if (shown > 0)
            {
                builder.AppendLine();
                builder.AppendLine("Rollback problems:");
                for (int i = 0; i < shown; i++) builder.AppendLine("- " + result.RollbackErrors[i]);
                if (result.RollbackErrors.Count > shown)
                {
                    builder.AppendLine("- ... and " + (result.RollbackErrors.Count - shown) + " more. See the details panel and activity log.");
                }
            }
            builder.AppendLine();
            builder.AppendLine("The details panel below lists what was completed and what could not be rolled back.");
            return builder.ToString().TrimEnd();
        }

        private string BuildUndoFailureMessage(UndoResult result)
        {
            string error = result.ErrorMessage ?? "An unknown error occurred.";
            if (!result.RollbackAttempted)
            {
                string details = result.Details;
                string message = "Nothing was changed." + Environment.NewLine + Environment.NewLine + error;
                if (!string.IsNullOrEmpty(details))
                {
                    message += Environment.NewLine + Environment.NewLine + details;
                }
                return message;
            }
            if (result.RollbackComplete)
            {
                return "Undo failed. The partial undo was rolled back, so the folder is still in its organized state."
                    + Environment.NewLine + Environment.NewLine + error;
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("Undo failed, and rolling back the partial undo was incomplete.");
            builder.AppendLine("Some files or folders may still need manual attention.");
            builder.AppendLine();
            builder.AppendLine(error);
            int shown = Math.Min(result.RollbackErrors.Count, 5);
            if (shown > 0)
            {
                builder.AppendLine();
                builder.AppendLine("Rollback problems:");
                for (int i = 0; i < shown; i++) builder.AppendLine("- " + result.RollbackErrors[i]);
                if (result.RollbackErrors.Count > shown)
                {
                    builder.AppendLine("- ... and " + (result.RollbackErrors.Count - shown) + " more. See the details panel and activity log.");
                }
            }
            return builder.ToString().TrimEnd();
        }

        private void ShowWelcomeDetails()
        {
            ClearDetails();
            AppendDetailLine("How it works", TextColor, true);
            AppendDetailLine("1. Select the folder that contains the episode files.", TextColor, false);
            AppendDetailLine("2. Enter the series name and season number.", TextColor, false);
            AppendDetailLine("3. Review the preview, then click Apply Changes.", TextColor, false);
            AppendDetailLine(string.Empty, TextColor, false);
            AppendDetailLine("Example", TextColor, true);
            AppendDetailLine("Folder C:\\Abang, series name 'Jhon Cena', season 3:", TextColor, false);
            AppendDetailLine("  Episode 10_a5e3da\\Episode 10.mkv  ->  S03\\Jhon Cena S03E10.mkv", TextColor, false);
            AppendDetailLine("  Episode 10_a5e3da (including .nomedia) is deleted.", TextColor, false);
            AppendDetailLine("  cover.jpg directly in C:\\Abang stays.", TextColor, false);
            AppendDetailLine("  The folder itself becomes C:\\Jhon Cena.", TextColor, false);
            AppendDetailLine(string.Empty, TextColor, false);
            AppendDetailLine("Notes", TextColor, true);
            AppendDetailLine("- Season numbers are zero-padded to two digits: S01, S02, ... S09, S10, and so on.", MutedColor, false);
            AppendDetailLine("- An existing unpadded season folder (S1) is renamed to the padded name (S01).", MutedColor, false);
            AppendDetailLine("- Files directly in the folder root without 'Episode <number>' are left untouched.", MutedColor, false);
            AppendDetailLine("- ALL folders except the season folder are deleted at the end, including any files inside them.", WarningColor, false);
            AppendDetailLine("- Undo cannot restore folders that were deleted with their contents.", WarningColor, false);
            AppendDetailLine("- Hidden/system files in the folder root are skipped. Folders containing links are kept untouched.", MutedColor, false);
            AppendDetailLine("- Existing files are never overwritten. Conflicts stop the run before anything changes.", MutedColor, false);
            AppendDetailLine("- Nothing is changed until you click Apply Changes.", MutedColor, false);
        }

        private void ShowSuccessDetails(ExecutionResult result, int keptSkippedCount, int deletedSkippedCount)
        {
            ClearDetails();
            AppendDetailLine("Done - " + result.FilesMoved + " file(s) organized.", ReadyColor, true);
            if (result.RootRenamed)
            {
                AppendDetailLine("Folder: " + result.SourceRoot, TextColor, false);
                AppendDetailLine("     -> " + result.FinalRoot, TextColor, false);
            }
            else
            {
                AppendDetailLine("Folder: " + result.FinalRoot + "  (name unchanged)", TextColor, false);
            }
            AppendDetailLine("Season folder: " + result.FinalSeasonPath, TextColor, false);
            if (result.DirectoriesRemoved > 0)
            {
                int emptyRemoved = result.DirectoriesRemoved - result.PermanentlyDeletedDirectories;
                AppendDetailLine("Removed " + result.DirectoriesRemoved + " folder(s) other than the season folder.", TextColor, false);
                if (emptyRemoved > 0)
                {
                    AppendDetailLine("  - " + emptyRemoved + " empty folder(s) can be recreated by undo.", MutedColor, false);
                }
                if (result.PermanentlyDeletedDirectories > 0)
                {
                    AppendDetailLine("  - " + result.PermanentlyDeletedDirectories + " folder(s) that contained files were deleted with all of their contents; undo cannot restore those contents.", WarningColor, false);
                }
            }
            if (keptSkippedCount > 0)
            {
                AppendDetailLine(keptSkippedCount + " unmatched or skipped file(s) outside the deleted folders were left where they were.", TextColor, false);
            }
            if (deletedSkippedCount > 0)
            {
                AppendDetailLine(deletedSkippedCount + " unmatched file(s) inside deleted folders were deleted with those folders.", WarningColor, false);
            }
            if (result.JournalSaved)
            {
                if (result.PermanentlyDeletedDirectories > 0)
                {
                    AppendDetailLine("Undo Last Run can restore moved files and empty folders, but not files that were deleted with those folders.", MutedColor, false);
                }
                else
                {
                    AppendDetailLine("You can use Undo Last Run to revert this change.", MutedColor, false);
                }
            }
            else
            {
                AppendDetailLine("Warning: " + (result.JournalWarning ?? "The undo record could not be saved."), WarningColor, false);
            }
            AppendDetailLog(result.Details);
        }

        private void ShowFailureDetails(ExecutionResult result)
        {
            ClearDetails();
            AppendDetailLine("Apply failed", ErrorColor, true);
            AppendDetailLine(result.ErrorMessage ?? "An unknown error occurred.", ErrorColor, false);

            if (result.RollbackAttempted)
            {
                if (result.RollbackComplete)
                {
                    AppendDetailLine("All changes made before the failure were rolled back. Nothing was changed.", ReadyColor, false);
                }
                else
                {
                    AppendDetailLine("Automatic rollback was incomplete. Check these items manually:", ErrorColor, true);
                    foreach (string rollbackError in result.RollbackErrors)
                    {
                        AppendDetailLine("- " + rollbackError, ErrorColor, false);
                    }
                }
            }
            else
            {
                AppendDetailLine("Nothing was changed.", ReadyColor, false);
            }
            AppendDetailLog(result.Details);
        }

        private void ShowUndoSuccessDetails(UndoResult result)
        {
            ClearDetails();
            AppendDetailLine("Undo complete - " + result.FilesRestored + " file(s) restored.", ReadyColor, true);
            if (!string.IsNullOrEmpty(result.SourceRoot))
            {
                AppendDetailLine("Folder: " + result.SourceRoot, TextColor, false);
            }
            if (result.PermanentlyDeletedFoldersNotRestored.Count > 0)
            {
                AppendDetailLine(
                    "Not restored: files inside " + result.PermanentlyDeletedFoldersNotRestored.Count + " other folder(s) were permanently deleted by the original run and could not be restored.",
                    WarningColor,
                    false);
                int shown = Math.Min(result.PermanentlyDeletedFoldersNotRestored.Count, 10);
                for (int i = 0; i < shown; i++)
                {
                    AppendDetailLine("  - " + result.PermanentlyDeletedFoldersNotRestored[i], WarningColor, false);
                }
                if (result.PermanentlyDeletedFoldersNotRestored.Count > shown)
                {
                    AppendDetailLine("  ... and " + (result.PermanentlyDeletedFoldersNotRestored.Count - shown) + " more folder(s).", WarningColor, false);
                }
            }
            AppendDetailLog(result.Details);
        }

        private static bool IsTopLevelRelativePath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return true;
            return relativePath.IndexOf(Path.DirectorySeparatorChar) < 0
                && relativePath.IndexOf(Path.AltDirectorySeparatorChar) < 0;
        }

        /// <summary>
        /// True when the file sits inside a top-level folder that this plan will delete.
        /// Files in the folder root, and files inside folders that will be kept (the season
        /// folder or a folder skipped because it contains a link), are not deleted.
        /// </summary>
        private static bool IsInsideFolderToDelete(OrganizePlan plan, string relativePath)
        {
            if (IsTopLevelRelativePath(relativePath)) return false;
            int separator = relativePath.IndexOfAny(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            if (separator <= 0) return false;
            string topLevel = relativePath.Substring(0, separator);
            foreach (string folder in plan.FoldersToDelete)
            {
                if (string.Equals(folder, topLevel, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void ShowUndoFailureDetails(UndoResult result)
        {
            ClearDetails();
            AppendDetailLine("Undo failed", ErrorColor, true);
            AppendDetailLine(result.ErrorMessage ?? "An unknown error occurred.", ErrorColor, false);

            bool preflightDetailsShown = false;
            if (result.RollbackAttempted)
            {
                if (result.RollbackComplete)
                {
                    AppendDetailLine("The partial undo was rolled back. The folder is still in its organized state.", ReadyColor, false);
                }
                else
                {
                    AppendDetailLine("Rolling back the partial undo was incomplete. Check these items manually:", ErrorColor, true);
                    foreach (string rollbackError in result.RollbackErrors)
                    {
                        AppendDetailLine("- " + rollbackError, ErrorColor, false);
                    }
                }
            }
            else if (!string.IsNullOrEmpty(result.Details))
            {
                AppendDetailLine(string.Empty, TextColor, false);
                AppendDetailLine(result.Details, ErrorColor, false);
                preflightDetailsShown = true;
            }
            if (!preflightDetailsShown) AppendDetailLog(result.Details);
        }

        private void AppendDetailLog(string log)
        {
            if (string.IsNullOrEmpty(log)) return;
            AppendDetailLine(string.Empty, TextColor, false);
            AppendDetailLine("Activity log:", MutedColor, true);
            AppendDetailLine(log.TrimEnd(), TextColor, false);
        }

        private void ClearDetails()
        {
            _detailsBox.Clear();
        }

        private void AppendDetailLine(string text, Color color, bool bold)
        {
            AppendDetail(text + Environment.NewLine, color, bold);
        }

        private void AppendDetail(string text, Color color, bool bold)
        {
            _detailsBox.SelectionStart = _detailsBox.TextLength;
            _detailsBox.SelectionLength = 0;
            _detailsBox.SelectionColor = color;
            _detailsBox.SelectionFont = bold ? _detailBoldFont : _detailRegularFont;
            _detailsBox.AppendText(text);
            _detailsBox.SelectionColor = _detailsBox.ForeColor;
            _detailsBox.SelectionFont = _detailRegularFont;
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Please wait for the current operation to finish.", "Episode Organizer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _previewTimer.Stop();
            _previewVersion++;
        }
    }
}
