using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;

namespace CtxDrop.Core;

/// <summary>Interactive, content-bound selection. Never persists member choices or runs unattended.</summary>
internal static class ZipSelection
{
    internal const string ActionId = "archive.zip.browse";
    internal static readonly ParamDef PrivateSelection = new("zip_selection", "Private ZIP selection", ParamKind.Text, "", Optional: true, Sensitive: true);
    internal sealed record Entry(int Id, string Name, bool Directory, long Packed, int Bytes, uint Crc, int Method);
    internal sealed record Snapshot(string Source, long Length, string Sha256, ImmutableArray<Entry> Entries);
    internal sealed record Plan(Snapshot Archive, ImmutableArray<int> Ids, string Directory, string FinalPath, long Bytes, FileIdentity DirectoryIdentity);

    internal static DropAction Action(Plan? plan = null) => new()
    {
        Id = ActionId, Title = "Browse ZIP and select files", Section = Sections.Archive,
        Detail = "Inspect ordinary ZIPs up to 128 MiB with ASCII names; extract selected files to a new local NTFS folder.",
        Accepts = ZipToUstar.Accepts, Selection = items => items.Count == 1 ? null : "accepts one ZIP archive",
        Params = [PrivateSelection],
        Run = plan is null ? null : (context, ct) => Extract(context, plan, ct),
        PlannedOutput = (item, _) => PlannedName.FolderOf(item, "_selected")
    };

    static void DemandLocal(string path)
    {
        if (MutationPathPolicy.System.Check(path) is { } refusal) throw new ToolException(refusal);
        if (!Path.IsPathFullyQualified(path)) throw new ToolException("Choose an absolute local path.");
        var drive = new DriveInfo(Path.GetPathRoot(path)!);
        if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
            throw new ToolException("Choose a ready local fixed drive.");
    }

    static FileStream Open(InputItem item)
    {
        if (!ZipToUstar.Accepts(item)) throw new ToolException("Choose one supported ordinary ZIP.");
        DemandLocal(item.Path);
        return new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
    }

    static async Task<Snapshot> Read(InputItem item, FileStream stream, CancellationToken ct)
    {
        if (stream.Length != item.Size) throw new ToolException("The ZIP changed. Browse it again.");
        var methods = new List<int>();
        int count = ZipToUstar.ValidateCentralDirectory(stream, ZipToUstar.InputLimit, ZipToUstar.EntryLimit, ct, methods);
        stream.Position = 0;
        ImmutableArray<Entry> entries;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            entries = [.. ZipToUstar.ValidateMembers(archive, count, ZipToUstar.PayloadLimit, ZipToUstar.MemberLimit, ct)
                .Select((m,i) => new Entry(i, m.Name, m.Directory, m.Entry.CompressedLength, m.Length, m.Entry.Crc32, methods[i]))];
        stream.Position = 0;
        string digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        stream.Position = 0;
        return new(Path.GetFullPath(item.Path), stream.Length, digest, entries);
    }

