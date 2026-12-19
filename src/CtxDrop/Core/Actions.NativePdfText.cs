namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddNativePdfTextConversion(List<DropAction> actions) =>
        actions.Add(new DropAction
        {
            Id = "doc.pdf.txt.native",
            Title = "Extract PDF text (built in)",
            Detail = "Save the text layer as TXT. Layout can change; scanned pages need OCR.",
            Section = Sections.Document,
            MenuPath = ["convert"],
            Accepts = Handlers.AcceptsNativePdfText,
            Run = Handlers.PdfToNativeText,
            PlannedOutput = (input, _) => PlannedName.FromOutput(input, ".txt", "_extracted"),
        });
}
