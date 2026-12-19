using System.Text;
using CtxDrop.Core;

namespace CtxDrop.CoverageGen;

/// <summary>
/// Renders docs/COVERAGE.md from the live action catalog. The output depends only on the code:
/// it uses default settings with external packs off, and it does not look at which tools are
/// installed on this computer. CoverageGen writes the file, and CoverageDocTests fails when the
/// committed file is different from this output.
/// </summary>
public static class CoverageDoc
{
    public static string Render()
    {
        var settings = new Settings { PluginDirectory = "" };
        var catalog = ActionCatalog.BuildAll(settings);
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');

        Line("# Format & Action Coverage");
        Line();
        Line("_CtxDrop makes this file from its action catalog. Do not edit it by hand. To make it again, run");
        Line("`dotnet run --project tools/CoverageGen` on Windows. The tiers tell what a user must install.");
        Line("They do not tell what is in the download: **all packs are in the one executable, and all packs");
        Line("are on by default**._");
        Line();
        Line("| Tier | Requirement | What it gives |");
        Line("|------|-------------|---------------|");
        Line("| **0 - Native** | Only CtxDrop | Operations on any file, ZIP/TAR, hashes, text/data changes, PNG/JPEG/BMP/GIF/TIFF image operations, images to PDF |");
        Line("| **1 - FFmpeg** | One-click install (~114 MB, a known build with a hash check) | Video and audio conversion, WebP/HEIC/AVIF stills, extract frames/audio, compress/trim/resize/normalize |");
        Line("| **2 - LibreOffice** | Install LibreOffice (~350 MB; CtxDrop never downloads it) | Word/Excel/PowerPoint/OpenDocument/RTF conversions and document compare |");
        Line("| **3 - Optional tools** | Each tool separately; CtxDrop finds the tools that are installed | One or more actions for each tool, in the Optional tools pack |");
        Line();
        Line($"## Packs ({catalog.Count} registered IDs with the default settings)");
        Line();
        Line("| Pack | Id | Actions | Needs |");
        Line("|------|----|---------|-------|");
        foreach (var pack in PackCatalog.All)
        {
            var rows = catalog.Where(d => d.PackId == pack.Id).ToList();
            var needs = Needs(rows.Select(r => r.Requires));
            if (needs != "-" && rows.Any(r => r.Requires == Capability.None)) needs += " (some actions)";
            Line($"| {pack.DisplayName} | `{pack.Id}` | {rows.Count} | {needs} |");
        }
        Line();
        Line("External packs from the pack folder, custom actions and saved chains add their own actions to");
        Line("these counts. The counts come from the registry (`ActionCatalog.BuildAll`). Aliases count as separate IDs, not separate menu entries.");
        Line("A registered ID does not guarantee that its tool is installed, that it applies to a specific");
        Line("file, or that it has been tested end to end. Run `CtxDrop.exe actions <paths>` for target-specific");
        Line("action discovery and `CtxDrop.exe deps` for local tool status.");
        Line();
        Line("## Actions");
        Line();
        Line("Extensions are catalog hints. Some native actions inherit pack-wide hints; the");
        Line("selection rules and file content checks determine actual targets.");
        Line();
        Line("| Id | Action | Pack | Needs | Extension hints |");
        Line("|----|--------|------|-------|------------|");
        foreach (var d in catalog.OrderBy(d => d.PackId, StringComparer.Ordinal).ThenBy(d => d.Id, StringComparer.Ordinal))
            Line($"| `{d.Id}` | {Cell(d.DisplayName)} | {d.PackId} | {Needs([d.Requires])} | {string.Join(" ", d.InputExtensions)} |");
        Line();
        Line("## Tools");
        Line();
        Line("| Tool | How to get it |");
        Line("|------|---------------|");
        foreach (var dep in ToolCatalog.All)
        {
            var how = dep.DownloadUrl is not null ? "One-click download in CtxDrop (a known build with a hash check)"
                : dep.WingetId is not null ? $"`winget install {dep.WingetId}`"
                : "Install it, or set its path in `dependencyPaths` in config.json";
            Line($"| {dep.DisplayName} | {how} |");
        }
        return sb.ToString();
    }

    /// <summary>The tools a set of rows needs, by display name; "-" when none of them needs a tool.</summary>
    static string Needs(IEnumerable<Capability> caps)
    {
        var names = caps.Where(c => c != Capability.None).Distinct()
            .Select(c => ToolCatalog.For(c)?.DisplayName ?? c.ToString()).ToList();
        return names.Count == 0 ? "-" : string.Join(", ", names);
    }

    static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}
