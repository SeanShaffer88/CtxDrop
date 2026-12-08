namespace CtxDrop.Tests;

/// <summary>A fixture pack compiled into the test assembly; the loader tests copy this
/// assembly into a temp folder and load it back as an external pack.</summary>
public sealed class FixturePack : ICtxDropPack
{
    public CtxDropPack Info { get; } = new("fixture", "Fixture pack", [Sections.Video], [ToolCatalog.Ffmpeg]);

    public IEnumerable<ActionDescriptor> Actions
    {
        get
        {
            // One valid row.
            yield return new ActionDescriptor("sample.ping", "Sample ping", Sections.Video, "fixture",
                [".mp4"], Capability.Ffmpeg, ActionKind.ExternalCli,
                Argv: ["-i", "{in}", "-c", "copy", "{out}"], OutputExtension: "mkv");
            // One row reusing a built-in id - must be rejected.
            yield return new ActionDescriptor("file.hash", "Collision", Sections.Video, "fixture",
                [".mp4"], Capability.Ffmpeg, ActionKind.ExternalCli,
                Argv: ["-i", "{in}", "{out}"], OutputExtension: "mkv");
            // One native row - packs may not contribute those.
            yield return new ActionDescriptor("sample.native", "Native", Sections.Video, "fixture",
                [".mp4"], Capability.None, ActionKind.Native, NativeHandlerId: "sample.native");
        }
    }
}

/// <summary>
/// External pack loading: assemblies are discovered in the pack folder, only external-CLI
/// rows survive validation, id collisions and broken assemblies become diagnostics.
/// </summary>
public class PackLoaderTests
{
    private static string PackDirWithFixture()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctxdrop-packs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(typeof(FixturePack).Assembly.Location, Path.Combine(dir, "FixturePack.dll"));
        return dir;
    }

    [Fact]
    public void LoadsValidRowsAndRejectsTheRest()
    {
        var dir = PackDirWithFixture();
        var settings = new Settings { PluginDirectory = dir };
        var reserved = ActionRegistry.Create(new Settings { PluginDirectory = "" })
            .Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = PackLoader.Load(settings, reserved);

        var pack = Assert.Single(result.Packs);
        Assert.Equal("fixture", pack.Info.Id);
        var row = Assert.Single(pack.Rows);
        Assert.Equal("sample.ping", row.Id);
        Assert.Equal("fixture", row.PackId);
        Assert.Contains(result.Diagnostics, d => d.Contains("file.hash"));
        Assert.Contains(result.Diagnostics, d => d.Contains("sample.native"));
    }

    [Fact]
    public void RegistryIncludesPackRowsAndPackFilterApplies()
    {
        var dir = PackDirWithFixture();
        var withPack = ActionRegistry.Create(new Settings { PluginDirectory = dir });
        Assert.Contains(withPack, a => a.Id == "sample.ping");

        var disabled = ActionRegistry.Create(new Settings { PluginDirectory = dir, DisabledPacks = ["fixture"] });
        Assert.DoesNotContain(disabled, a => a.Id == "sample.ping");
    }

    [Fact]
    public void BrokenAssemblyBecomesADiagnosticNotACrash()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctxdrop-packs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Broken.dll"), "this is not an assembly");
        var result = PackLoader.Load(new Settings { PluginDirectory = dir });
        Assert.Empty(result.Packs);
        Assert.Contains(result.Diagnostics, d => d.Contains("Broken.dll"));
    }

    [Fact]
    public void EmptyPluginDirectoryDisablesPacks()
    {
        Assert.Null(PackLoader.DirectoryFor(new Settings { PluginDirectory = "" }));
        Assert.Empty(PackLoader.Load(new Settings { PluginDirectory = "" }).Packs);
    }
}
