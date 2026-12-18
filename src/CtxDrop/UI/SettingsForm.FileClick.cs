namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    Control MakeFileClickControls()
    {
        var value = SettingsStore.Load().Settings.FileClick.Copy();
        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var enabled = new CheckBox { AutoSize = true, Text = "Hold shortcut and click a file", Checked = value.Enabled, AccessibleName = "Enable held shortcut file click" };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var chord = new TextBox { ReadOnly = true, Text = FileClickGesture.Label(value), Width = 165, AccessibleName = "File click shortcut" };
        var capture = new Button { Text = "Capture shortcut…", AutoSize = true, AccessibleName = "Capture file click shortcut" };
        var useDefault = new Button { Text = "Use Ctrl + Alt", AutoSize = true, AccessibleName = "Use Ctrl and Alt without a letter key" };
        var status = new Label { AutoSize = true, MaximumSize = new Size(430, 0), Text = _host.FileClickStatus };
        var detail = new Label { AutoSize = true, MaximumSize = new Size(430, 0), Text = "Explorer and desktop files only. No keyboard recording. Other application gestures may still conflict." };
        row.Controls.AddRange([chord, capture, useDefault]); panel.Controls.AddRange([enabled, row, status, detail]);
        bool changing = false;
        void Apply()
        {
            var error = _host.SetFileClick(value);
            status.Text = error ?? _host.FileClickStatus;
            if (error is not null) { changing = true; value = SettingsStore.Load().Settings.FileClick.Copy(); enabled.Checked = value.Enabled; chord.Text = FileClickGesture.Label(value); changing = false; }
        }
        enabled.CheckedChanged += (_, _) => { if (changing) return; value.Enabled = enabled.Checked; Apply(); };
        useDefault.Click += (_, _) =>
        {
            value = new FileClickSettings { Enabled = value.Enabled };
            chord.Text = FileClickGesture.Label(value);
            Apply();
        };
        capture.Click += (_, _) =>
        {
            using var dialog = new Form { Text = "Capture file click shortcut", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(430, 125), KeyPreview = true };
            var hint = new Label { Text = "Press Ctrl, Alt or Shift with a letter, digit or F key. Escape cancels.", Dock = DockStyle.Fill, Padding = new Padding(16), AccessibleName = "Shortcut capture instructions" };
            dialog.Controls.Add(hint);
            FileClickSettings? captured = null;
            dialog.KeyDown += (_, key) =>
            {
                key.SuppressKeyPress = true;
                if (key.KeyCode == Keys.Escape) { dialog.DialogResult = DialogResult.Cancel; return; }
                if (CaptureKeyState(0x5B) < 0 || CaptureKeyState(0x5C) < 0) { hint.Text = "Windows-key shortcuts are reserved. Choose Ctrl, Alt or Shift."; return; }
                uint modifiers = (key.Alt ? 1u : 0) | (key.Control ? 2u : 0) | (key.Shift ? 4u : 0);
                if (FileClickGesture.Reserved(modifiers, (uint)key.KeyCode)) { hint.Text = "Alt + F4 and F12 are reserved by Windows. Choose another shortcut."; return; }
                if (!FileClickGesture.Valid(modifiers, (uint)key.KeyCode)) return;
                var candidate = new FileClickSettings { Enabled = value.Enabled, Modifiers = modifiers, VirtualKey = (uint)key.KeyCode };
                if (FileClickGesture.Conflicts(candidate, _host.HotkeyChordId)) { hint.Text = "That shortcut already toggles the drop box. Choose another."; return; }
                captured = candidate; dialog.DialogResult = DialogResult.OK;
            };
            Theme.PaintTree(dialog);
            if (dialog.ShowDialog(this) != DialogResult.OK || captured is null) return;
            value = captured; chord.Text = FileClickGesture.Label(value); Apply();
        };
        return panel;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    static extern short CaptureKeyState(int virtualKey);
}
