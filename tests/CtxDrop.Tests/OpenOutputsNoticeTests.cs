using System.Text.Json;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The Open outputs button on the menu's done notice: it shows only for the last
/// run, only when a job that ended Done left an output on disk, and one click goes
/// to the file or the folder the rule names. The rule is OpenOutputsNotice over
/// plain file-system reads, so these tests run it without a window; the wiring and
/// the button's mnemonic are pinned the way UndoNoticeTests pins the Undo button.
/// </summary>
public class OpenOutputsNoticeTests
{
    static JobResult Result(JobStatus status, params string[] outputs) => new(status, outputs, null, null);

    [Fact]
    public void A_done_run_with_an_output_on_disk_offers_open_outputs()
    {
        using var d = new TestDir();
        var made = d.File("made.txt", "as the run left it");

        Assert.Equal([made], OpenOutputsNotice.OutputsForRun([Result(JobStatus.Done, made)]));
    }

    [Fact]
    public void A_done_run_with_a_folder_output_on_disk_offers_open_outputs()
    {
        using var d = new TestDir();
        var folder = Path.Combine(d.Path, "frames");
        Directory.CreateDirectory(folder);

        Assert.Equal([folder], OpenOutputsNotice.OutputsForRun([Result(JobStatus.Done, folder)]));
    }

    [Fact]
    public void A_done_run_with_no_outputs_or_only_missing_outputs_offers_nothing()
    {
        using var d = new TestDir();
        var missing = Path.Combine(d.Path, "gone.txt");

        Assert.Empty(OpenOutputsNotice.OutputsForRun([Result(JobStatus.Done)]));
        Assert.Empty(OpenOutputsNotice.OutputsForRun([Result(JobStatus.Done, missing)]));
    }

    [Fact]
    public void A_failed_canceled_or_skipped_run_offers_nothing()
    {
        using var d = new TestDir();
        var made = d.File("made.txt", "as the run left it");

        Assert.Empty(OpenOutputsNotice.OutputsForRun([Result(JobStatus.Failed, made)]));
        Assert.Empty(OpenOutputsNotice.OutputsForRun([Result(JobStatus.Canceled, made)]));
        Assert.Empty(OpenOutputsNotice.OutputsForRun([Result(JobStatus.Skipped, made)]));
    }

    [Fact]
    public void Only_the_done_jobs_of_a_mixed_run_offer_their_outputs()
    {
        using var d = new TestDir();
        var kept = d.File("kept.txt", "done");
        var dropped = d.File("dropped.txt", "failed");

        var offered = OpenOutputsNotice.OutputsForRun(
            [Result(JobStatus.Failed, dropped), Result(JobStatus.Done, kept)]);
        Assert.Equal([kept], offered);
    }

    [Fact]
    public void One_file_output_reveals_the_file_in_its_folder()
    {
        using var d = new TestDir();
        var made = d.File("made.txt", "as the run left it");

        var target = OpenOutputsNotice.TargetFor([made]);
        Assert.Equal(new OpenOutputsNotice.Target(OpenOutputsNotice.TargetKind.RevealFile, made), target);
    }

    [Fact]
    public void One_folder_output_opens_the_folder_itself()
    {
        using var d = new TestDir();
        var folder = Path.Combine(d.Path, "frames");
        Directory.CreateDirectory(folder);

        var target = OpenOutputsNotice.TargetFor([folder]);
        Assert.Equal(new OpenOutputsNotice.Target(OpenOutputsNotice.TargetKind.OpenFolder, folder), target);
    }

