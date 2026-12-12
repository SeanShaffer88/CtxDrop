using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>Explicit requests to an already running local Umi-OCR server. Never starts the server or follows redirects.</summary>
public static class LocalUmiClient
{
    const int MaxImageBytes = 16 * 1024 * 1024, MaxResponseBytes = 4 * 1024 * 1024;

    public static Uri Endpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || !IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) || !IPAddress.IsLoopback(address)
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath is not ("" or "/"))
            throw new ArgumentException("Umi-OCR needs an explicit loopback IP URL with no credentials, path, query or fragment.");
        return new Uri(uri, "api/ocr");
    }

    internal static string? Configured(Settings settings)
    {
        if (!settings.DependencyPaths.TryGetValue("umi-ocr", out var url)) return null;
        try { _ = Endpoint(url); return url; } catch (ArgumentException) { return null; }
    }

    public static async Task<string> ReadAsync(string endpoint, string image, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        var target = Endpoint(endpoint);
        await using var input = File.OpenRead(image);
        if (input.Length > MaxImageBytes) throw new ToolException("Umi-OCR images are limited to 16 MiB.");
        var imageBytes = await LimitedBytes(input, MaxImageBytes, ct);
        using var client = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
            : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromMinutes(2));
        using var request = new HttpRequestMessage(HttpMethod.Post, target)
        {
            Content = JsonContent.Create(new { base64 = Convert.ToBase64String(imageBytes), options = new Dictionary<string, object>
                { ["data.format"] = "text", ["ocr.limit_side_len"] = 960 } }),
        };
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new ToolException($"The local Umi-OCR server returned HTTP {(int)response.StatusCode}. Redirects are refused.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var bytes = await LimitedBytes(stream, MaxResponseBytes, deadline.Token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("code", out var code)
                || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var status)) throw new ToolException("The local Umi-OCR reply has no valid status code.");
            if (status == 101) return "";
            if (status != 100 || !json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.String)
                throw new ToolException("The local Umi-OCR server could not return plain OCR text.");
            return data.GetString() ?? "";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("The local Umi-OCR request reached its time limit."); }
        catch (JsonException) { throw new ToolException("The local Umi-OCR server returned invalid JSON."); }
        catch (HttpRequestException) { throw new ToolException("CtxDrop cannot reach the configured local Umi-OCR server. Start it with its local HTTP service enabled."); }
    }

    static async Task<byte[]> LimitedBytes(Stream stream, int maximum, CancellationToken ct)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192]; int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > maximum) throw new ToolException("The local OCR request or response exceeded its byte limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        return output.ToArray();
    }
}
