# CtxDrop.Runtime

Portable .NET 10 runtime for the shared action registry, job runner, CLI/MCP, context extraction and local tool adapters. Licensed under the repository MIT license. Parser licenses are recorded in `THIRD-PARTY-NOTICES.txt`.

```csharp
using CtxDrop.Core;
var settings = new Settings { PluginDirectory = "" };
var result = await Automation.RunAsync(
    new("text.lines.length", [Path.GetFullPath("notes.txt")],
        new Dictionary<string, string>(), Path.GetFullPath("output")),
    settings, null, CancellationToken.None);
Console.WriteLine(result.ToJsonString());
```

`ActionRegistry.Create` lists stable action IDs and typed parameters. `Automation.Inspect` classifies a bounded drop. `Automation.RunAsync` uses normal output reservation, verification and undo. `ContextObjects` and `ContextBundleOperations` create cited context; `CtxDrop.Domain.ContextBundles` searches and projects schemas. `Cli.RunAsync` and `McpServer` expose the automation contracts.

Importing this module does not start processes or background work. Explicit jobs may launch configured local tools. State follows `AppPaths`: Windows per-user folders, Linux XDG paths, macOS Application Support, or a portable package's state boundary. Portable staging uses `Data/temp` or the marker directory's `temp`. Application-owned portable scratch follows that boundary. External tools and operating-system runtimes can maintain separate caches; zero host footprint is not claimed. Graceful exit and cancellation stop tracked process trees. Abrupt Unix host termination does not yet guarantee descendant cleanup.

## Transitional source ownership

Core sources link from the canonical Windows source directory, with narrow `CTXDROP_PORTABLE` image/platform adapters. Pure geometry/layout have one shared implementation. This avoids duplicate business logic during migration. The portable assembly intentionally retains identity `CtxDrop` for pack contract compatibility; NuGet identity is `CtxDrop.Runtime`. Windows host and portable runtime are alternative hosts and must not load into the same process. The next migration checkpoint is moving canonical Core after Windows consumes Runtime directly.

Portable image actions need FFmpeg/ffprobe, unlike Windows' built-in GDI codecs. Metadata preservation and exact image comparison reporting currently differ; use the Windows host for those guarantees. The pinned Windows FFmpeg download is explicitly refused on other systems. External packs are trusted .NET code, not sandboxed data.

## Verification

`CtxDrop.Portable.Tests` runs in Windows CI. Windows is the supported release target; Linux/macOS adapters remain development source. `tools/test-portable-consumer.ps1` packs Domain and Runtime, builds an independent consumer and the actual SamplePack source, then exercises the artifacts, including a tracked context-bundle action with preserved source origins. Compilation and cross-publishing alone do not prove native desktop or optional engine behavior.
