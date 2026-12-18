namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddPlainTextConversions(List<DropAction> actions)
    {
        Add("text.txt.md", "Convert TXT to Markdown", "Keep literal text in a code block. UTF-8 output.", ".md", Handlers.PlainTextToMarkdown);
        Add("text.txt.rtf", "Convert TXT to RTF", "Keep the text, tabs, and line breaks in an editable RTF file.", ".rtf", Handlers.PlainTextToRtf);

        Add("text.txt.docx", "Convert TXT to Word (.docx)", "Keep the text, tabs, and line breaks in an editable Word file.", ".docx", Handlers.PlainTextToDocx);

        void Add(string id, string title, string detail, string extension, Func<JobContext, CancellationToken, Task> run) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert"],
                Accepts = Handlers.AcceptsPlainTextConversion, Run = run,
                PlannedOutput = (input, _) => PlannedName.FromOutput(input, extension, "_converted"),
            });
    }
}
