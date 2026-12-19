using System.Diagnostics;
using System.Text.RegularExpressions;

namespace VirtualMixedDpi;

internal sealed record EvaluationRequest(List<string> Receipts, List<string> VisualCheckpoints, string Output);
internal static class Tool
{
    private static bool Label(string value) => Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$", RegexOptions.CultureInvariant);
    internal static void Validate(Request r)
    {
        Policy.LocalPath(r.Image);
        if (!Label(r.RunId) || !Label(r.Checkpoint) || r.DelayMs is < 0 or > 30000 || r.Pid <= 0 || !Path.IsPathFullyQualified(r.Image))
            throw new InvalidDataException("Invalid capture parameters.");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CtxDrop-qualify-" + r.RunId);
        var output = Path.GetFullPath(r.Output);
        if (!string.Equals(Path.GetDirectoryName(output), root, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(output) != ".json")
            throw new InvalidDataException("Output must be a direct JSON child of LOCALAPPDATA/CtxDrop-qualify-RunId.");
        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Reparse output ancestor rejected.");
        if (File.Exists(output)) throw new IOException("Output already exists.");
        Directory.CreateDirectory(root);
    }
    private static int CaptureNow(Request r, string source)
    {
        try { var receipt = NativeCapture.Capture(r, source); Policy.WriteNew(r.Output, receipt); return receipt.State == "Captured" ? 0 : 3; }
        catch (Exception ex)
        {
            var state = ex is NotSupportedException or EntryPointNotFoundException ? "Unsupported" : "Blocked";
            // Exception messages may contain private paths: retain only the bounded exception type.
            try { Policy.WriteNew(r.Output, new Verdict(state, "Capture did not complete: " + ex.GetType().Name)); } catch { }
            return 3;
        }
    }
    public static int CaptureFile(string input, string source)
    {
        try
        {
            var request = Policy.Read<Request>(input); Validate(request);
            Task.Delay(request.DelayMs).GetAwaiter().GetResult();
            return CaptureNow(request, source);
        }
        catch { return 3; }
    }
    public static int Evaluate(string input)
    {
        try
        {
            var request = Policy.Read<EvaluationRequest>(input);
            if (request.Receipts.Count is < 3 or > 64 || request.VisualCheckpoints.Count > 64) return 3;
            var verdict = Policy.Evaluate(request.Receipts.Select(Policy.Read<Receipt>).ToArray(), request.VisualCheckpoints.ToHashSet(StringComparer.Ordinal));
            Policy.WriteNew(request.Output, verdict);
            return verdict.State == "Pass" ? 0 : verdict.State == "Fail" ? 2 : 3;
        }
        catch { return 3; }
    }
    public static Form ArmForm()
    {
        var form = new Form { Text = "Arm one virtual mixed-DPI checkpoint", Width = 780, Height = 480 };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var fields = new Dictionary<string, TextBox>();
        foreach (var name in new[] { "Run ID", "Checkpoint", "Exact image path", "Image SHA256", "Source SHA256", "PID (0 = unique path)", "Delay milliseconds" })
        {
            var text = new TextBox { Dock = DockStyle.Fill };
            if (name == "PID (0 = unique path)") text.Text = "0";
            if (name == "Delay milliseconds") text.Text = "10000";
            fields.Add(name, text); grid.Controls.Add(new Label { Text = name, AutoSize = true }); grid.Controls.Add(text);
        }
        var status = new Label { AutoSize = true, MaximumSize = new Size(560, 0), Text = "Unique-path mode inspects process image paths only. It rejects zero or multiple matches. No titles or input text are read. Receipt writes only LOCALAPPDATA/CtxDrop-qualify-RunID/Checkpoint.json." };
        var arm = new Button { Text = "Arm capture", AutoSize = true };
        grid.Controls.Add(arm); grid.Controls.Add(status); form.Controls.Add(grid);
        arm.Click += async (_, _) =>
        {
            try
            {
                var run = fields["Run ID"].Text; var checkpoint = fields["Checkpoint"].Text;
                var image = Path.GetFullPath(fields["Exact image path"].Text);
                var hash = fields["Image SHA256"].Text; var source = fields["Source SHA256"].Text;
                if (!Policy.ValidHash(hash) || !Policy.ValidHash(source) || NativeCapture.Hash(image) != hash) throw new InvalidDataException();
                var pid = int.Parse(fields["PID (0 = unique path)"].Text);
                if (pid == 0)
                {
                    var matches = new List<int>();
                    var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(image));
                    var unresolved = false;
                    foreach (var candidate in candidates)
                    {
                        using (candidate)
                        {
                            try { if (string.Equals(candidate.MainModule?.FileName, image, StringComparison.OrdinalIgnoreCase)) matches.Add(candidate.Id); }
                            catch (System.ComponentModel.Win32Exception) { unresolved = true; }
                            catch (InvalidOperationException) { unresolved = true; }
                        }
                    }
                    if (unresolved || matches.Count != 1) throw new InvalidDataException();
                    pid = matches[0];
                }
                using var process = Process.GetProcessById(pid);
                var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CtxDrop-qualify-" + run, checkpoint + ".json");
                var request = new Request(run, checkpoint, pid, process.StartTime.ToUniversalTime().ToString("o"), image, hash, output, int.Parse(fields["Delay milliseconds"].Text));
                Validate(request);
                arm.Enabled = false; form.Hide();
                await Task.Delay(request.DelayMs);
                Environment.ExitCode = CaptureNow(request, source);
                form.Close();
            }
            catch { status.Text = "Blocked: validate fields, unique process ownership, hashes and new output path."; }
        };
        return form;
    }
}
