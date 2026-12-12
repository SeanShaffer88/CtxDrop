using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>What the folder watch is doing right now, in words the tray and the dialog can show.</summary>
public enum WatchState { Off, Watching, FolderMissing, Paused, Stopped }

/// <summary>
/// Decides when a file that just landed has finished arriving: its size must stay the
/// same for one quiet interval, and the wait gives up after a timeout. Pure logic over
/// (size, time) samples, so it is tested without real files or a real clock.
/// </summary>
public sealed class FileStability(TimeSpan quietInterval, TimeSpan timeout)
{
    public enum Verdict { Waiting, Ready, TimedOut }

    long _lastSize = -1;
    DateTime _firstSeen;
    DateTime _lastChange;
    bool _started;

    public Verdict Sample(long size, DateTime now)
    {
        if (!_started)
        {
            _started = true;
            _firstSeen = now;
            _lastChange = now;
            _lastSize = size;
            return Verdict.Waiting;
        }
        if (size != _lastSize)
        {
            _lastSize = size;
            _lastChange = now;
        }
        else if (now - _lastChange >= quietInterval)
        {
            return Verdict.Ready;
        }
        return now - _firstSeen >= timeout ? Verdict.TimedOut : Verdict.Waiting;
    }
}

/// <summary>The small pieces of the watch that are not the watcher itself.</summary>
public static class WatchFiles
{
    /// <summary>Files directly in the folder (subfolders are not watched), in name order.
    /// A missing or unreadable folder gives an empty list, never an error.</summary>
    public static List<string> TopLevelFiles(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.EnumerateFiles(folder)
                .Where(path => !IsOperationTemporary(path))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Listing the watch folder {folder} failed", ex);
            return [];
        }
    }

    /// <summary>The watch runs only actions with a background handler, and only on files they accept.</summary>
    public static bool Accepts(DropAction action, InputItem item) => !IsOperationTemporary(item.Path) && action.Run != null && action.Accepts(item);

    /// <summary>CtxDrop's unique transaction/staging names never trigger watched actions.</summary>
    public static bool IsOperationTemporary(string path)
    {
        string name = Path.GetFileName(path);
        int marker = name.LastIndexOf(".ctxdrop-", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return false;
        int end = name.IndexOf(".partial", marker + 9, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return false;
        var tag = name.AsSpan(marker + 9, end - marker - 9);
        return tag.Length is 6 or 32 && tag.IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    }

    /// <summary>
    /// The rule's own file filter, before the action's accept rule: a comma-separated
    /// list of entries, where an entry is an extension (".png") or a pattern for the
    /// file name ("IMG_*", with * for any run and ? for one character). Matching is
    /// case-insensitive. An empty list takes every file.
    /// </summary>
    public static bool Matches(string? match, string path)
    {
        if (string.IsNullOrWhiteSpace(match)) return true;
        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(path);
        foreach (var raw in match.Split(','))
        {
            var entry = raw.Trim();
            if (entry.Length == 0) continue;
            if (entry.StartsWith('.') && entry.IndexOfAny(['*', '?']) < 0)
            {
                if (ext.Equals(entry, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (GlobMatch(entry, name)) return true;
        }
        return false;
    }

    /// <summary>Wildcard match of a whole file name: * takes any run of characters
    /// (even none), ? takes exactly one. Case-insensitive.</summary>
    static bool GlobMatch(string pattern, string name)
    {
        int p = 0, n = 0, starP = -1, starN = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?'
                || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n])))
            { p++; n++; }
            else if (p < pattern.Length && pattern[p] == '*')
            { starP = p++; starN = n; }
            else if (starP >= 0)
            { p = starP + 1; n = ++starN; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    /// <summary>One row of the rule preview: a file in the folder, whether the rule
    /// takes it, why not when it does not ("output" = the file sits in the watch
    /// output folder, "match" = the rule's filter turned it away, "action" = the
    /// action does not take it), where an accepted file's output goes, and the name
    /// the run will give that output when the action's name is fixed ahead of time.
    /// Collision says the planned name had to move: the plain name was already
    /// taken, on disk or by an earlier row of this same preview.</summary>
    public sealed record PreviewRow(string Name, bool Accepted, string? SkipReason, string OutputDir,
        string? OutputName = null, bool Collision = false);

    /// <summary>
    /// The parameter values a watch run of this rule uses: the rule's saved preset
    /// when it names one, else the action's last-used values, else none. The host's
    /// run and the preview both read them here, so they cannot disagree.
    /// </summary>
    public static IReadOnlyDictionary<string, string> RunValues(Settings settings, WatchSettings rule)
    {
        if (rule.Preset is { } name
            && settings.ParameterPresets.TryGetValue(rule.ActionId, out var presets)
            && presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)) is { } preset)
            return preset.Values;
        return settings.LastParams.TryGetValue(rule.ActionId, out var last)
            ? last
            : new Dictionary<string, string>();
    }

    /// <summary>
    /// What a rule would do with the files now in its folder, checked in the order
    /// the watch checks a real arrival — the output-folder guard, the rule's filter,
    /// then the same inspect and accept test the host runs — so the preview cannot
    /// promise what the run would not do. Accepted rows also carry the output name
    /// the run will produce, planned with the run's own naming code (see
    /// OutputNamePlan) against the folder's contents and the earlier rows.
    /// </summary>
    public static List<PreviewRow> Preview(string folder, string? match, DropAction? action, Settings settings) =>
        Preview(folder, match, action, settings, null);

    public static List<PreviewRow> Preview(string folder, string? match, DropAction? action, Settings settings,
        IReadOnlyDictionary<string, string>? values)
    {
        var outputDir = WatchOutputDir(folder);
        var rows = new List<PreviewRow>();
        // The planner exists only when the action can name its outputs ahead of the
        // run; it resolves names in the same output folder, under the same output
        // settings, the real run uses (Automation.RunAsync pins both).
        OutputNamePlan? plan = null;
        IReadOnlyDictionary<string, string>? resolved = null;
        if (action?.PlannedOutput is not null)
        {
            plan = new OutputNamePlan(new OutputPlanner(WatchRunSettings(settings, outputDir)));
            resolved = Automation.ResolveParams(action, values ?? new Dictionary<string, string>());
        }
        foreach (var path in TopLevelFiles(folder))
        {
            var name = Path.GetFileName(path);
            if (IsWatchOutput(folder, path))
            { rows.Add(new PreviewRow(name, false, "output", outputDir)); continue; }
            if (!Matches(match, path))
            { rows.Add(new PreviewRow(name, false, "match", outputDir)); continue; }
            InputItem? item = null;
            if (action is not null)
            {
                var (items, _, _) = Automation.Inspect([path], settings);
                if (items.Count == 1 && Accepts(action, items[0])) item = items[0];
            }
            if (item is null)
            { rows.Add(new PreviewRow(name, false, "action", outputDir)); continue; }
            string? outputName = null;
            bool collision = false;
            if (plan is not null && action!.PlannedOutput!(item, resolved!) is { } planned)
            {
                // The row carries the output NAME; the plan speaks in full paths.
                outputName = Path.GetFileName(plan.Plan(item.Dir, planned));
                collision = !string.Equals(outputName,
                    OutputPlanner.SafeStem(planned.Stem) + planned.Ext, StringComparison.OrdinalIgnoreCase);
            }
            rows.Add(new PreviewRow(name, true, null, outputDir, outputName, collision));
        }
        return rows;
    }

    /// <summary>
    /// The settings a watch run plans and runs under: a deep copy of the user's
    /// settings with the output pinned to the watch output folder, exactly as
    /// Automation.RunAsync pins its own copy. The caller's settings never change.
    /// </summary>
    static Settings WatchRunSettings(Settings settings, string outputDir)
    {
        var copy = JsonSerializer.Deserialize<Settings>(
            JsonSerializer.Serialize(settings, SettingsStore.Options), SettingsStore.Options) ?? new Settings();
        copy.OutputLocation = "folder";
        copy.OutputFolder = outputDir;
        return copy;
    }

    /// <summary>The name of the subfolder a watch writes its outputs into.</summary>
    public const string OutputFolderName = "CtxDrop output";

    /// <summary>
    /// Where a watch run for this folder writes its outputs: a subfolder of the watched
    /// folder. The watcher sees top-level files only, so an output written there never
    /// starts a new run — without this, an action that takes its own output type would
    /// chain outputs for ever.
    /// </summary>
    public static string WatchOutputDir(string folder) => Path.Combine(folder, OutputFolderName);

    /// <summary>
    /// True when the path is the watch output subfolder of this folder or sits inside it.
    /// The enqueue guard uses it as a second line of defence, so the loop stays closed
    /// even if the watcher ever starts seeing subfolders.
    /// </summary>
    public static bool IsWatchOutput(string folder, string path)
    {
        var dir = Path.GetFullPath(WatchOutputDir(folder));
        var full = Path.GetFullPath(path);
        return full.Equals(dir, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(dir + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Watches one folder and runs each new file through one action, one job at a time.
/// The FileSystemWatcher is a thin adapter: its events only enqueue paths. Readiness
/// (<see cref="FileStability"/>), the accept filter, and the run itself belong to the
/// host and the normal pipeline, so a watch run gets the same backup, verify, and undo
/// as any other run. A bad file never stops the watch; a watcher error restarts the
/// watcher once, then stops it; a missing folder pauses the watch until it returns.
/// While a modal dialog is open the host defers runs, and files wait in line.
/// </summary>
public sealed class FolderWatchService : IDisposable
{
    readonly Func<string, bool> _accepts;
    readonly Func<string, CancellationToken, Task> _runFile;
    readonly Func<bool> _canRunNow;
    readonly object _gate = new();
    readonly Queue<string> _queue = [];
    readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _signal = new(0);
    FileSystemWatcher? _watcher;
    CancellationTokenSource? _cts;
    System.Threading.Timer? _folderTimer;
    WatchSettings? _settings;
    bool _restartedAfterError;
    bool _disposed;
    volatile bool _paused;
    WatchState _stateBeforePause = WatchState.Off;
    Dictionary<string, (long Size, DateTime LastWriteUtc)>? _pauseSnapshot;
    readonly HashSet<string> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _completedWhilePaused = new(StringComparer.OrdinalIgnoreCase);

    public FolderWatchService(Func<string, bool> accepts, Func<string, CancellationToken, Task> runFile,
        Func<bool> canRunNow)
    {
        _accepts = accepts;
        _runFile = runFile;
        _canRunNow = canRunNow;
    }

    public WatchState State { get; private set; } = WatchState.Off;
    public bool IsPaused => _paused;

    /// <summary>Runs the host finished for the watch since the app started, whatever their result.</summary>
    public int FilesRunThisSession { get; private set; }

    /// <summary>The folder the current rule names, or null while no rule is loaded.</summary>
    public string? ConfiguredFolder => _settings?.Folder;

    public event Action? StateChanged;

    /// <summary>
    /// Starts (or restarts) the watch for one rule. The startup scan of files already in
    /// the folder runs only when <paramref name="scanExisting"/> is set — the host sets it
    /// when the user turns the watch on in the dialog, never at app launch.
    /// </summary>
    public void Start(WatchSettings settings, bool scanExisting)
    {
        if (_disposed) return;
        Stop();
        _settings = settings;
        _paused = false;
        _restartedAfterError = false;
        _cts = new CancellationTokenSource();
        _folderTimer = new System.Threading.Timer(_ => CheckFolder(), null,
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        if (Directory.Exists(settings.Folder))
        {
            StartWatcher();
            SetState(WatchState.Watching);
            if (scanExisting)
                foreach (var file in WatchFiles.TopLevelFiles(settings.Folder)) Enqueue(file);
        }
        else
        {
            SetState(WatchState.FolderMissing);
        }
        _ = RunLoop(_cts.Token);
    }

    public void Pause()
    {
        if (_disposed || _paused || _settings is null) return;
        var snapshot = SnapshotFiles(_settings.Folder);
        lock (_gate)
        {
            if (_disposed || _paused || _settings is null) return;
            _completedWhilePaused.Clear();
            _stateBeforePause = State;
            _pauseSnapshot = snapshot;
            _paused = true;
        }
        StopWatcher();
        if (State is WatchState.Watching or WatchState.FolderMissing) SetState(WatchState.Paused);
    }

    public void Resume()
    {
        HashSet<string> completed;
        HashSet<string> inFlight;
        lock (_gate)
        {
            if (_disposed || !_paused || _settings is null) return;
            _paused = false;
            completed = new HashSet<string>(_completedWhilePaused, StringComparer.OrdinalIgnoreCase);
            inFlight = new HashSet<string>(_inFlight, StringComparer.OrdinalIgnoreCase);
        }
        if (_stateBeforePause is WatchState.Watching or WatchState.FolderMissing)
        {
            if (Directory.Exists(_settings.Folder))
            {
                try
                {
                    StartWatcher();
                    SetState(WatchState.Watching);
                    var current = SnapshotFiles(_settings.Folder);
                    foreach (var (path, now) in current)
                    {
                        if (completed.Contains(path) || inFlight.Contains(path)) continue;
                        if (_pauseSnapshot is null || !_pauseSnapshot.TryGetValue(path, out var before)
                            || before.Size != now.Size || before.LastWriteUtc != now.LastWriteUtc) Enqueue(path);
                    }
                }
                catch (Exception ex) { Log.Error("Restarting a resumed watch failed", ex); SetState(WatchState.Stopped); }
            }
            else SetState(WatchState.FolderMissing);
        }
        _pauseSnapshot = null;
        _completedWhilePaused.Clear();
        lock (_gate) if (_queue.Count > 0) _signal.Release();
    }
    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _folderTimer?.Dispose();
        _folderTimer = null;
        StopWatcher();
        lock (_gate) { _queue.Clear(); _queued.Clear(); }
        while (_signal.Wait(0)) { }
        _settings = null;
        _paused = false;
        _pauseSnapshot = null;
        _completedWhilePaused.Clear();
        SetState(WatchState.Off);
    }

    void StartWatcher()
    {
        StopWatcher();
        var watcher = new FileSystemWatcher(_settings!.Folder)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size,
        };
        watcher.Created += (_, e) => Enqueue(e.FullPath);
        watcher.Renamed += (_, e) => Enqueue(e.FullPath);
        watcher.Error += (_, e) => OnWatcherError(e.GetException());
        watcher.EnableRaisingEvents = true;
        _watcher = watcher;
    }

    void StopWatcher()
    {
        if (_watcher is null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    void OnWatcherError(Exception? ex)
    {
        Log.Error($"The watch on {_settings?.Folder} hit an error", ex);
        if (_disposed || _paused || _settings is null) return;
        if (!_restartedAfterError && Directory.Exists(_settings.Folder))
        {
            _restartedAfterError = true;
            try
            {
                StartWatcher();
                Log.Info("The watch was restarted after the error.");
                return;
            }
            catch (Exception rex) { Log.Error("Restarting the watch failed", rex); }
        }
        StopWatcher();
        SetState(WatchState.Stopped);
    }

    /// <summary>The folder can vanish or return at any time; the watch follows it.</summary>
    void CheckFolder()
    {
        if (_disposed || _paused || _settings is null) return;
        bool exists = Directory.Exists(_settings.Folder);
        if (State == WatchState.Watching && !exists)
        {
            StopWatcher();
            Log.Info($"The watch folder {_settings.Folder} is gone; the watch is paused.");
            SetState(WatchState.FolderMissing);
        }
        else if (State == WatchState.FolderMissing && exists)
        {
            try
            {
                StartWatcher();
                Log.Info($"The watch folder {_settings.Folder} is back; the watch runs again.");
                SetState(WatchState.Watching);
            }
            catch (Exception ex) { Log.Error("Restarting the watch on the returned folder failed", ex); }
        }
    }

    void Enqueue(string path)
    {
        if (WatchFiles.IsOperationTemporary(path)) return;
        // A watch never takes its own outputs, even if one reaches the queue.
        if (_settings is not null && WatchFiles.IsWatchOutput(_settings.Folder, path)) return;
        lock (_gate)
        {
            if (_paused || !_queued.Add(path)) return;
            _queue.Enqueue(path);
        }
        _signal.Release();
    }

    async Task RunLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _signal.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            string path;
            lock (_gate)
            {
                if (_paused || _queue.Count == 0) continue;
                path = _queue.Dequeue();
                _inFlight.Add(path);
            }
            try { await ProcessAsync(path, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Error($"The watch could not process {path}", ex); }
            finally
            {
                lock (_gate)
                {
                    _queued.Remove(path);
                    _inFlight.Remove(path);
                    if (_paused) _completedWhilePaused.Add(path);
                }
            }
        }
    }

    async Task ProcessAsync(string path, CancellationToken ct)
    {
        if (!await WaitUntilReadyAsync(path, ct).ConfigureAwait(false)) return;
        await WaitWhilePausedAsync(ct).ConfigureAwait(false);

        // A modal dialog defers the run; the file waits in line instead of dropping.
        while (!_canRunNow())
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            if (!File.Exists(path)) return;
        }

        await WaitWhilePausedAsync(ct).ConfigureAwait(false);
        bool accepted;
        try { accepted = _accepts(path); }
        catch (Exception ex) { Log.Error($"The watch could not check {path}", ex); return; }
        if (!accepted)
        {
            Log.Info($"Watch: skipped {path} (the action does not take it).");
            return;
        }

        await WaitWhilePausedAsync(ct).ConfigureAwait(false);
        Log.Info($"Watch: running {path}.");
        try { await _runFile(path, ct).ConfigureAwait(false); }
        finally
        {
            FilesRunThisSession++;
            StateChanged?.Invoke();
        }
    }

    static Dictionary<string, (long Size, DateTime LastWriteUtc)> SnapshotFiles(string folder)
    {
        var snapshot = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in WatchFiles.TopLevelFiles(folder))
        {
            try
            {
                var info = new FileInfo(path);
                snapshot[path] = (info.Length, info.LastWriteTimeUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return snapshot;
    }

    async Task WaitWhilePausedAsync(CancellationToken ct)
    {
        while (_paused) await Task.Delay(250, ct).ConfigureAwait(false);
    }

    /// <summary>Polls the file size until it holds still (see FileStability) or the wait runs out.</summary>
    async Task<bool> WaitUntilReadyAsync(string path, CancellationToken ct)
    {
        var stability = new FileStability(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));
        while (true)
        {
            long size;
            try { size = new FileInfo(path).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Info($"Watch: {path} went away before it could run ({ex.Message}).");
                return false;
            }
            switch (stability.Sample(size, DateTime.UtcNow))
            {
                case FileStability.Verdict.Ready: return true;
                case FileStability.Verdict.TimedOut:
                    Log.Info($"Watch: skipped {path} (its size kept changing for 30 seconds).");
                    return false;
            }
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
    }

    void SetState(WatchState next)
    {
        if (State == next) return;
        State = next;
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _signal.Dispose();
    }
}
