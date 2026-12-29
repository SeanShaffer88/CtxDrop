using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>A run interrupted by an app restart; paths and parameters stay on this computer.</summary>
public sealed class PendingRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ActionId { get; set; } = "";
    public List<string> Paths { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = [];
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>An explicitly chosen output directory. Null keeps the ordinary Settings output route.</summary>
    public string? OutputDirectory { get; set; }
    public Dictionary<string, InputOrigin> Origins { get; set; } = [];
    // An explicit history/result retry gets these local guards only until the new menu opens.
    // Once started, it journals as a new, ordinary run. Never put the guard in serialized data.
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<string, InputFingerprint>? RetryInputs { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal RunOutputRoute? RetryRoute { get; init; }
}

/// <summary>Small atomic journal so an interrupted action can be explicitly resumed or discarded.</summary>
public static class PendingRuns
{
    static readonly object Gate = new();
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static IReadOnlyList<PendingRun> Load(string? path = null)
    {
        path ??= AppPaths.QueueFile;
        lock (Gate)
        {
            try { return Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Reading the saved queue failed", ex);
                return [];
            }
        }
    }

    public static bool Save(PendingRun run, string? path = null)
    {
        // Private inputs are entered for each run. They are never persisted or automatically resumed.
        if (ActionSafetyGate.Refusal(run.ActionId) is not null || string.Equals(run.ActionId, TarBrowse.ActionId, StringComparison.OrdinalIgnoreCase) ||
            SensitiveParameters.HasSensitiveParameters(run.ActionId, run.Parameters)) return false;
        path ??= AppPaths.QueueFile;
        lock (Gate)
        {
            try
            {
                var runs = Read(path);
                runs.RemoveAll(x => x.Id == run.Id);
                runs.Add(run);
                if (runs.Count > 20) runs = runs.TakeLast(20).ToList();
                Write(runs, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Saving the queue failed", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Narrows a saved run to the named files, in the run's own order; a run
    /// left with no files is removed. Files the run does not hold are never
    /// added. A run that is not there is already in the state this asks for.
    /// </summary>
    public static bool KeepOnly(string id, IReadOnlyCollection<string> keep, string? path = null)
    {
        path ??= AppPaths.QueueFile;
        lock (Gate)
        {
            try
            {
                var runs = Read(path);
                var run = runs.FirstOrDefault(x => x.Id == id);
                if (run is null) return true;
                var keepSet = new HashSet<string>(keep, PathIdentity.Comparer);
                run.Paths = run.Paths.Where(p => keepSet.Contains(p)).ToList();
                if (run.Paths.Count == 0) runs.Remove(run);
                Write(runs, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Updating the saved queue failed", ex);
                return false;
            }
        }
    }

    public static bool Remove(string id, string? path = null)
    {
        path ??= AppPaths.QueueFile;
        lock (Gate)
        {
            try
            {
                var runs = Read(path);
                if (runs.RemoveAll(x => x.Id == id) == 0) return true;
                Write(runs, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Updating the saved queue failed", ex);
                return false;
            }
        }
    }

    static List<PendingRun> Read(string path)
    {
        if (!File.Exists(path)) return [];
        var runs = JsonSerializer.Deserialize<List<PendingRun>>(File.ReadAllText(path), Json) ?? [];
        foreach (var run in runs.Where(r=>r is not null)) {run.Parameters??=[];run.Origins??=[];}
        return runs.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Id)
            && !string.IsNullOrWhiteSpace(r.ActionId) && r.Paths is { Count: > 0 }).ToList();
    }

    static void Write(List<PendingRun> runs, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(runs, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
