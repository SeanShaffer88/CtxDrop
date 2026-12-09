using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The programs pinned to the done notice's Open menu: the list keeps only live,
/// unique exe paths up to the cap, a pick is refused with a named reason when it
/// is not a program, a duplicate, or over the cap, and a pin click builds its argv
/// from the run's outputs. The rule is ProgramPins over plain file-system reads,
/// so these tests run it without a window.
/// </summary>
public class PinnedProgramsTests
{
    static PinnedProgram Pin(string name, string exe) => new() { Name = name, Exe = exe };

    [Fact]
    public void Clean_keeps_live_unique_pins_in_order()
    {
        using var d = new TestDir();
        var a = d.File("a.exe", "a");
        var b = d.File("b.exe", "b");

        var clean = ProgramPins.Clean([Pin("A", a), Pin("B", b)]);
        Assert.Equal([a, b], clean.Select(p => p.Exe));
    }

    [Fact]
    public void Clean_drops_blank_entries_and_dead_paths()
    {
        using var d = new TestDir();
        var live = d.File("live.exe", "x");
        var dead = Path.Combine(d.Path, "gone.exe");

        var clean = ProgramPins.Clean([Pin("", live), Pin("No exe", "  "), Pin("Dead", dead), Pin("Live", live)]);
        Assert.Equal([live], clean.Select(p => p.Exe));
    }

    [Fact]
    public void Clean_drops_a_path_pinned_twice_without_case()
    {
        using var d = new TestDir();
        var exe = d.File("tool.exe", "x");

        var clean = ProgramPins.Clean([Pin("One", exe), Pin("Two", exe.ToUpperInvariant())]);
        Assert.Single(clean);
        Assert.Equal("One", clean[0].Name);
    }

    [Fact]
    public void Clean_caps_the_list_at_the_maximum()
    {
        using var d = new TestDir();
        var pins = Enumerable.Range(1, ProgramPins.MaxPins + 3)
            .Select(i => Pin($"P{i}", d.File($"p{i}.exe", "x"))).ToList();

        Assert.Equal(ProgramPins.MaxPins, ProgramPins.Clean(pins).Count);
    }

    [Fact]
    public void Settings_normalize_drops_dead_pins_at_load()
    {
        using var d = new TestDir();
        var live = d.File("live.exe", "x");
        var s = new Settings { PinnedPrograms = [Pin("Dead", Path.Combine(d.Path, "gone.exe")), Pin("Live", live)] };

        s.Normalize();
        Assert.Equal([live], s.PinnedPrograms.Select(p => p.Exe));
    }

    [Fact]
    public void TryAdd_adds_an_exe_with_its_file_name_when_it_has_no_product_name()
    {
        using var d = new TestDir();
        var exe = d.File("mytool.exe", "not a real program");
        var pins = new List<PinnedProgram>();

        Assert.Equal(ProgramPins.AddResult.Added, ProgramPins.TryAdd(pins, exe));
        Assert.Equal("mytool", pins[0].Name);
        Assert.Equal(exe, pins[0].Exe);
    }

    [Fact]
    public void TryAdd_refuses_a_file_that_is_not_an_exe()
    {
        using var d = new TestDir();
        var pins = new List<PinnedProgram>();

        Assert.Equal(ProgramPins.AddResult.NotExe, ProgramPins.TryAdd(pins, d.File("notes.txt", "x")));
        Assert.Empty(pins);
    }

    [Fact]
    public void TryAdd_refuses_a_duplicate_path()
    {
        using var d = new TestDir();
        var exe = d.File("tool.exe", "x");
        var pins = new List<PinnedProgram> { Pin("Tool", exe) };

        Assert.Equal(ProgramPins.AddResult.Duplicate, ProgramPins.TryAdd(pins, exe.ToUpperInvariant()));
        Assert.Single(pins);
    }

    [Fact]
    public void TryAdd_refuses_past_the_cap()
    {
        using var d = new TestDir();
        var pins = Enumerable.Range(1, ProgramPins.MaxPins)
            .Select(i => Pin($"P{i}", d.File($"p{i}.exe", "x"))).ToList();

        Assert.Equal(ProgramPins.AddResult.Full, ProgramPins.TryAdd(pins, d.File("extra.exe", "x")));
        Assert.Equal(ProgramPins.MaxPins, pins.Count);
    }

    [Fact]
    public void ArgsFor_passes_one_file_one_folder_or_every_output_in_order()
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "a");
        var b = d.File("b.txt", "b");
        var folder = Path.Combine(d.Path, "frames");
        Directory.CreateDirectory(folder);

        Assert.Equal([a], ProgramPins.ArgsFor([a]));
        Assert.Equal([folder], ProgramPins.ArgsFor([folder]));
        Assert.Equal([a, b], ProgramPins.ArgsFor([a, b]));
    }

    [Fact]
    public void ArgsFor_drops_outputs_gone_since_the_run()
    {
        using var d = new TestDir();
        var kept = d.File("kept.txt", "x");
        var gone = Path.Combine(d.Path, "gone.txt");

        Assert.Equal([kept], ProgramPins.ArgsFor([gone, kept]));
        Assert.Empty(ProgramPins.ArgsFor([gone]));
        Assert.Empty(ProgramPins.ArgsFor([]));
    }
}