    internal static async Task<Snapshot> Inspect(InputItem item, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try { await using var stream = Open(item); return await Read(item, stream, deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("ZIP browse reached its time limit."); }
        catch (ToolException ex) { throw new ToolException(ex.Message.Replace("No TAR was saved.", "No files were extracted.").Replace("for USTAR", "for ZIP browse")); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        { throw new ToolException("Cannot read this supported ordinary ZIP. Nothing was extracted."); }
    }

    internal static Plan Confirm(InputItem item, Snapshot snapshot, IEnumerable<int> ids, string directory, Settings settings)
    {
        if (!string.Equals(Path.GetFullPath(item.Path), snapshot.Source, StringComparison.OrdinalIgnoreCase))
            throw new ToolException("The selected ZIP does not match the preview.");
        var selected = ids.Order().ToImmutableArray();
        if (selected.Length == 0 || selected.Length > snapshot.Entries.Length || selected.Distinct().Count() != selected.Length ||
            selected.Any(i => i < 0 || i >= snapshot.Entries.Length) || selected.All(i => snapshot.Entries[i].Directory))
            throw new ToolException("Select at least one regular file with no duplicate selections.");
        DemandLocal(directory);
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!Directory.Exists(directory)) throw new ToolException("Choose an existing output folder.");
        long bytes = selected.Sum(i => (long)snapshot.Entries[i].Bytes);
        CheckBudget(directory, bytes);
        string final = new OutputPlanner(settings, false).PreviewPath(directory, PlannedName.FolderOf(item, "_selected"));
        DemandLocal(final);
        using var guard = WindowsRestoreHandle.Open(directory, directory: true, forRemoval: false, requireLocalContent: true);
        return new(snapshot, selected, directory, final, bytes, guard.Identity());
    }

    static void CheckBudget(string directory, long bytes)
    {
        long available = OutputPlanner.ExtractBudget(directory);
        if (available == long.MaxValue || bytes > available) throw new ToolException("Insufficient verified free space for selected files.");
    }

    static string Child(string root, string name)
    {
        string path = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ToolException("Invalid staging path.");
        DemandLocal(path);
        return path;
    }

    internal static async Task Extract(JobContext c, Plan plan, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            if (c.Items.Count != 1) throw new ToolException("Select one ZIP.");
            await using var stream = Open(c.Item);
            var current = await Read(c.Item, stream, token).ConfigureAwait(false);
            if (current.Source != plan.Archive.Source || current.Length != plan.Archive.Length || current.Sha256 != plan.Archive.Sha256 ||
                !current.Entries.SequenceEqual(plan.Archive.Entries)) throw new ToolException("The ZIP changed after preview. Browse again.");
            var fresh = Confirm(c.Item, current, plan.Ids, plan.Directory, c.Settings);
            if (fresh.FinalPath != plan.FinalPath || fresh.Bytes != plan.Bytes || fresh.DirectoryIdentity != plan.DirectoryIdentity ||
                !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(c.Planner.ConfiguredDir(c.Item.Dir))), plan.Directory, StringComparison.OrdinalIgnoreCase))
                throw new ToolException("The output location changed. Review the selection again.");
            token.ThrowIfCancellationRequested();
            var target = c.NewReviewedFolder(plan.Directory, plan.FinalPath, plan.DirectoryIdentity);
            if (target.Fallback || target.FinalPath != plan.FinalPath) throw new ToolException("The output location changed. Review again.");
            DemandLocal(target.TempPath);
            if (Directory.EnumerateFileSystemEntries(target.TempPath).Any()) throw new ToolException("Staging folder is not empty.");
            CheckBudget(target.TempPath, plan.Bytes);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var expected = new Dictionary<string, Entry?>(StringComparer.OrdinalIgnoreCase);
            byte[] buffer = new byte[65536];
            int done = 0;
            foreach (int id in plan.Ids)
            {
                token.ThrowIfCancellationRequested();
                var entry = current.Entries[id];
                string path = Child(target.TempPath, entry.Name);
                string? parent = entry.Directory ? path : Path.GetDirectoryName(path);
                while (parent is not null && !string.Equals(parent, target.TempPath, StringComparison.OrdinalIgnoreCase))
                { DemandLocal(parent); expected.TryAdd(parent, null); parent = Path.GetDirectoryName(parent); }
                if (entry.Directory) Directory.CreateDirectory(path);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    DemandLocal(path);
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
                    await using var input = zip.Entries[id].Open();
                    var crc = new Crc32();
                    int remaining = entry.Bytes;
                    while (remaining > 0)
                    {
                        int n = await input.ReadAsync(buffer.AsMemory(0, Math.Min(remaining, buffer.Length)), token).ConfigureAwait(false);
                        if (n == 0) throw new InvalidDataException();
                        crc.Append(buffer.AsSpan(0,n));
                        await output.WriteAsync(buffer.AsMemory(0,n), token).ConfigureAwait(false);
                        remaining -= n;
                    }
                    if (await input.ReadAsync(buffer.AsMemory(0,1), token).ConfigureAwait(false) != 0 || crc.Value != entry.Crc)
                        throw new InvalidDataException();
                    await output.FlushAsync(token).ConfigureAwait(false);
                    expected.Add(path, entry);
                }
                c.Progress.Report((double)++done / plan.Ids.Length);
            }
            // The runner performs independent staged-tree verification immediately before
            // the handle-based commit, rather than the generic nonempty-folder check.
            target.ReviewedPreCommit = ct => VerifyStaging(target, expected, ct);
            c.Message = $"Extracted {plan.Ids.Count(i => !current.Entries[i].Directory)} selected files; original ZIP unchanged.";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("ZIP extraction reached its time limit."); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        { throw new ToolException("Selected ZIP members could not be safely extracted or verified. No completed output was saved."); }
    }
    static async Task VerifyStaging(OutputTarget target, Dictionary<string, Entry?> expected, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        byte[] buffer = new byte[65536];
        try
        {
            OutputPlanner.DemandReviewedStaging(target);
            var pending = new Stack<string>(); pending.Push(target.TempPath);
            while (pending.TryPop(out var directory))
            {
                DemandLocal(directory);
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    token.ThrowIfCancellationRequested(); DemandLocal(path);
                    if (!expected.Remove(path, out var entry)) throw new InvalidDataException();
                    if (entry is null) { if (!Directory.Exists(path)) throw new InvalidDataException(); pending.Push(path); continue; }
                    await using var verify = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
                    if (verify.Length != entry.Bytes) throw new InvalidDataException();
                    var crc = new Crc32(); int n;
                    while ((n = await verify.ReadAsync(buffer, token).ConfigureAwait(false)) != 0) crc.Append(buffer.AsSpan(0,n));
                    if (crc.Value != entry.Crc) throw new InvalidDataException();
                }
            }
            if (expected.Count != 0) throw new InvalidDataException();
            DemandLocal(target.TempPath); DemandLocal(target.FinalPath); token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("ZIP output verification reached its time limit."); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        { throw new ToolException("Selected ZIP output changed or could not be verified. No completed output was saved."); }
    }
}