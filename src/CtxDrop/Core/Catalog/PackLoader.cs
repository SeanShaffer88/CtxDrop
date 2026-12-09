using System.Reflection;
using System.Runtime.Loader;

namespace CtxDrop.Core;

/// <summary>One loaded external pack: its identity and the rows that passed validation.</summary>
public sealed record LoadedPack(CtxDropPack Info, IReadOnlyList<ActionDescriptor> Rows, string AssemblyPath);

/// <summary>The outcome of a pack-folder scan: the packs that loaded and one diagnostic per problem.</summary>
public sealed record PackLoadResult(IReadOnlyList<LoadedPack> Packs, IReadOnlyList<string> Diagnostics)
{
    public static readonly PackLoadResult Empty = new([], []);
}

/// <summary>
/// Loads external packs from the pack folder: <see cref="Settings.PluginDirectory"/> when set,
/// otherwise a <c>packs</c> folder beside config.json. An empty-string PluginDirectory
/// disables external packs entirely. Each assembly loads into its own collectible
/// <see cref="AssemblyLoadContext"/>; the CtxDrop contract assembly is shared with the host
/// so <see cref="ICtxDropPack"/> identity matches. A pack that fails to load, declares a
/// native row, or reuses an existing action id contributes nothing and leaves a diagnostic
/// (shown by <c>CtxDrop.exe deps</c>) instead of breaking the app. Assembly discovery is
/// cached per folder fingerprint; row validation runs on every call, so id-collision checks
/// always see the caller's current reserved set.
/// </summary>
public static class PackLoader
{
    private sealed record RawPack(CtxDropPack Info, IReadOnlyList<ActionDescriptor> Declared, string AssemblyPath);
    private sealed record RawScan(IReadOnlyList<RawPack> Packs, IReadOnlyList<string> Diagnostics);

    private static readonly object Gate = new();
    private static string? _cachedKey;
    private static RawScan _cached = new([], []);

    /// <summary>The folder external packs load from for these settings, or null when disabled.</summary>
    public static string? DirectoryFor(Settings settings)
    {
        if (settings.PluginDirectory is { } dir)
            return string.IsNullOrWhiteSpace(dir) ? null : Environment.ExpandEnvironmentVariables(dir.Trim());
        return Path.Combine(AppPaths.ConfigDir, "packs");
    }

    /// <summary>Loads every valid pack in the folder.</summary>
    /// <param name="reservedIds">Action ids already taken by built-in rows; pack rows may not reuse them.</param>
    public static PackLoadResult Load(Settings settings, ISet<string>? reservedIds = null)
    {
        var dir = DirectoryFor(settings);
        if (dir is null || !Directory.Exists(dir)) return PackLoadResult.Empty;

        var files = Directory.EnumerateFiles(dir, "*.dll", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) return PackLoadResult.Empty;

        var key = string.Join("|", files.Select(f =>
        {
            var fi = new FileInfo(f);
            return $"{f}:{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        }));
        RawScan scan;
        lock (Gate)
        {
            if (_cachedKey == key) scan = _cached;
            else { scan = Scan(files); _cachedKey = key; _cached = scan; }
        }

        var taken = reservedIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(reservedIds, StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<string>(scan.Diagnostics);
        var packs = new List<LoadedPack>();
        foreach (var raw in scan.Packs)
        {
            var rows = Validate(raw, taken, diagnostics);
            if (rows.Count > 0)
            {
                packs.Add(new LoadedPack(raw.Info, rows, raw.AssemblyPath));
                foreach (var r in rows) taken.Add(r.Id);
            }
        }
        return new PackLoadResult(packs, diagnostics);
    }

    private static RawScan Scan(List<string> files)
    {
        var packs = new List<RawPack>();
        var diagnostics = new List<string>();
        foreach (var file in files)
        {
            try
            {
                var alc = new PackLoadContext(file);
                var asm = alc.LoadFromAssemblyPath(file);
                foreach (var type in PackTypes(asm))
                {
                    if (Activator.CreateInstance(type) is not ICtxDropPack pack)
                    {
                        diagnostics.Add($"{Path.GetFileName(file)}: '{type.FullName}' could not be created (needs a public parameterless constructor).");
                        continue;
                    }
                    IReadOnlyList<ActionDescriptor> declared;
                    try { declared = pack.Actions.ToList(); }
                    catch (Exception ex)
                    {
                        diagnostics.Add($"{Path.GetFileName(file)}: pack '{pack.Info.Id}' threw while listing actions ({ex.Message}).");
                        continue;
                    }
                    packs.Add(new RawPack(pack.Info, declared, file));
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add($"{Path.GetFileName(file)}: failed to load ({ex.GetType().Name}: {ex.Message})");
            }
        }
        foreach (var d in diagnostics) Log.Info("Pack: " + d);
        return new RawScan(packs, diagnostics);
    }

    private static IEnumerable<Type> PackTypes(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }
        return types.Where(t => t is { IsAbstract: false, IsInterface: false }
            && typeof(ICtxDropPack).IsAssignableFrom(t));
    }

    /// <summary>
    /// Keeps only the rows a pack may contribute: external-CLI kind, lint-clean, unique ids,
    /// and the pack id forced to the pack's own id. Every rejected row leaves a diagnostic.
    /// </summary>
    private static List<ActionDescriptor> Validate(RawPack raw, ISet<string> taken, List<string> diagnostics)
    {
        var name = Path.GetFileName(raw.AssemblyPath);
        var rows = new List<ActionDescriptor>();
        foreach (var row in raw.Declared)
        {
            if (row.Kind != ActionKind.ExternalCli)
            { diagnostics.Add($"{name}: '{row.Id}' rejected - packs may only add external-CLI actions."); continue; }
            if (taken.Contains(row.Id) || rows.Any(r => r.Id == row.Id))
            { diagnostics.Add($"{name}: '{row.Id}' rejected - the id is already used by another action."); continue; }
            var forced = row with { PackId = raw.Info.Id };
            var problems = ActionCatalog.Lint([forced]);
            if (problems.Count > 0)
            { diagnostics.Add($"{name}: '{row.Id}' rejected - {string.Join("; ", problems)}"); continue; }
            rows.Add(forced);
        }
        if (rows.Count == 0 && raw.Declared.Count > 0)
            diagnostics.Add($"{name}: pack '{raw.Info.Id}' contributed no usable actions.");
        return rows;
    }

    /// <summary>Per-assembly load context: dependencies resolve beside the pack, the host's CtxDrop assembly is shared.</summary>
    private sealed class PackLoadContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);

        protected override Assembly? Load(AssemblyName name)
        {
            // The contract lives in the host assembly; sharing it is what makes the
            // pack's ICtxDropPack the same type as ours.
            if (name.Name == typeof(ICtxDropPack).Assembly.GetName().Name)
                return typeof(ICtxDropPack).Assembly;
            var p = _resolver.ResolveAssemblyToPath(name);
            return p is null ? null : LoadFromAssemblyPath(p);
        }

        protected override IntPtr LoadUnmanagedDll(string name)
        {
            var p = _resolver.ResolveUnmanagedDllToPath(name);
            return p is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(p);
        }
    }
}
