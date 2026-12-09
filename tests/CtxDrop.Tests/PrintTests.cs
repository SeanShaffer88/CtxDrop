using System.ComponentModel;
using CtxDrop.Platform;

namespace CtxDrop.Tests;

/// <summary>
/// Print (doc.print): the plan's order and copy expansion, the accepts matrix, and
/// per-file runs through the runner with the platform layer stood in for — no real
/// printer is ever touched. Print is a per-file action: one file is one job, and a
/// bulk drop is one job per file in drop order, each with its own result.
/// </summary>
public class PrintTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction Print => Actions.Single(a => a.Id == "doc.print");

    /// <summary>Records print sends and can refuse a path; every other service delegates to the real one.</summary>
    sealed class FakePlatform : IPlatformServices
    {
        readonly IPlatformServices _real = new WindowsPlatformServices();
        public List<string> Printed { get; } = [];
        public Func<string, Exception?>? Refuse { get; set; }

        public void PrintFile(string path)
        {
            if (Refuse?.Invoke(path) is { } ex) throw ex;
            Printed.Add(path);
        }

        public void RevealInFileManager(string path) => _real.RevealInFileManager(path);
        public void CopyText(string text) => _real.CopyText(text);
        public string GetUserDataDirectory() => _real.GetUserDataDirectory();
        public char PathSeparator => _real.PathSeparator;
    }

    static async Task<JobResult> RunOn(FakePlatform fake, InputItem item, IReadOnlyDictionary<string, string>? p = null)
    {
        PlatformServices.SetForTests(fake);
        try
        {
            return await new JobRunner(1).RunAsync(Print, [item], p ?? Make.NoParams,
                Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        }
        finally { PlatformServices.SetForTests(null); }
    }

    static InputItem Pdf(TestDir d) => Make.Item(d.File("scan.pdf", "%PDF-1.7\n"), d.Path);

    // ── The plan ─────────────────────────────────────────────────────────────

    [Fact]
    public void Plan_RepeatsEachFileForItsCopies_InDropOrder()
    {
        using var d = new TestDir();
        var a = Make.Item(d.File("a.txt", "a"), d.Path);
        var b = Make.Item(d.File("b.txt", "b"), d.Path);
        var sends = PrintPlan.Build([a, b], 2);
        Assert.Equal([a.Path, a.Path, b.Path, b.Path], sends.Select(s => s.Item.Path));
    }

    [Fact]
    public void Plan_ClampsCopiesToTheParamRange()
    {
        using var d = new TestDir();
        var a = Make.Item(d.File("a.txt", "a"), d.Path);
        Assert.Single(PrintPlan.Build([a], 0));
        Assert.Equal(PrintPlan.MaxCopies, PrintPlan.Build([a], 99).Count);
    }

    // ── What Print takes ─────────────────────────────────────────────────────

    [Fact]
    public void Print_TakesDocumentsImagesAndPlainText_Only()
    {
        using var d = new TestDir();
        var zip = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0 };
        var yes = new[]
        {
            Pdf(d),
            Make.Item(d.File("letter.docx", zip), d.Path),
            Make.Item(d.File("budget.xlsx", zip), d.Path),
            Make.Item(d.File("deck.pptx", zip), d.Path),
            Make.Item(d.File("notes.odt", zip), d.Path),
            Make.Item(d.File("memo.rtf", @"{\rtf1 hi}"), d.Path),
            Make.Item(d.Png("pic.png", 10, 10), d.Path),
            Make.Item(d.File("a.txt", "hi"), d.Path),
            Make.Item(d.File("a.md", "# hi"), d.Path),
            Make.Item(d.File("a.log", "line"), d.Path),
            Make.Item(d.File("a.csv", "a,b"), d.Path),
        };
        Assert.All(yes, i => Assert.True(Print.Accepts(i), i.Name));

        var no = new[]
        {
            Make.Item(d.File("song.mp3", new byte[] { 0x49, 0x44, 0x33, 0x03, 0, 0, 0, 0, 0, 0 }), d.Path),
            Make.Item(d.File("pack.zip", zip), d.Path),
            Make.Item(d.File("data.json", "{}"), d.Path),
        };
        Assert.All(no, i => Assert.False(Print.Accepts(i), i.Name));

        // A single dropped file offers the action on its own.
        Assert.Equal(ActionMode.PerFile, Print.Mode);
        Assert.NotEmpty(Print.Targets([Pdf(d)]));
    }

    // ── Runs ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Print_OneFile_SendsEachCopy_EndsDone_WithoutOutputs()
    {
        using var d = new TestDir();
        var fake = new FakePlatform();
        var pdf = Pdf(d);
        var r = await RunOn(fake, pdf, new Dictionary<string, string> { ["copies"] = "2" });
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Empty(r.Outputs);
        Assert.Equal([pdf.Path, pdf.Path], fake.Printed);
        Assert.Contains("printer", r.Message);
    }

    [Fact]
    public async Task Print_NoProgramForTheType_FailsThatFile_WithThePlainReason()
    {
        using var d = new TestDir();
        var fake = new FakePlatform { Refuse = _ => new Win32Exception(1155) };
        var r = await RunOn(fake, Pdf(d));
        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("No program is set to print", r.Message);
        Assert.Contains("scan.pdf", r.Message);
        Assert.Empty(fake.Printed);
    }

    [Fact]
    public async Task Print_BulkDrop_PrintsEveryFile_InDropOrder()
    {
        using var d = new TestDir();
        var fake = new FakePlatform();
        var items = new[]
        {
            Pdf(d),
            Make.Item(d.File("a.txt", "hi"), d.Path),
            Make.Item(d.Png("pic.png", 10, 10), d.Path),
        };
        // The caller's per-file flow: one job per file, in drop order.
        foreach (var item in items)
            Assert.Equal(JobStatus.Done, (await RunOn(fake, item)).Status);
        Assert.Equal(items.Select(i => i.Path), fake.Printed);
    }

    [Fact]
    public async Task Print_BulkDrop_OneBadFile_FailsAlone_TheRestStillPrint()
    {
        using var d = new TestDir();
        var bad = Pdf(d);
        var fake = new FakePlatform { Refuse = p => p == bad.Path ? new Win32Exception(1155) : null };
        var good = Make.Item(d.File("a.txt", "hi"), d.Path);

        Assert.Equal(JobStatus.Done, (await RunOn(fake, good)).Status);
        Assert.Equal(JobStatus.Failed, (await RunOn(fake, bad)).Status);
        Assert.Equal(JobStatus.Done, (await RunOn(fake, good)).Status);
        Assert.Equal([good.Path, good.Path], fake.Printed);
    }
}
