namespace CtxDrop.UI;

/// <summary>Review validated archive metadata, then confirm exact selected output. No write during preview.</summary>
internal sealed class ZipSelectionDialog : Form
{
    readonly InputItem item;
    readonly Settings settings;
    readonly CancellationTokenSource cancel = new();
    readonly ListView members = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, AccessibleName = "ZIP members" };
    readonly TextBox search = new() { Dock = DockStyle.Fill, AccessibleName = "Filter ZIP members", PlaceholderText = "Filter by name" };
    readonly TextBox destination = new() { Dock = DockStyle.Fill, ReadOnly = true, AccessibleName = "Existing output folder" };
    readonly Label summary = new() { Dock = DockStyle.Fill, AutoSize = true, AccessibleRole = AccessibleRole.StatusBar };
    readonly Label error = new() { Dock = DockStyle.Fill, AutoSize = true, AccessibleRole = AccessibleRole.Alert };
    readonly Button all = new() { Text = "Select shown + folder contents", AutoSize = true, Enabled = false };
    readonly Button clear = new() { Text = "Clear", AutoSize = true, Enabled = false };
    readonly Button choose = new() { Text = "Choose folder…", AutoSize = true, Enabled = false };
    readonly Button extract = new() { Text = "Review extraction…", AutoSize = true, Enabled = false };
    readonly HashSet<int> selected = [];
    ZipSelection.Snapshot? snapshot;
    bool updating;
    internal ZipSelection.Plan? ConfirmedPlan { get; private set; }

    internal ZipSelectionDialog(InputItem input, Settings current)
    {
        item = input; settings = current;
        Text = "Browse ZIP and select files";
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(540, 420); ClientSize = new Size(740, 510);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        BackColor = Theme.Bg; ForeColor = Theme.Text;
        members.BackColor = search.BackColor = destination.BackColor = Theme.Surface;
        members.ForeColor = search.ForeColor = destination.ForeColor = Theme.Text;
        error.ForeColor = Theme.Warning;
        members.Columns.Add("Member path", 355); members.Columns.Add("Type", 92); members.Columns.Add("Bytes", 95); members.Columns.Add("Packed", 95);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 3; i < 7; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "Review ZIP contents. Folder selections include descendants. Outputs require local NTFS.", AutoSize = true, Dock = DockStyle.Fill }, 0, 0);
        var filter = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); filter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); filter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filter.Controls.Add(search,0,0); filter.Controls.Add(all,1,0); filter.Controls.Add(clear,2,0);
        layout.Controls.Add(filter,0,1); layout.Controls.Add(members,0,2); layout.Controls.Add(summary,0,3);
        var output = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        output.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); output.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        output.Controls.Add(destination,0,0); output.Controls.Add(choose,1,0);
        layout.Controls.Add(output,0,4); layout.Controls.Add(error,0,5);
        var close = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([close,extract]); layout.Controls.Add(buttons,0,6);
        Controls.Add(layout); CancelButton = close;
        destination.Text = BatchOutputReview.ValidateFolder(new OutputPlanner(settings,false).ConfiguredDir(item.Dir)) ?? item.Dir;
        search.TextChanged += (_,_) => Populate();
        members.ItemChecked += (_,e) => { if (!updating && e.Item.Tag is ZipSelection.Entry entry) { Set(entry, e.Item.Checked); RefreshChecks(); } };
        all.Click += (_,_) => { foreach (ListViewItem row in members.Items) if (row.Tag is ZipSelection.Entry entry) Set(entry,true); RefreshChecks(); };
        clear.Click += (_,_) => { selected.Clear(); RefreshChecks(); };
        choose.Click += (_,_) =>
        {
            using var picker = new BatchOutputFolderDialog(destination.Text);
            if (picker.ShowDialog(this) == DialogResult.OK && picker.SelectedDirectory is { } path) destination.Text = path;
        };
        extract.Click += (_,_) => Review();
        FormClosing += (_,_) => cancel.Cancel();
        Shown += async (_,_) =>
        {
            summary.Text = "Checking ZIP metadata…";
            try
            {
                var result = await Task.Run(() => ZipSelection.Inspect(item,cancel.Token), cancel.Token);
                if (IsDisposed || cancel.IsCancellationRequested) return;
                snapshot = result; all.Enabled = clear.Enabled = choose.Enabled = true;
                Populate(); search.Focus();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) { if (!IsDisposed) { error.Text = ex.Message; summary.Text = "No files extracted."; } }
        };
    }

    void Set(ZipSelection.Entry entry, bool value)
    {
        if (snapshot is null) return;
        foreach (var child in snapshot.Entries.Where(e => e.Id == entry.Id || entry.Directory && e.Name.StartsWith(entry.Name + "/", StringComparison.Ordinal)))
            if (value) selected.Add(child.Id); else selected.Remove(child.Id);
    }

    void Populate()
    {
        if (snapshot is null) return;
        updating = true; members.BeginUpdate();
        try
        {
            members.Items.Clear();
            foreach (var entry in snapshot.Entries.Where(e => e.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)))
            {
                var row = new ListViewItem(entry.Name) { Tag = entry, Checked = selected.Contains(entry.Id) };
                row.SubItems.Add(entry.Directory ? "Folder" : entry.Method == 0 ? "Stored" : "Deflate");
                row.SubItems.Add(entry.Bytes.ToString("N0")); row.SubItems.Add(entry.Packed.ToString("N0")); members.Items.Add(row);
            }
        }
        finally { members.EndUpdate(); updating = false; }
        RefreshChecks();
    }

    void RefreshChecks()
    {
        if (snapshot is null) return;
        // A folder checkbox represents all its children; do not leave a checked folder
        // when an individual descendant has been deselected.
        foreach (var folder in snapshot.Entries.Where(e => e.Directory && selected.Contains(e.Id)))
            if (snapshot.Entries.Any(e => e.Name.StartsWith(folder.Name + "/",StringComparison.Ordinal) && !selected.Contains(e.Id))) selected.Remove(folder.Id);
        updating = true;
        try { foreach (ListViewItem row in members.Items) row.Checked = selected.Contains(((ZipSelection.Entry)row.Tag!).Id); }
        finally { updating = false; }
        var files = snapshot.Entries.Where(e => selected.Contains(e.Id) && !e.Directory).ToArray();
        summary.Text = $"{files.Length:N0} files selected · {files.Sum(e => (long)e.Bytes):N0} bytes · {members.Items.Count:N0} visible / {snapshot.Entries.Length:N0} members";
        extract.Enabled = files.Length > 0; error.Text = "";
    }

    void Review()
    {
        if (snapshot is null) return;
        try
        {
            var plan = ZipSelection.Confirm(item,snapshot,selected,destination.Text,settings);
            int files = plan.Ids.Count(i => !snapshot.Entries[i].Directory);
            if (MessageBox.Show(this,$"Extract {files:N0} files ({plan.Bytes:N0} bytes) to:\n\n{plan.FinalPath}\n\nThe original ZIP will remain unchanged. Existing outputs will not be overwritten.",
                "Confirm selected ZIP extraction", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            ConfirmedPlan = plan; DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) { error.Text = ex.Message; }
    }
}