    [Fact]
    public void Several_outputs_open_the_folder_that_holds_them()
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "a");
        var b = d.File("b.txt", "b");

        var target = OpenOutputsNotice.TargetFor([a, b]);
        Assert.Equal(new OpenOutputsNotice.Target(OpenOutputsNotice.TargetKind.OpenFolder, d.Path), target);
    }

    [Fact]
    public void No_outputs_have_no_target()
    {
        Assert.Null(OpenOutputsNotice.TargetFor([]));
    }

    [Fact]
    public void One_file_output_is_the_open_with_target()
    {
        using var d = new TestDir();
        var made = d.File("made.txt", "as the run left it");

        Assert.Equal(made, OpenOutputsNotice.OpenWithTarget([made]));
    }

    [Fact]
    public void A_folder_output_has_no_open_with_target()
    {
        using var d = new TestDir();
        var folder = Path.Combine(d.Path, "frames");
        Directory.CreateDirectory(folder);

        Assert.Null(OpenOutputsNotice.OpenWithTarget([folder]));
    }

    [Fact]
    public void Several_outputs_have_no_open_with_target()
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "a");
        var b = d.File("b.txt", "b");

        Assert.Null(OpenOutputsNotice.OpenWithTarget([a, b]));
    }

    [Fact]
    public void A_missing_file_or_no_outputs_have_no_open_with_target()
    {
        using var d = new TestDir();
        var missing = Path.Combine(d.Path, "gone.txt");

        Assert.Null(OpenOutputsNotice.OpenWithTarget([missing]));
        Assert.Null(OpenOutputsNotice.OpenWithTarget([]));
    }

    // ── Wiring and keyboard access, read from source like UndoNoticeTests ────

    static string SourceDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src", "CtxDrop");
        }
    }

    [Fact]
    public void The_done_notice_wires_the_button_to_the_rule_and_the_shell()
    {
        var menu = File.ReadAllText(Path.Combine(SourceDir, "UI", "MenuForm.cs"));
        Assert.Contains("OpenOutputsNotice.OutputsForRun", menu);
        Assert.Contains("OpenOutputsNotice.TargetFor", menu);
        Assert.Contains("Loc.T(\"button.openOutputs\"", menu);
        Assert.Contains("ShellOps.Reveal", menu);
        Assert.Contains("ShellOps.OpenFolder", menu);
        // The offer blocks the close-when-done auto-close, like the Undo offer does.
        Assert.Contains("openOutputs.Count == 0", menu);
    }

    [Fact]
    public void The_split_section_opens_a_menu_whose_item_calls_open_with()
    {
        var menu = File.ReadAllText(Path.Combine(SourceDir, "UI", "MenuForm.cs"));
        // The split section is gated on the rule's single-file target.
        Assert.Contains("OpenOutputsNotice.OpenWithTarget", menu);
        Assert.Contains("Loc.T(\"menu.openWith\"", menu);
        Assert.Contains("ShellOps.OpenWith", menu);
        // The arrow is its own tab stop, right after the main button's.
        Assert.Contains("arrow.TabIndex", menu);

        var shell = File.ReadAllText(Path.Combine(SourceDir, "Platform", "ShellOps.cs"));
        Assert.Contains("OpenWith.exe", shell);
        // The file path travels in the argument list, never in a shell string.
        Assert.Contains("psi.ArgumentList.Add(path)", shell);
    }

    public static IEnumerable<object[]> Languages()
    {
        yield return ["en"];
        foreach (var l in Loc.Languages.Where(l => l.Code != "en")) yield return [l.Code];
    }

    static Dictionary<string, string> Table(string code) =>
        code == "en" ? LocalizationTests.EnglishKeys().Simple
        : JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(SourceDir, "Localization", code + ".json")))!;

    static char? Mnemonic(string text)
    {
        for (int i = 0; i + 1 < text.Length; i++)
            if (text[i] == '&' && text[i + 1] != '&') return char.ToLowerInvariant(text[i + 1]);
        return null;
    }

    [Theory, MemberData(nameof(Languages))]
    public void Open_outputs_button_mnemonic_exists_and_never_clashes_on_the_done_surface(string code)
    {
        var table = Table(code);
        var text = table["button.openOutputs"];
        Assert.True(text.Count(c => c == '&') == 1, $"{code}:button.openOutputs needs exactly one mnemonic marker: \"{text}\"");
        var letter = Mnemonic(text);
        Assert.True(letter != null, $"{code}:button.openOutputs has no mnemonic letter: \"{text}\"");
        // The other buttons on the done surface: none may take the same letter.
        foreach (var key in new[] { "button.close", "button.undo", "button.copyPath", "button.copyPaths" })
            Assert.NotEqual(letter, Mnemonic(table[key]));
    }

    [Fact]
    public void The_dropdown_lists_the_pins_and_the_pin_actions()
    {
        var menu = File.ReadAllText(Path.Combine(SourceDir, "UI", "MenuForm.cs"));
        // The pins come from the saved list, cleaned by the rule, and a pin click
        // starts the program through the shell with the rule's argv.
        Assert.Contains("ProgramPins.Clean", menu);
        Assert.Contains("ProgramPins.ArgsFor", menu);
        Assert.Contains("ShellOps.StartProgram", menu);
        // Pinning goes through the rule, whose result names the refusal notes.
        Assert.Contains("ProgramPins.TryAdd", menu);
        Assert.Contains("Loc.T(\"menu.pinProgram\"", menu);
        Assert.Contains("Loc.T(\"menu.removePin\"", menu);
        Assert.Contains("Loc.T(\"done.pinNotExe\"", menu);
        Assert.Contains("Loc.T(\"done.pinDuplicate\"", menu);
        Assert.Contains("Loc.F(\"done.pinFull\"", menu);
        // Pins persist through the normal settings path.
        Assert.Contains("SettingsStore.Update", menu);
    }

    [Theory, MemberData(nameof(Languages))]
    public void Dropdown_item_mnemonics_exist_and_never_clash_with_each_other(string code)
    {
        var table = Table(code);
        var letters = new List<char?>();
        foreach (var key in new[] { "menu.openWith", "menu.pinProgram", "menu.removePin" })
        {
            var text = table[key];
            Assert.True(text.Count(c => c == '&') == 1, $"{code}:{key} needs exactly one mnemonic marker: \"{text}\"");
            var letter = Mnemonic(text);
            Assert.True(letter != null, $"{code}:{key} has no mnemonic letter: \"{text}\"");
            letters.Add(letter);
        }
        // The dropdown's fixed items share one surface: no two may take the same letter.
        Assert.Equal(letters.Count, letters.Distinct().Count());
    }

    [Theory, MemberData(nameof(Languages))]
    public void Open_with_item_mnemonic_exists_and_never_clashes_on_the_dropdown(string code)
    {
        var table = Table(code);
        var text = table["menu.openWith"];
        Assert.True(text.Count(c => c == '&') == 1, $"{code}:menu.openWith needs exactly one mnemonic marker: \"{text}\"");
        var letter = Mnemonic(text);
        Assert.True(letter != null, $"{code}:menu.openWith has no mnemonic letter: \"{text}\"");
        // The dropdown holds this one item, so no other letter on its surface can clash.
    }
}
