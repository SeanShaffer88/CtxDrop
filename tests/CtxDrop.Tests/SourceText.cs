namespace CtxDrop.Tests;

/// <summary>
/// Reads a source file for the tests that check the UI source, together with its partial-class parts:
/// <c>MenuForm.cs</c> also reads <c>MenuForm.Running.cs</c>, <c>MenuForm.Sample.cs</c> and the rest, so a
/// check keeps working when code moves between the parts.
/// </summary>
static class SourceText
{
    public static string Read(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var parts = Directory.EnumerateFiles(dir, stem + ".*.cs").Order(StringComparer.Ordinal);
        return string.Join("\n", new[] { path }.Concat(parts).Select(File.ReadAllText));
    }
}
