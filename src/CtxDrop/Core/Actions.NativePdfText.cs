namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddNativePdfTextConversion(List<DropAction> actions)
    {
        Add("doc.pdf.txt.native", "Extract PDF text (built in)",
            "Save the text layer as TXT. Layout can change; scanned pages need OCR.",
            ".txt", Handlers.PdfToNativeText);
        Add("doc.pdf.html.native", "Convert PDF text to HTML",
            "Save a local web page made from the text layer. Loses formatting, images, and layout. Image-only PDFs need OCR.",
            ".html", Handlers.PdfToLiteralHtml);
        Add("doc.pdf.docx.native", "Convert PDF text to Word (.docx)",
            "Save editable text in a Word file. Loses formatting, images, and layout. Image-only PDFs need OCR.",
            ".docx", Handlers.PdfToLiteralDocx);

        void Add(string id, string title, string detail, string ext, Func<JobContext, CancellationToken, Task> run) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Document, MenuPath = ["convert"],
                Accepts = Handlers.AcceptsNativePdfText, Run = run,
                PlannedOutput = (input, _) => PlannedName.FromOutput(input, ext, "_extracted"),
            });
    }
}
