using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms.Fields;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Tokens;

namespace CtxDrop.Core;

/// <summary>Exports the layout of an interactive PDF form, not the answers entered in it.</summary>
internal static class PdfFormInventory
{
    internal sealed record Field(string Name, string Type, int? Page, bool Required, bool ReadOnly);

    internal static async Task Export(JobContext context, CancellationToken cancellationToken)
    {
        var fields = Read(context.Item.Path, cancellationToken);
        if (fields.Count == 0)
        {
            context.Skip("This PDF has no supported named form fields.");
            return;
        }
        var output = context.NewSuffixed("_form_fields", ".json");
        await using var stream = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, new { schema = "ctxdrop.pdf-form-fields/1", fields },
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true },
            cancellationToken).ConfigureAwait(false);
        context.Message = Fmt.Plural(fields.Count, "form field");
    }

    internal static IReadOnlyList<Field> Read(string path, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            if (input.Length > 64L * 1024 * 1024)
                throw new ToolException("This PDF is larger than the 64 MB form export limit.");
            using var document = PdfDocument.Open(input, new ParsingOptions { MaxStackDepth = 64 });
            if (document.IsEncrypted)
                throw new ToolException("This PDF is protected. Save an unlocked copy before you export form fields.");
            if (document.NumberOfPages > 500)
                throw new ToolException("This PDF has more than 500 pages. Export fields from a smaller PDF.");
            if (!document.TryGetForm(out var form) || form is null) return [];
            if (form.Dictionary.Data.ContainsKey("XFA"))
                throw new ToolException("This PDF uses an XFA form. CtxDrop cannot export its fields.");

            var fields = new List<Field>();
            var seen = new HashSet<(string Name, string Type, int? Page)>();
            int visits = 0;
            foreach (var field in form.Fields)
                Visit(field, "", 0, 0);
            return fields.OrderBy(field => field.Page ?? int.MaxValue)
                .ThenBy(field => field.Name, StringComparer.Ordinal)
                .ThenBy(field => field.Type, StringComparer.Ordinal).ToList();

            void Visit(AcroFieldBase field, string parent, int depth, uint inheritedFlags)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++visits > 5_000 || depth > 20)
                    throw new ToolException("This PDF has too many nested form fields for one export.");

                var part = field.Information.PartialName ?? "";
                var name = part.Length == 0 ? parent : parent.Length == 0 ? part : parent + "." + part;
                if (name.Length > 4_096)
                    throw new ToolException("This PDF has a form field name longer than 4,096 characters.");

                uint flags = field.FieldFlags | inheritedFlags;
                // Widget flags: Invisible, Hidden and NoView. Do not export controls that are not shown.
                bool hidden = (field.Dictionary.Data.TryGetValue("F", out var token)
                    && token is NumericToken number && (number.Int & (1 | 2 | 32)) != 0);
                if (hidden) return;
                if (field is AcroNonTerminalField group)
                {
                    foreach (var child in group.Children) Visit(child, name, depth + 1, flags);
                    return;
                }

                // Export structure only. Skip password and file-selection text fields, action buttons and signatures.
                const uint PrivateText = (1u << 13) | (1u << 20);
                string? type = field switch
                {
                    AcroTextField when (flags & PrivateText) == 0 => "text",
                    AcroCheckboxField => "checkbox",
                    AcroRadioButtonField => "radio",
                    AcroComboBoxField => "combo_box",
                    AcroListBoxField => "list_box",
                    _ => null,
                };
                if (type is null || string.IsNullOrWhiteSpace(name)) return;
                int? page = field.PageNumber is > 0 && field.PageNumber <= document.NumberOfPages
                    ? field.PageNumber : null;
                if (seen.Add((name, type, page)))
                    fields.Add(new(name, type, page, (flags & 2) != 0, (flags & 1) != 0));
            }
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new ToolException("This PDF is protected. Save an unlocked copy before you export form fields.");
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new ToolException("CtxDrop cannot read form fields from this PDF. The source was not changed.");
        }
    }
}
