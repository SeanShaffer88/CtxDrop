using System.Text;
using CtxDrop.CoverageGen;

// Writes docs/COVERAGE.md from the live action catalog, so that the coverage doc cannot drift
// from the code. Run on Windows:   dotnet run --project tools/CoverageGen
// An optional argument gives a different output path.
var path = args.Length > 0 ? Path.GetFullPath(args[0]) : DefaultPath();
File.WriteAllText(path, CoverageDoc.Render(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
Console.WriteLine($"Wrote {path}");
return 0;

static string DefaultPath()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
    if (dir == null) throw new InvalidOperationException("Cannot find CtxDrop.slnx above the program folder. Give the output path as an argument.");
    return Path.Combine(dir.FullName, "docs", "COVERAGE.md");
}
