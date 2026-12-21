using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>
/// Resolves an <see cref="ActionDescriptor"/> argv template into a concrete argv array.
/// Because argv is always an array - never a string handed to a shell - a filename containing
/// ';', '&amp;', quotes or newlines cannot alter the command.
/// </summary>
public static class ActionTemplate
{
    private static readonly Regex TokenPattern =
        new(@"\{(?:in|out|outdir|outstem|basename|ext)\}|\{opt\.(?<key>[a-zA-Z0-9_]+)(?::(?<default>[^}]*))?\}", RegexOptions.Compiled);

    /// <summary>Resolves every placeholder in the descriptor's template.</summary>
    public static IReadOnlyList<string> Resolve(
        ActionDescriptor descriptor,
        string inputPath,
        string outputPath,
        IReadOnlyDictionary<string, string> options) => Resolve(descriptor, inputPath, outputPath, options, inputPath);

    internal static IReadOnlyList<string> Resolve(ActionDescriptor descriptor, string inputPath,
        string outputPath, IReadOnlyDictionary<string, string> options, string logicalInputPath)
    {
        if (descriptor.Argv is null)
            throw new InvalidOperationException($"Action '{descriptor.Id}' has no argv template.");

        var result = new string[descriptor.Argv.Count];
        for (int i = 0; i < descriptor.Argv.Count; i++)
        {
            // Resolve once: literal template tokens inside paths or option values are data.
            var token = TokenPattern.Replace(descriptor.Argv[i], m => m.Value switch
            {
                "{in}" => inputPath,
                "{out}" => outputPath,
                "{outdir}" => Path.GetDirectoryName(outputPath) ?? "",
                "{outstem}" => Path.ChangeExtension(outputPath, null),
                "{basename}" => Path.GetFileNameWithoutExtension(logicalInputPath),
                "{ext}" => Path.GetExtension(logicalInputPath).TrimStart('.'),
                _ => options.TryGetValue(m.Groups["key"].Value, out var v)
                    ? v
                    : m.Groups["default"].Success ? m.Groups["default"].Value : ""
            });

            result[i] = token;
        }
        return result;
    }

    /// <summary>Default output path for a descriptor given an input file (collision suffix applied downstream by the job pipeline).</summary>
    public static string DefaultOutput(ActionDescriptor d, string input, string outDir)
    {
        var stem = Path.GetFileNameWithoutExtension(input);
        var name = d.OutputExtension is null ? stem : $"{stem}.{d.OutputExtension}";
        return Path.Combine(outDir, name);
    }
}
