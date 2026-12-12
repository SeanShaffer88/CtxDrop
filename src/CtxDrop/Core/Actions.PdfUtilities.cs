namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddPdfUtilities(List<DropAction> actions)
    {
        ParamDef Password(bool optional = true) => new("password_file", "Current owner password file", ParamKind.Text, "", Optional: optional, Sensitive: true);
        bool Pdf(InputItem item) => item.Readable && item.Kind == FileKind.Document && item.Format == "pdf";
        void Edit(string id, string title, string operation, ParamDef[] parameters)
        {
            actions.Add(new DropAction { Id = id, Title = title, Detail = "New PDF copy; original stays unchanged", Section = Sections.Document,
                Accepts = Pdf, Params = parameters, Run = (c, ct) => Handlers.EditPdf(c, ct, operation),
                PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_" + operation, ".pdf") });
        }
        Edit("doc.pdf.delete", "Delete PDF pages…", "delete", [new("pages", "Pages", ParamKind.Text, "1"), Password()]);
        Edit("doc.pdf.reorder", "Reorder PDF pages…", "reorder", [new("pages", "Pages", ParamKind.Text, "1"), Password()]);
        Edit("doc.pdf.rotate", "Rotate PDF pages…", "rotate", [new("pages", "Pages", ParamKind.Text, "all"),
            new("degrees", "Rotation in degrees", ParamKind.Choice, "90", Choices: ["90", "180", "270"]), Password()]);
        Edit("doc.pdf.metadata", "Edit PDF title and author…", "metadata", [new("title", "Title", ParamKind.Text, "", Optional: true),
            new("author", "Author", ParamKind.Text, "", Optional: true),
            new("clear_fields", "Clear metadata fields", ParamKind.Choice, "none", Choices: ["none", "title", "author", "both"],
                ChoiceLabels: ["Keep fields", "Clear title", "Clear author", "Clear title and author"]), Password()]);
        Edit("doc.pdf.encrypt", "Add a PDF password…", "encrypt", [Password(), new("new_password_file", "New password file", ParamKind.Text, "", Sensitive: true)]);
        Edit("doc.pdf.decrypt", "Remove a PDF password…", "decrypt", [Password(optional: false)]);
        Edit("doc.pdf.watermark.image", "Add a PNG watermark to PDF…", "watermark", [new("watermark_png", "Local PNG watermark path", ParamKind.Text, "", Optional: true),
            new("watermark_percent", "Watermark size percent", ParamKind.Int, "25", 1, 100), new("pages", "Pages", ParamKind.Text, "all"), Password()]);
        actions.Add(new DropAction { Id = "doc.pdf.embedded", Title = "Extract embedded PDF images…", Detail = "JPEG and PNG-compatible images; other codecs are reported",
            Section = Sections.Document, Accepts = Pdf, Params = [Password()], Run = Handlers.ExtractEmbeddedPdfImages,
            PlannedOutput = (i, _) => PlannedName.FolderOf(i, "_embedded-images") });
        actions.Add(new DropAction { Id = "doc.pdf.flatten", Title = "Flatten PDF forms (qpdf)", Detail = "Unlocked PDF only; needs local qpdf",
            Section = Sections.Document, Accepts = Pdf, RequiredCapability = Capability.Qpdf, Run = Handlers.FlattenPdf,
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_flattened", ".pdf") });
    }
}
