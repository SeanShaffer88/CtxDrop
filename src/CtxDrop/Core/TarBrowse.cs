namespace CtxDrop.Core;

/// <summary>Read-only USTAR metadata review. No payload, output, clipboard, or external tool.</summary>
internal static class TarBrowse
{
    internal const string ActionId = "archive.tar.browse";

    internal static bool Accepts(InputItem item) => !item.CloudOnly && item.Size >= 1024 &&
        TarToZip.Accepts(item);

    internal static DropAction Action() => new()
    {
        Id = ActionId, Title = "Browse TAR contents", Section = Sections.Archive,
        Detail = "View ordinary uncompressed USTAR file and folder names and sizes. Nothing is extracted.",
        Accepts = Accepts, Selection = items => items.Count == 1 ? null : "accepts one TAR archive",
        SelectionNote = "one TAR archive"
        // No background handler, output name, instant action, or parameters:
        // the interactive menu opens a read-only view, never a run or saved chain.
    };

    internal sealed record Snapshot(IReadOnlyList<TarToZip.Member> Members, long PayloadBytes);

    internal static async Task<Snapshot> Inspect(InputItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows() || !Accepts(item))
            throw new ToolException("Choose one local uncompressed USTAR archive up to 128 MiB.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            // Do not open a protected, substituted, remote, reparse or offline path.
            if (MutationPathPolicy.System.Check(item.Path) is not null || !Path.IsPathFullyQualified(item.Path))
                throw new ToolException("Choose an ordinary USTAR file on a local NTFS drive.");
            using var file = WindowsRestoreHandle.Open(Path.GetFullPath(item.Path), directory: false,
                forRemoval: false, requireLocalContent: true);
            if (file.LinkCount != 1)
                throw new ToolException("Choose a TAR file that is not hard-linked.");
            if (file.ReadableLength != item.Size)
                throw new ToolException("The TAR changed since selection. Select it again.");
            var before = file.Fingerprint();
            var members = await file.ReadLockedAsync(
                (stream, token) => TarToZip.ValidateAsync(stream, TarToZip.InputLimit,
                    TarToZip.PayloadLimit, TarToZip.EntryLimit, token), deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (file.Fingerprint() != before)
                throw new ToolException("The TAR changed during inspection. Select it again.");
            return new(Array.AsReadOnly(members), members.Sum(m => m.Length));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolException("TAR inspection reached its time limit. Nothing was extracted.");
        }
        catch (ToolException ex)
        {
            // The strict parser reports only constant messages. Remove conversion-specific
            // wording because this route never creates a ZIP.
            throw new ToolException(ex.Message.Replace("No ZIP was saved.", "Nothing was extracted.", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or
                                      NotSupportedException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // Raw Windows or parser exceptions can reveal paths. Display a fixed refusal.
            throw new ToolException("Cannot read a complete supported USTAR archive on local NTFS. Nothing was extracted.");
        }
    }
}
