namespace CtxDrop.Tests;

/// <summary>
/// The catalog overlay: descriptors generated from the live registry must stay lint-clean,
/// keep the registry's ids, and honor pack switches. Template tests use a pathological
/// filename to prove argv stays an array (no shell to inject into).
/// </summary>
public class CatalogTests
{
    static readonly Settings Default = new();

    [Fact]
    public void CatalogMatchesRegistryAndIsLintClean()
    {
        var registry = ActionRegistry.Create(Default);
        var catalog = ActionCatalog.BuildAll(Default);
        Assert.Equal(registry.Count, catalog.Count);
        Assert.Equal(registry.Select(a => a.Id).OrderBy(x => x), catalog.Select(d => d.Id).OrderBy(x => x));
        Assert.Empty(ActionCatalog.Lint(catalog));
    }

    [Fact]
    public void CatalogIncludesTheDescriptorDrivenOpusRows()
    {
        var catalog = ActionCatalog.BuildAll(Default);
        var opus = catalog.Where(d => d.Id.EndsWith(".opus")).ToList();
        Assert.Equal(2, opus.Count);
        Assert.All(opus, d =>
        {
            Assert.Equal(ActionKind.ExternalCli, d.Kind);
            Assert.Equal(Capability.Ffmpeg, d.Requires);
            Assert.Equal("media", d.PackId);
        });
    }

    [Fact]
    public void DisablingAPackRemovesOnlyItsActions()
    {
        var s = new Settings { DisabledPacks = ["media"] };
        s.Normalize();
        var catalog = ActionCatalog.BuildAll(s);
        Assert.DoesNotContain(catalog, d => d.PackId == "media");
        Assert.Contains(catalog, d => d.Id == "file.hash");
        Assert.Contains(catalog, d => d.PackId == "docs");
    }

    [Fact]
    public void OldConfigWithoutPackKeysKeepsEverything()
    {
        // A pre-catalog config deserializes with the defaults: all packs on.
        var missing = Path.Combine(Path.GetTempPath(), "ctxdrop-" + Guid.NewGuid().ToString("N"), "config.json");
        var s = SettingsStore.Load(missing).Settings;
        Assert.Contains("*", s.EnabledPacks);
        Assert.Empty(s.DisabledPacks);
        Assert.NotEmpty(ActionCatalog.BuildAll(s));
    }

    [Fact]
    public void TemplateKeepsPathologicalFilenameAsOneArgvElement()
    {
        var d = ExternalActions.ExtraRows[0];
        var argv = ActionTemplate.Resolve(d, @"C:\in\a b; rm -rf .mp4", @"C:\out\a b; rm -rf .opus",
            new Dictionary<string, string>());
        Assert.Equal(10, argv.Count);
        Assert.Equal(@"C:\in\a b; rm -rf .mp4", argv[1]);
        Assert.Equal(@"C:\out\a b; rm -rf .opus", argv[^1]);
        Assert.Equal("128k", argv[^2]); // {opt.bitrate:128k} fell back to its default
    }

    [Fact]
    public void TemplateUsesProvidedOptionOverDefault()
    {
        var d = ExternalActions.ExtraRows[0];
        var argv = ActionTemplate.Resolve(d, "in.mp3", "out.opus",
            new Dictionary<string, string> { ["bitrate"] = "96k" });
        Assert.Contains("96k", argv);
        Assert.DoesNotContain("128k", argv);
    }

    [Fact]
    public void ToolCatalogFfmpegIsThePinnedBuild()
    {
        Assert.Equal(FfmpegInstaller.Pinned.Url, ToolCatalog.Ffmpeg.DownloadUrl);
        Assert.Equal(FfmpegInstaller.Pinned.Sha256, ToolCatalog.Ffmpeg.Sha256);
        Assert.Equal(FfmpegInstaller.Pinned.Size, ToolCatalog.Ffmpeg.ApproxBytes);
        Assert.Null(ToolCatalog.LibreOffice.DownloadUrl); // located, never downloaded
        Assert.All(ToolCatalog.All, dep =>
        {
            if (dep.DownloadUrl is not null) Assert.NotNull(dep.Sha256);
        });
    }

    [Fact]
    public void CapabilityRegistryAlwaysHasNone()
    {
        var caps = new CapabilityRegistry(Default);
        Assert.True(caps.IsAvailable(Capability.None));
        var evaluated = caps.Evaluate(ActionCatalog.BuildAll(Default));
        Assert.All(evaluated.Where(e => e.Descriptor.Requires == Capability.None), e => Assert.True(e.Available));
    }

    [Fact]
    public void LowMemoryLimitsAreStricterThanDefault()
    {
        var s = new Settings { LowMemoryMode = true };
        var low = PerformanceLimits.FromSettings(s);
        var normal = PerformanceLimits.FromSettings(new Settings());
        Assert.Equal(1, low.MaxParallelJobs);
        Assert.True(low.MaxInputFileBytes < normal.MaxInputFileBytes);
        Assert.True(low.MaxFolderFiles < normal.MaxFolderFiles);
    }

    [Fact]
    public void PerformanceGuardWarnsOnOversizedDrop()
    {
        var guard = new PerformanceGuard(new PerformanceLimits(1, 1024, 10));
        var items = new[]
        {
            new InputItem { Path = "big.bin", BaseDir = "", Size = 2048 },
        };
        Assert.NotNull(guard.CheckItems(items));
        Assert.Null(guard.CheckItems([new InputItem { Path = "small.bin", BaseDir = "", Size = 10 }]));
        Assert.Null(guard.Check([]));
    }
}
