using CtxDrop.Core;

// Regenerates docs/COVERAGE.md from the live catalog (which is generated from the registry),
// so the coverage doc cannot drift from the code. Run on Windows:
//   dotnet run --project tools/CoverageGen > docs/COVERAGE.md
var settings = new Settings();
var catalog = ActionCatalog.BuildAll(settings);
var caps = new CapabilityRegistry(settings);

Console.WriteLine("# Format & Action Coverage");
Console.WriteLine();
Console.WriteLine("Generated from the action catalog (`tools/CoverageGen`); do not edit by hand.");
Console.WriteLine("Every pack ships in the one executable and is enabled by default.");
Console.WriteLine();
Console.WriteLine("| Pack | Actions | Needs |");
Console.WriteLine("|------|---------|-------|");
foreach (var pack in PackCatalog.All)
{
    var rows = catalog.Where(d => d.PackId == pack.Id).ToList();
    var needs = rows.Count == 0 ? "-"
        : string.Join(", ", rows.Select(r => r.Requires).Distinct().Select(c => c.ToString()));
    Console.WriteLine($"| {pack.DisplayName} (`{pack.Id}`) | {rows.Count} | {needs} |");
}
Console.WriteLine();
Console.WriteLine($"Total: {catalog.Count} actions.");
Console.WriteLine();
Console.WriteLine("## Actions");
Console.WriteLine();
Console.WriteLine("| Id | Action | Pack | Needs | Extensions |");
Console.WriteLine("|----|--------|------|-------|------------|");
foreach (var d in catalog.OrderBy(d => d.PackId).ThenBy(d => d.Id))
{
    var available = caps.IsAvailable(d.Requires) ? "" : " (not installed)";
    Console.WriteLine($"| `{d.Id}` | {d.DisplayName} | {d.PackId} | {d.Requires}{available} | {string.Join(" ", d.InputExtensions)} |");
}
Console.WriteLine();
Console.WriteLine("## Tools");
Console.WriteLine();
Console.WriteLine("| Tool | Status | How to get it |");
Console.WriteLine("|------|--------|---------------|");
foreach (var dep in ToolCatalog.All)
{
    var cap = Enum.GetValues<Capability>().First(c => ToolCatalog.For(c)?.Id == dep.Id);
    var status = caps.PathFor(cap) is { } p ? $"found: `{p}`" : "not installed";
    var how = dep.DownloadUrl is not null ? "one-click download in CtxDrop (pinned, hash-verified)"
        : dep.WingetId is not null ? $"winget install {dep.WingetId}" : "install it and/or set its path in config.json (dependencyPaths)";
    Console.WriteLine($"| {dep.DisplayName} | {status} | {how} |");
}
