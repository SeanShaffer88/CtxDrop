using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

public enum UpdateStatus { UpToDate, Available, Offline, HttpError, BadResponse }

/// <summary>What one check found. <see cref="Url"/> and <see cref="Notes"/> are set only when a newer version is out.</summary>
public sealed record UpdateResult(UpdateStatus Status, Version Current, Version? Latest = null,
    string? Url = null, string? Notes = null, int HttpCode = 0);

/// <summary>
/// The manual "Check for updates": one GET of the latest GitHub release, run only when the person clicks
/// the button. Nothing runs in the background, nothing is downloaded or installed, and nothing about the
/// person is sent — the request carries only the app's name and version as its User-Agent, which GitHub
/// requires. A newer release is offered with its download page; whether to get it stays with the person.
/// Every failure comes back as a status, never as an exception, apart from the caller's own cancel.
/// </summary>
public static class UpdateCheck
{
    public const string LatestApi = "https://api.github.com/repos/SeanShaffer88/CtxDrop/releases/latest";
    public const string ReleasesPage = "https://github.com/SeanShaffer88/CtxDrop/releases/latest";
    const string OwnReleases = "https://github.com/SeanShaffer88/CtxDrop/releases/";
    const int MaxResponseBytes = 1 << 20;
    const int MaxNoteLines = 12, MaxNoteChars = 700;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>The running app's version, as major.minor.patch.</summary>
    public static Version CurrentVersion => Normalize(typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public static async Task<UpdateResult> CheckAsync(Version current, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        current = Normalize(current);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = System.Threading.Timeout.InfiniteTimeSpan; // the linked token above is the limit
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CtxDrop", current.ToString(3)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return new UpdateResult(UpdateStatus.HttpError, current, HttpCode: (int)response.StatusCode);
            var body = await ReadCappedAsync(response.Content, timeout.Token).ConfigureAwait(false);
            return body is null ? new UpdateResult(UpdateStatus.BadResponse, current) : Interpret(body, current);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new UpdateResult(UpdateStatus.Offline, current); // timed out
        }
        catch (HttpRequestException)
        {
            return new UpdateResult(UpdateStatus.Offline, current);
        }
    }

    /// <summary>Reads GitHub's release JSON and compares it with <paramref name="current"/>.</summary>
    internal static UpdateResult Interpret(string json, Version current)
    {
        current = Normalize(current);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new UpdateResult(UpdateStatus.BadResponse, current);
            if (Bool(root, "draft") || Bool(root, "prerelease")) return new UpdateResult(UpdateStatus.UpToDate, current);
            if (ParseTag(Str(root, "tag_name")) is not { } latest) return new UpdateResult(UpdateStatus.BadResponse, current);
            if (latest <= current) return new UpdateResult(UpdateStatus.UpToDate, current, latest);
            var url = Str(root, "html_url");
            // Only this project's own release pages are opened; anything else falls back to the fixed page.
            if (url is null || !url.StartsWith(OwnReleases, StringComparison.Ordinal) || url.Any(char.IsWhiteSpace))
                url = ReleasesPage;
            return new UpdateResult(UpdateStatus.Available, current, latest, url, Notes(Str(root, "body")));
        }
        catch (JsonException)
        {
            return new UpdateResult(UpdateStatus.BadResponse, current);
        }
    }

    /// <summary>"v0.21.0", "0.21", "v1.2.3-beta+abc" → the version; anything else → null.</summary>
    internal static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim();
        if (t[0] is 'v' or 'V') t = t[1..];
        int cut = t.IndexOfAny(['-', '+']);
        if (cut >= 0) t = t[..cut];
        return t.Count(c => c == '.') is >= 1 and <= 2 && Version.TryParse(t, out var v) ? Normalize(v) : null;
    }

    /// <summary>
    /// The release notes as a short plain-text list: the part before the first heading that follows them
    /// (CtxDrop's releases put "Download" and checksums there), a "**Title**: details" bullet cut to its
    /// title, markdown marks dropped, at most 12 lines. The download page has the whole text.
    /// </summary>
    internal static string? Notes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return null;
        var lines = new List<string>();
        foreach (var raw in markdown.Split('\n'))
        {
            var line = new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim();
            bool heading = line.StartsWith('#');
            if (heading && lines.Count > 0) break;
            line = line.TrimStart('#').Trim();
            bool bullet = line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal);
            if (bullet)
            {
                line = line[2..].TrimStart();
                if (line.StartsWith("**", StringComparison.Ordinal) && line.IndexOf("**", 2, StringComparison.Ordinal) is > 2 and var end)
                    line = line[2..end];
                line = "• " + line;
            }
            line = line.Replace("**", "").Replace("`", "");
            if (line.Length == 0) continue;
            lines.Add(line);
            if (lines.Count == MaxNoteLines) { lines.Add("…"); break; }
        }
        if (lines.Count == 0) return null;
        var text = string.Join("\n", lines);
        return text.Length <= MaxNoteChars ? text : text[..MaxNoteChars].TrimEnd() + "…";
    }

    static Version Normalize(Version v) => new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

    static async Task<string?> ReadCappedAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength > MaxResponseBytes) return null;
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[MaxResponseBytes + 1];
        int total = 0, read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false)) > 0)
            total += read;
        return total > MaxResponseBytes ? null : Encoding.UTF8.GetString(buffer, 0, total);
    }
}
