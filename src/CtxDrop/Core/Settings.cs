using System.Text.Json;
using System.Text.Json.Serialization;

namespace CtxDrop.Core;

public sealed class Settings
{
    /// <summary>"beside" (next to the source), "subfolder" (SubfolderName next to the source) or "folder" (OutputFolder).</summary>
    public string OutputLocation { get; set; } = "beside";
    public string SubfolderName { get; set; } = "CtxDrop";
    public string? OutputFolder { get; set; }

    // Execution overrides change only these two scalar settings, not the caller's saved defaults.
    internal Settings WithOutputDirectory(string directory)
    {
        var copy = (Settings)MemberwiseClone();
        copy.OutputLocation = "folder";
        copy.OutputFolder = directory;
        return copy;
    }

    public bool CloseOnFocusLoss { get; set; } = true;
    public bool CloseWhenDone { get; set; }
    public string? FfmpegPath { get; set; }
    /// <summary>LibreOffice's soffice.com/.exe (or its program folder) when it isn't in the usual place.</summary>
    public string? OfficePath { get; set; }
    public int MaxParallelJobs { get; set; } = 2;
    public int JpegQuality { get; set; } = 90;
    public int MaxFolderFiles { get; set; } = 2000;

    /// <summary>UI language: "auto" (Windows display language) or a code from <see cref="Loc.Languages"/>.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>UI look for the windows and menus: system, one of six design themes, or a compatible older choice.</summary>
    public string Theme { get; set; } = "system";
    /// <summary>UI look for the drop target only: system (the default), graphite or any of the app themes.
    /// Empty = unset; Normalize settles an unset or unknown value on system.</summary>
    public string TileTheme { get; set; } = "";
    /// <summary>Background tint opacity over Windows glass, from 40 to 95 percent. Text remains opaque.</summary>
    public int GlassBackgroundOpacity { get; set; } = 80;
    /// <summary>Custom accent color as "#RRGGBB"; empty = no custom accent, so each theme
    /// paints with its own accent (the Windows accent where a theme carries none).</summary>
    public string Accent { get; set; } = "";

    public DropTargetSettings DropTarget { get; set; } = new();

    /// <summary>The watch rules: while the app runs, new files in each rule's folder run through its action.</summary>
    public List<WatchSettings> WatchRules { get; set; } = [];

    /// <summary>The single watch rule saved by v0.17.0 and earlier. Normalize() folds it into
    /// <see cref="WatchRules"/> and clears it, so the old shape is read once and never written back.</summary>
    public WatchSettings? Watch { get; set; }

    /// <summary>Action packs to load ("*" = all, the default). Packs organize actions; disabling one hides its actions.</summary>
    public List<string> EnabledPacks { get; set; } = ["*"];
    /// <summary>Pack ids to hide even when enabled (wins over <see cref="EnabledPacks"/>).</summary>
    public List<string> DisabledPacks { get; set; } = [];
    /// <summary>Folder scanned for external pack assemblies (see PackLoader). Null = a "packs" folder beside config.json; empty string disables external packs.</summary>
    public string? PluginDirectory { get; set; }
    /// <summary>Configured paths for optional tools, by tool id (see ToolCatalog), e.g. { "pandoc": "C:\\tools\\pandoc.exe" }.</summary>
    public Dictionary<string, string> DependencyPaths { get; set; } = [];
    public List<MoveLocation> MoveLocations { get; set; } = [];
    public List<string> HiddenMoveDefaults { get; set; } = [];
    /// <summary>Low-memory mode: one job at a time and lower input limits (see PerformanceLimits).</summary>
    public bool LowMemoryMode { get; set; }

