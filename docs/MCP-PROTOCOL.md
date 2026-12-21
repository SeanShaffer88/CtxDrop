# MCP protocol compatibility

CtxDrop serves newline-delimited JSON-RPC over standard input/output with `CtxDrop mcp`. It supports modern revision **2026-07-28** and the retained legacy revisions **2025-11-25**, **2025-06-18**, **2025-03-26** and **2024-11-05**. Standard output contains protocol responses; diagnostics use the documented local state boundary. This change adds no runtime SDK dependency or network listener.

## Modern requests

Every modern request carries its version and client capabilities in `params._meta`. Discovery is optional; a tool can be called directly with the same required metadata. For example:

```json
{"jsonrpc":"2.0","id":"discover-1","method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}
```

Discovery advertises the combined supported version list, the actual tools capability, server identity and instructions. It sets `ttlMs: 0` and `cacheScope: "private"` so clients do not reuse discovery across connections. Every modern result includes `resultType: "complete"` and `_meta["io.modelcontextprotocol/serverInfo"]`, including tool results whose `isError` is true. JSON-RPC errors remain errors rather than successful results.

Version, identity and capabilities are evaluated independently for each request. CtxDrop does not cache modern client identity or capabilities from discovery or an earlier request. Missing or incorrectly typed required metadata returns `-32602`. An unsupported modern version returns `-32022` with `data.supported` and `data.requested`. The combined version advertisement includes legacy revisions, which use their initialization handshake rather than the modern metadata encoding.

The server does not advertise resources, prompts, subscriptions, sampling, elicitation or other unsupported client interactions. Empty compatibility listings remain available for legacy clients without advertising those features.

## Legacy compatibility

Legacy stdio clients initialize first. The legacy `initialize` result and negotiated default remain unchanged: an unsupported requested legacy version receives the existing default, `2025-11-25`. After a successful legacy initialization, bare legacy requests are allowed and retain their existing result shapes. If a subsequent request contains a reserved modern metadata field, both modern required fields are validated for that request; the earlier legacy handshake cannot bypass those checks.

Before legacy initialization, a service request must supply valid modern metadata. The modern-only `server/discover` method always requires that metadata, including after a legacy handshake. Modern requests cannot call `initialize`; they receive `-32601` rather than creating legacy state. Sending one modern request does not initialize a legacy session. Modern and initialized legacy requests may be interleaved on the same stream without transferring modern capabilities between them.

The existing public in-process `HandleAsync` API retains its standalone legacy behavior and signature. Initialization tracking belongs to the stdio transport. The official MCP C# SDK 2.4.1 is a test-only dependency and exercises both protocol eras.

## Cancellation

`notifications/cancelled` cancels the matching in-flight request. A request cancellation exception produces neither an internal-error response nor a request failure log. Canceled results are not sent after the owning token is canceled. Closing standard input still lets already-received operations finish unless the server token itself is canceled.

## Primary contracts

- [2026-07-28 versioning and legacy compatibility](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning)
- [Required per-request metadata and result types](https://modelcontextprotocol.io/specification/2026-07-28/basic/index)
- [Server discovery](https://modelcontextprotocol.io/specification/2026-07-28/server/discover)

Wire regression tests cover direct modern calls, discovery, malformed and unsupported metadata, interleaved legacy calls, request IDs, tool errors and cancellation. Separate tests use the real official client SDK; these do not qualify an external AI application's user interface or authorization behavior.
