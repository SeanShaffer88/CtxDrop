namespace CtxDrop.Core;

internal static class FitOutput
{
    // Job results are shared by the desktop, CLI and MCP. Report the actual size and exact byte ceiling,
    // not the estimate used by the encoder, using an invariant representation.
    internal static string SizeMessage(long written, long limit) =>
        FormattableString.Invariant($"Saved {written:N0} bytes (limit {limit:N0} bytes).");
}
