namespace CtxDrop.Core;

public static partial class ContextObjects
{
    static async Task RichDocumentAsync(InputItem item, Settings settings, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var pandoc = ToolResolver.Resolve(Capability.Pandoc, settings);
        if (pandoc is null)
        {
            if (item.Ext is ".html" or ".htm")
            {
                var html = TextOps.Decode(await TextOps.ReadFileAsync(item.Path, ct).ConfigureAwait(false)).Text;
                Blocks(TextTools.StripHtml(html), "paragraph", chunks);
                notes.Add("HTML text was read without structure. Install Pandoc to read headings, lists and tables.");
            }
            else notes.Add("RTF structure extraction needs Pandoc. Configure its local executable in DependencyPaths.pandoc.");
            return;
        }
        var directory = Path.Combine(AppPaths.TempDir, "context-document-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var markdown = Path.Combine(directory, "document.md");
            var result = await ProcessRunner.RunAsync(pandoc,
                ["--sandbox", "--from", item.Ext == ".rtf" ? "rtf" : "html", "--to", "commonmark_x", "--wrap", "none", "--output", markdown, item.Path],
                null, null, TimeSpan.FromMinutes(2), ct, limits: new(TimeSpan.FromMinutes(5))).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(markdown)) throw new ToolException("Pandoc could not read this document as local Markdown.");
            var text = TextOps.Decode(await TextOps.ReadFileAsync(markdown, ct).ConfigureAwait(false)).Text;
            Markdown(text, chunks);
            // Pandoc line numbers describe its normalized Markdown, not original RTF/HTML byte or line positions.
            for (int i = 0; i < chunks.Count; i++) chunks[i] = chunks[i] with { Loc = new ChunkLocation(Paragraph: i + 1) };
            notes.Add("Pandoc produced normalized Markdown. Paragraph citations refer to that normalized sequence, not original source lines.");
        }
        finally { DeleteContextStaging(directory); }
    }
}
