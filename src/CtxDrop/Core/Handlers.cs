using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

/// <summary>The work behind each action. Each writes only to the temp paths it reserved.</summary>
internal static partial class Handlers
{
    // ── Custom commands ──────────────────────────────────────────────────────────

    public static async Task Custom(JobContext c, CancellationToken ct, CustomActionDef def)
    {
        var exe = ExeResolver.Resolve(def.Exe) ?? throw new ToolException($"Program not found: {def.Exe}");
        OutputTarget? o = def.OutputExt == ""
            ? null
            : c.NewSuffixed(def.OutputSuffix, string.IsNullOrWhiteSpace(def.OutputExt) ? c.Item.Ext : "." + def.OutputExt.Trim().TrimStart('.'));

        var vars = new Dictionary<string, string>
        {
            ["input"] = c.Item.Path, ["output"] = o?.TempPath ?? "", ["inputDir"] = c.Item.Dir,
            ["name"] = c.Item.Name, ["stem"] = c.Item.Stem, ["ext"] = c.Item.Ext,
        };
        var args = def.Args.Select(a => Template.Expand(a, vars)).ToList();
        var r = await ProcessRunner.RunAsync(exe, args, null, null, null, ct, Path.GetDirectoryName(exe)).ConfigureAwait(false);
        if (r.ExitCode != 0)
            throw new ToolException($"{Path.GetFileName(exe)} exited with code {r.ExitCode}: {string.Join(" · ", r.StderrTail.TakeLast(2))}");
        if (o != null && !File.Exists(o.TempPath))
            throw new ToolException($"{Path.GetFileName(exe)} did not write the {{output}} file.");
    }
}
