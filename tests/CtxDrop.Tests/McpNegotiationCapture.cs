using System.Text;
using System.Text.Json;

namespace CtxDrop.Tests;

// Test-only, connection-local metadata. Never persist a protocol transcript.
internal sealed class McpNegotiationCapture : IDisposable
{
    readonly object gate = new();
    readonly MemoryStream[] pending = [new(), new()];
    readonly HashSet<string> discoveryIds = [];
    readonly List<object> records = [];
    static readonly HashSet<string> Keys = ["io.modelcontextprotocol/protocolVersion", "io.modelcontextprotocol/clientCapabilities", "io.modelcontextprotocol/clientInfo", "io.modelcontextprotocol/logLevel", "io.modelcontextprotocol/serverInfo", "io.modelcontextprotocol/subscriptionId"];
    int bytes, frames;
    bool stopped;

    internal void Observe(int direction, ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
            foreach (byte value in data)
            {
                if (stopped) return;
                if (bytes >= 16384) { Stop(); return; }
                bytes++;
                if (value != (byte)'\n') { pending[direction].WriteByte(value); if (bytes >= 16384) Stop(); continue; }
                if (++frames > 16) { Stop(); return; }
                ReadFrame(direction, pending[direction].ToArray());
                Clear(pending[direction]);
                if (frames >= 16 || bytes >= 16384) Stop();
            }
        }
    }
    static void Clear(MemoryStream stream)
    {
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
        stream.SetLength(0);
    }
    void Stop() { stopped = true; foreach (var buffer in pending) Clear(buffer); }
    void ReadFrame(int direction, byte[] utf8)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { Stop(); return; }
            string? method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            string? id = root.TryGetProperty("id", out var identifier) ? identifier.GetRawText() : null;
            if (direction == 0)
            {
                if (method is not ("server/discover" or "initialize" or "notifications/initialized" or "tools/list")) { Stop(); return; }
                if (id is not null && id.Length <= 64) discoveryIds.Add(id);
                string? protocol = null;
                var shape = new Dictionary<string, string>();
                if (root.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object)
                {
                    if (parameters.TryGetProperty("protocolVersion", out var version)) protocol = Protocol(version);
                    if (parameters.TryGetProperty("_meta", out var metadata) && metadata.ValueKind == JsonValueKind.Object)
                        foreach (var property in metadata.EnumerateObject())
                            if (Keys.Contains(property.Name))
                            {
                                shape[property.Name] = property.Value.ValueKind.ToString();
                                if (property.Name == "io.modelcontextprotocol/protocolVersion") protocol = Protocol(property.Value);
                            }
                }
                records.Add(new { direction = "request", method, protocol, metadata = shape });
            }
            else if (id is not null && discoveryIds.Contains(id))
            {
                if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    int? code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int number) ? number : null;
                    var message = error.TryGetProperty("message", out var msg) ? msg : default;
                    string classification = message.ValueKind == JsonValueKind.String ? ClassifyError(message.GetString()) : "non-string-or-absent";
                    records.Add(new { direction = "response", code, messageClassification = classification,
                        messageKind = message.ValueKind.ToString(), messageLength = message.ValueKind == JsonValueKind.String ? message.GetString()!.Length : 0 });
                }
                else records.Add(new { direction = "response", discoveryCompleted = true });
            }
        }
        catch (JsonException) { records.Add(new { direction, malformedFrame = true }); Stop(); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(utf8); }
    }
    static string ClassifyError(string? message) => message switch
    {
        "Unsupported protocol version" => "unsupported-protocol-version",
        "Every modern request needs a string protocolVersion and object clientCapabilities in params._meta." => "missing-modern-metadata",
        "Modern requests do not use initialize. Call server/discover or a tool directly." => "modern-initialize-rejected",
        _ => "other-message-omitted",
    };
    static string? Protocol(JsonElement value) => value.ValueKind == JsonValueKind.String && value.GetString() is "2026-07-28" or "2025-11-25" or "2025-06-18" or "2025-03-26" or "2024-11-05" ? value.GetString() : null;
    internal string Describe() { lock (gate) { return JsonSerializer.Serialize(new { bytes, frames, stopped, records }); } }
    public void Dispose() { lock (gate) { if (!stopped) Stop(); foreach (var buffer in pending) buffer.Dispose(); } }

    internal Stream Wrap(Stream inner, int direction) => new CaptureStream(inner, this, direction);
    sealed class CaptureStream(Stream inner, McpNegotiationCapture capture, int direction) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanWrite => inner.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { int n = inner.Read(buffer, offset, count); capture.Observe(direction, buffer.AsSpan(offset, n)); return n; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { int n = await inner.ReadAsync(buffer, ct); capture.Observe(direction, buffer.Span[..n]); return n; }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => await ReadAsync(buffer.AsMemory(offset, count), ct);
        public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); capture.Observe(direction, buffer.AsSpan(offset, count)); }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { await inner.WriteAsync(buffer, ct); capture.Observe(direction, buffer.Span); }
        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => await WriteAsync(buffer.AsMemory(offset, count), ct);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        // The fixture owns and closes all four pipe endpoints.
        protected override void Dispose(bool disposing) => base.Dispose(disposing);
    }
}