    /// <summary>Where the undo backups live; null = "Backups" under the local data folder.
    /// The folder is the user's to open, move, and clean out — see docs/BACKUPS.md.</summary>
    public string? BackupDirectory { get; set; }
    /// <summary>Batches older than this are removed by retention after each run.</summary>
    public int BackupRetentionDays { get; set; } = 30;
    /// <summary>Size cap for the whole backup store; the oldest batches go first.</summary>
    public int BackupMaxSizeMb { get; set; } = 2048;
    public List<CustomActionDef> CustomActions { get; set; } = [];
    /// <summary>Saved action chains: named step lists the menu offers as single actions (see <see cref="ActionChains"/>).</summary>
    public List<ChainDef> Chains { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> LastParams { get; set; } = [];
    public Dictionary<string, List<ParameterPreset>> ParameterPresets { get; set; } = [];
    /// <summary>Favorite action ids, marked on their existing menu paths without flat promotion.</summary>
    public List<string> PinnedActions { get; set; } = [];
    /// <summary>Programs pinned to the done notice's Open menu (see <see cref="ProgramPins"/>): a finished run's outputs open in one click.</summary>
    public List<PinnedProgram> PinnedPrograms { get; set; } = [];
    /// <summary>Action ids the user ran, newest first, capped at <see cref="ActionLists.MaxRecent"/>; recorded without changing menu hierarchy.</summary>
    public List<string> RecentActions { get; set; } = [];
    /// <summary>Action ids left out of the menu (right-click → Show hidden actions brings them back).</summary>
    public List<string> HiddenActions { get; set; } = [];
    /// <summary>The most recent action run, on any surface; always the head of <see cref="RecentActions"/>.</summary>
    public string? LastAction { get; set; }
    /// <summary>Global hotkey that shows or hides the drop box: a <see cref="HotkeyChord"/> id, or "off".</summary>
    public string Hotkey { get; set; } = HotkeyChord.DefaultId;
    /// <summary>Separate opt-in native Explorer/desktop held-shortcut file click.</summary>
    public FileClickSettings FileClick { get; set; } = new();

    /// <summary>Set when config.json couldn't be parsed: we then never write over the user's file.</summary>
    [JsonIgnore] public bool LoadFailed { get; set; }

    public void Normalize()
    {
        FileClick ??= new();
        FileClick.Normalize();
        OutputLocation = OutputLocation?.Trim().ToLowerInvariant() is "subfolder" or "folder" ? OutputLocation.Trim().ToLowerInvariant() : "beside";
        if (string.IsNullOrWhiteSpace(SubfolderName)) SubfolderName = "CtxDrop";
        MaxParallelJobs = Math.Clamp(MaxParallelJobs, 1, 16);
        JpegQuality = Math.Clamp(JpegQuality, 1, 100);
        MaxFolderFiles = Math.Clamp(MaxFolderFiles, 1, 100_000);
        DropTarget ??= new();
        WatchRules = (WatchRules ?? []).Where(r => r is not null).ToList();
        foreach (var rule in WatchRules) NormalizeWatchRule(rule);
        // Migrate the single rule older versions saved: it joins the list once, and the
        // legacy property is cleared so the old shape is never written back. A rule that
        // was never filled in (no folder, no action) is not migrated — it would be junk.
        if (Watch is { } legacy)
        {
            NormalizeWatchRule(legacy);
            bool used = legacy.Folder.Length > 0 || legacy.ActionId.Length > 0;
            bool present = WatchRules.Any(r => r.Folder == legacy.Folder && r.ActionId == legacy.ActionId
                && r.Preset == legacy.Preset && r.Enabled == legacy.Enabled);
            if (used && !present) WatchRules.Add(legacy);
            Watch = null;
        }
        EnabledPacks = (EnabledPacks ?? ["*"]).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim().ToLowerInvariant()).ToList();
        if (EnabledPacks.Count == 0) EnabledPacks = ["*"];
        DisabledPacks = (DisabledPacks ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim().ToLowerInvariant()).ToList();
        DependencyPaths ??= [];
        MoveDestinations.Normalize(this);
        CustomActions ??= [];
        Chains ??= [];
        var chainIds = new HashSet<string>(StringComparer.Ordinal);
        Chains.RemoveAll(c => c is null || string.IsNullOrWhiteSpace(c.Name) || !chainIds.Add(ActionChains.IdFor(c.Name)));
        foreach (var chain in Chains)
        {
            chain.Name = chain.Name.Trim();
            chain.Steps ??= [];
            chain.Steps.RemoveAll(st => st is null || string.IsNullOrWhiteSpace(st.ActionId));
            foreach (var step in chain.Steps)
            {
                step.ActionId = step.ActionId.Trim();
                step.Preset = string.IsNullOrWhiteSpace(step.Preset) ? null : step.Preset.Trim();
            }
        }
        LastParams ??= [];
        ParameterPresets ??= [];
        foreach (var presets in ParameterPresets.Values)
        {
            presets.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Name) || p.Values is null);
            foreach (var preset in presets) preset.Name = preset.Name.Trim();
        }
        PinnedActions = (PinnedActions ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        PinnedPrograms = ProgramPins.Clean(PinnedPrograms ?? []);
        RecentActions = (RecentActions ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Take(ActionLists.MaxRecent).ToList();
        HiddenActions = (HiddenActions ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        Hotkey = HotkeyChord.Normalize(Hotkey);
        Language = Loc.Normalize(Language) ?? "auto";
        Theme = string.IsNullOrWhiteSpace(Theme) ? "system" : Theme.Trim().ToLowerInvariant();
        TileTheme = NormalizeTileTheme(TileTheme);
        GlassBackgroundOpacity = Math.Clamp(GlassBackgroundOpacity, 40, 95);
        Accent = NormalizeAccent(Accent);
        DropTarget.Opacity = Math.Clamp(DropTarget.Opacity, 25, 100);
        DropTarget.Style = DropBoxStyle.Normalize(DropTarget.Style);
        DropTarget.Edge = DropBoxStyle.NormalizeEdge(DropTarget.Edge);
        if (DropTarget.EdgeOffset is < 0) DropTarget.EdgeOffset = null; // a negative offset means "centered"
        DropTarget.Width = DropBoxStyle.ClampSize(DropTarget.Width);
        DropTarget.Height = DropBoxStyle.ClampSize(DropTarget.Height);
    }

    /// <summary>The tile theme ids: graphite plus the app themes (Theme.Names in the UI layer;
    /// KeyboardAccessTests pins the two lists together).</summary>
    static readonly HashSet<string> TileThemeIds = new(StringComparer.Ordinal)
        { "graphite", "system", "glass", "skeuomorphism", "flat", "neumorphism", "material", "polymorphism", "neubrutalism",
            "light", "dark", "amoled", "neon", "industrial", "contrast" };

    /// <summary>Settles a saved tile theme: an unset or unknown value follows the system theme and colors.</summary>
    internal static string NormalizeTileTheme(string? id)
    {
        var v = id?.Trim().ToLowerInvariant() ?? "";
        return TileThemeIds.Contains(v) ? v : "system";
    }

    /// <summary>Settles a saved accent: "#RRGGBB", uppercased — or empty for no custom accent.</summary>
    static string NormalizeAccent(string? hex)
    {
        var v = hex?.Trim() ?? "";
        if (v.Length != 7 || v[0] != '#') return "";
        for (int i = 1; i < v.Length; i++) if (!Uri.IsHexDigit(v[i])) return "";
        return v.ToUpperInvariant();
    }

    static void NormalizeWatchRule(WatchSettings rule)
    {
        rule.Folder = rule.Folder?.Trim() ?? "";
        rule.ActionId = rule.ActionId?.Trim() ?? "";
        rule.Preset = string.IsNullOrWhiteSpace(rule.Preset) ? null : rule.Preset.Trim();
        rule.Match = rule.Match?.Trim() ?? "";
        // A watch with no folder or no action can never run; fall back to off, never to a guess.
        if (rule.Folder.Length == 0 || rule.ActionId.Length == 0) rule.Enabled = false;
    }
}

public sealed class DropTargetSettings
{
    /// <summary>Screen position of the floating target's top-left corner; null until the user places it.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool Locked { get; set; }
    public bool AlwaysOnTop { get; set; } = true;
    /// <summary>Use the notification area icon instead of the floating drop target.</summary>
    public bool UseSystemTray { get; set; }
    /// <summary>Keep the tray icon available while the drop box is shown or hidden.</summary>
    public bool TrayIconEnabled { get; set; }
    /// <summary>Window opacity in percent (25–100).</summary>
    public int Opacity { get; set; } = 100;
    /// <summary>Snap to screen edges and corners when dragged near them.</summary>
    public bool SnapToEdges { get; set; } = true;
    /// <summary>Visual design of the box: tile, edge or minimal (see DropBoxStyle).</summary>
    public string Style { get; set; } = DropBoxStyle.Tile;
    /// <summary>Box width in logical (96-DPI) pixels; the position lock also locks the size.</summary>
    public int Width { get; set; } = DropBoxStyle.DefaultSize;
    /// <summary>Box height in logical (96-DPI) pixels.</summary>
    public int Height { get; set; } = DropBoxStyle.DefaultSize;
    /// <summary>Whether the box paints its "Drop" label; the Minimal design never does.</summary>
    public bool ShowLabel { get; set; }
    /// <summary>The screen edge an Edge Tab docks to: left, right, top or bottom.</summary>
    public string Edge { get; set; } = "right";
    /// <summary>
    /// An Edge Tab's spot along its edge, in physical pixels from the working area's
    /// top (side edges) or left (top and bottom edges); null = centered on the edge.
    /// </summary>
    public int? EdgeOffset { get; set; }
}

/// <summary>One watch rule (see FolderWatchService): new files in <see cref="Folder"/> run through one action.</summary>
public sealed class WatchSettings
{
    public bool Enabled { get; set; }
    public string Folder { get; set; } = "";
    public string ActionId { get; set; } = "";
    /// <summary>Name of a saved parameter preset for the action; null = the action's last-used values.</summary>
    public string? Preset { get; set; }
    /// <summary>Which files the rule takes, as a comma-separated list: an extension
    /// (".png") or a name pattern ("IMG_*", with * and ?). Empty = every file.</summary>
    public string Match { get; set; } = "";
}

/// <summary>A user-defined command. Arguments are passed as an argv array; no shell is ever involved.</summary>
public sealed class CustomActionDef
{
    public string Title { get; set; } = "";
    /// <summary>Kinds ("video", "image", "audio", "archive", "text", "any") and/or extensions (".png").</summary>
    public List<string> AppliesTo { get; set; } = [];
    public string Exe { get; set; } = "";
    /// <summary>Placeholders: {input} {output} {inputDir} {name} {stem} {ext}.</summary>
    public List<string> Args { get; set; } = [];
    /// <summary>".png" etc. Null = same extension as the input. Empty string = the command writes no output file.</summary>
    public string? OutputExt { get; set; }
    public string OutputSuffix { get; set; } = "_custom";
}

public sealed class ParameterPreset
{
    public string Name { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = [];
}

/// <summary>One step of a chain: an action id, plus the saved parameter preset to run it
/// with (null = the action's last-used values, else its defaults — the watch's rule).</summary>
public sealed class ChainStep
{
    public string ActionId { get; set; } = "";
    public string? Preset { get; set; }
}

/// <summary>A saved action chain: a name and the steps to run in order, each step's
/// outputs feeding the next step's inputs. The registry turns each definition into one
/// action (see <see cref="ActionChains"/>), so a chain run is one job with one backup batch.</summary>
public sealed class ChainDef
{
    public string Name { get; set; } = "";
    public List<ChainStep> Steps { get; set; } = [];
}

public static class AppPaths
{
    public static string ExeDir => AppContext.BaseDirectory;

    /// <summary>
    /// The Data folder of a PortableApps package this exe belongs to, or null when it isn't in one.
    /// In the package layout the exe sits in &lt;root&gt;\App\CtxDrop and Data sits at the root; that
    /// folder is the one upgrades preserve, so it — not the App folder upgrades replace — holds the
    /// app's state. No marker file is involved.
    /// </summary>
    public static string? PortableAppsDataDir => PortableAppsDataDirFor(ExeDir);

    public static string? PortableAppsDataDirFor(string exeDir)
    {
        var appDir = Directory.GetParent(exeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (appDir is null || !string.Equals(appDir.Name, "App", StringComparison.OrdinalIgnoreCase)) return null;
        var root = appDir.Parent;
        if (root is null) return null;
        var data = Path.Combine(root.FullName, "Data");
        return Directory.Exists(data) ? data : null;
    }

    /// <summary>Portable mode: a file named CtxDrop.portable next to the exe keeps everything beside it,
    /// and running inside a PortableApps package is portable too (state in its Data folder).</summary>
    public static bool Portable => PortableAppsDataDir is not null || File.Exists(Path.Combine(ExeDir, "CtxDrop.portable"));

    public static string ConfigDir => PortableAppsDataDir ?? (Portable ? ExeDir : UserDirectory(config: true));

    public static string LocalDir => PortableAppsDataDir ?? (Portable ? ExeDir : UserDirectory(config: false));

    static string UserDirectory(bool config)
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(config ? Environment.SpecialFolder.ApplicationData : Environment.SpecialFolder.LocalApplicationData), "CtxDrop");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS()) return Path.Combine(profile, "Library", "Application Support", "CtxDrop");
        var xdg = Environment.GetEnvironmentVariable(config ? "XDG_CONFIG_HOME" : "XDG_DATA_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) && Path.IsPathFullyQualified(xdg)
            ? xdg : Path.Combine(profile, config ? ".config" : ".local/share");
        return Path.Combine(root, "CtxDrop");
    }

    public static string ConfigFile => Path.Combine(ConfigDir, "config.json");
    public static string ToolsDir => Path.Combine(LocalDir, "tools");
    public static string LogFile => Path.Combine(LocalDir, "run.log");
    public static string QueueFile => Path.Combine(LocalDir, "queue.json");
    public static string HistoryFile => Path.Combine(LocalDir, "runs.json");
    public static string TempDir => Portable ? Path.Combine(LocalDir, "temp") : Path.Combine(Path.GetTempPath(), "CtxDrop");
}

public static partial class SettingsStore
{
    static readonly object Gate = new();

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static (Settings Settings, string? Warning) Load(string? path = null) =>
        LoadCore(path, createIfMissing: true);

    internal static (Settings Settings, string? Warning) LoadReadOnly(string? path = null) =>
        LoadCore(path, createIfMissing: false);

    static (Settings Settings, string? Warning) LoadCore(string? path, bool createIfMissing)
    {
        path ??= AppPaths.ConfigFile;
        try
        {
            if (!File.Exists(path))
            {
                var fresh = new Settings { Theme = "glass", TileTheme = "glass", FileClick = new() { Enabled = true } };
                if (createIfMissing) TrySave(fresh, path);
                return (fresh, null);
            }
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new Settings();
            s.Normalize();
            SensitiveParameters.ScrubSettings(s);
            return (s, null);
        }
        catch (JsonException ex)
        {
            return (new Settings { LoadFailed = true },
                $"config.json has an error (line {ex.LineNumber + 1}). CtxDrop uses the default settings and does not save changes until you correct the error.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (new Settings { LoadFailed = true }, $"CtxDrop cannot read config.json ({ex.Message}). CtxDrop uses the default settings and does not save changes.");
        }
    }

    /// <summary>Atomic write (temp file + replace). Never overwrites a config we failed to parse.</summary>
    public static bool TrySave(Settings s, string? path = null) => Save(s, path) is null;

    /// <summary>Like <see cref="TrySave"/>, but says why the settings weren't written (null when they were).</summary>
    static string? Save(Settings s, string? path)
    {
        if (s.LoadFailed) return "config.json has an error, so CtxDrop does not write to it.";
        path ??= AppPaths.ConfigFile;
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                SensitiveParameters.ScrubSettings(s);
                File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
                File.Move(tmp, path, overwrite: true);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("Saving settings failed", ex);
                return $"CtxDrop cannot write config.json: {ex.Message}";
            }
        }
    }

    /// <summary>
    /// Re-reads the file and applies one change, so concurrent windows don't clobber each other. Returns why the
    /// change wasn't saved (config.json has an error, or can't be written), or null when it was.
    /// </summary>
    public static string? Update(Action<Settings> change, string? path = null)
    {
        lock (Gate)
        {
            var (s, warning) = Load(path);
            change(s);
            return s.LoadFailed ? warning : Save(s, path);
        }
    }
}
