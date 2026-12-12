using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Tests;

public class PdfFormInventoryTests
{
    [Fact]
    public async Task Exports_field_names_and_pages_but_not_answers_or_hidden_controls()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        var original = Fixture();
        File.WriteAllBytes(pdf, original);
        var settings = Make.Settings();
        var item = Make.Item(pdf, d.Path);
        var action = ActionRegistry.Create(settings).Single(candidate => candidate.Id == "doc.pdf.formfields");
        var result = await new JobRunner(1).RunAsync(action, [item], new Dictionary<string, string>(),
            settings, new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal("sample_form_fields.json", Path.GetFileName(result.Outputs.Single()));
        var text = File.ReadAllText(result.Outputs.Single());
        Assert.DoesNotContain("answer-must-not-export", text);
        Assert.DoesNotContain("page-text-must-not-export", text);
        Assert.DoesNotContain("PasswordField", text);
        Assert.DoesNotContain("HiddenField", text);
        using var json = JsonDocument.Parse(text);
        Assert.Equal("ctxdrop.pdf-form-fields/1", json.RootElement.GetProperty("schema").GetString());
        var field = Assert.Single(json.RootElement.GetProperty("fields").EnumerateArray());
        Assert.Equal("ContactName", field.GetProperty("name").GetString());
        Assert.Equal("text", field.GetProperty("type").GetString());
        Assert.Equal(1, field.GetProperty("page").GetInt32());
        Assert.True(field.GetProperty("required").GetBoolean());
        Assert.False(field.GetProperty("readOnly").GetBoolean());
        Assert.Equal(original, File.ReadAllBytes(pdf));

        // The same PDF really has page text. The field list must never fall back to page content.
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var chunks = new List<ContextChunk>();
        ContextObjects.PdfPages(document.GetPage(1).Text, chunks, []);
        var chunk = Assert.Single(chunks);
        Assert.Contains("page-text-must-not-export", chunk.Text);
        Assert.Equal(1, chunk.Loc.Page);
    }

    [Fact]
    public void No_form_does_not_infer_fields_from_page_text()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        File.WriteAllBytes(pdf, PdfAnnotationTests.Fixture());
        Assert.Empty(PdfFormInventory.Read(pdf, CancellationToken.None));
    }

    [Fact]
    public void Canceled_job_leaves_the_file_unopened() =>
        Assert.Throws<OperationCanceledException>(() => PdfFormInventory.Read("not-needed.pdf", new CancellationToken(true)));

    [Fact]
    public void Rejects_an_oversized_pdf_before_opening_the_document()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        using (var stream = File.Create(pdf)) stream.SetLength(64L * 1024 * 1024 + 1);
        Assert.Contains("64 MB", Assert.Throws<ToolException>(() => PdfFormInventory.Read(pdf, CancellationToken.None)).Message);
    }

    [Theory]
    [InlineData("/F 1")]
    [InlineData("/F 2")]
    [InlineData("/F 32")]
    [InlineData("/Ff 8192")]
    [InlineData("/Ff 1048576")]
    public void Private_or_invisible_fields_never_enter_inventory_or_opt_in_values(string flags)
    {
        using var d=new TestDir();var path=d.File("private.pdf",Form(["<< /FT /Tx /T (SecretName) /V (SECRET_VALUE) "+flags+" >>"]));
        Assert.Empty(PdfFormInventory.Read(path,CancellationToken.None));
        using var pdf=UglyToad.PdfPig.PdfDocument.Open(path);Assert.Empty(PdfFormInventory.Project(pdf,true,CancellationToken.None));
    }
    [Fact]
    public void Raw_hidden_child_widgets_and_inherited_password_flags_are_excluded()
    {
        using var d=new TestDir();var path=d.File("widgets.pdf",Form([
            "<< /FT /Tx /T (HiddenKids) /V (KID_SECRET) /Kids [6 0 R] >>",
            "<< /Subtype /Widget /F 32 /Rect [0 0 20 20] >>",
            "<< /T (Group) /Ff 8192 /Kids [8 0 R] >>",
            "<< /Parent 7 0 R /FT /Tx /T (InheritedSecret) /V (PARENT_SECRET) >>"],"5 0 R 7 0 R"));
        Assert.Empty(PdfFormInventory.Read(path,CancellationToken.None));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Indirect_visibility_flags_hide_fields_and_child_widgets(bool widget)
    {
        using var d=new TestDir();var fields=widget?new[]{"<< /FT /Tx /T (SECRET_NAME) /V (SECRET_VALUE) /Kids [6 0 R] >>","<< /Subtype /Widget /F 7 0 R >>","32"}:new[]{"<< /FT /Tx /T (SECRET_NAME) /V (SECRET_VALUE) /F 6 0 R >>","32"};
        var path=d.File("indirect.pdf",Form(fields,"5 0 R"));Assert.Empty(PdfFormInventory.Read(path,CancellationToken.None));
        using var pdf=UglyToad.PdfPig.PdfDocument.Open(path);Assert.Empty(PdfFormInventory.Project(pdf,true,CancellationToken.None));
    }
    [Fact]
    public void Hidden_child_selection_is_not_exposed_by_opt_in_radio_values()
    {
        using var d=new TestDir();var path=d.File("radio.pdf",Form([
            "<< /FT /Btn /Ff 32768 /T (Radio) /V /SECRET /Kids [6 0 R 7 0 R] >>",
            "<< /Subtype /Widget /Parent 5 0 R /AS /Off /AP << /N << /Public 8 0 R /Off 8 0 R >> >> /Rect [0 0 20 20] >>",
            "<< /Subtype /Widget /Parent 5 0 R /AS /SECRET /F 2 /AP << /N << /SECRET 8 0 R /Off 8 0 R >> >> /Rect [0 20 20 40] >>",
            "<< /Length 0 >>\nstream\n\nendstream"],"5 0 R"));
        using var pdf=UglyToad.PdfPig.PdfDocument.Open(path);var fields=PdfFormInventory.Project(pdf,true,CancellationToken.None);
        Assert.DoesNotContain(fields,f=>f.Value?.Contains("SECRET")==true);Assert.NotEmpty(fields);
    }
    [Fact]
    public void Signatures_buttons_and_xfa_are_not_projected_and_missing_page_stays_null()
    {
        using var d=new TestDir();var path=d.File("types.pdf",Form([
            "<< /FT /Sig /T (Signature) /V (SIGN_SECRET) >>",
            "<< /FT /Btn /Ff 65536 /T (RunScript) /AA << /D << /S /JavaScript /JS (SCRIPT_SECRET) >> >> >>",
            "<< /FT /Tx /T (Visible) /V (PUBLIC_VALUE) /DV (DEFAULT_SECRET) >>"]));
        var field=Assert.Single(PdfFormInventory.Read(path,CancellationToken.None));Assert.Equal("Visible",field.Name);Assert.Null(field.Page);
        path=d.File("xfa.pdf",Form(["<< /FT /Tx /T (Visible) >>"],extra:"/XFA (unsupported)"));
        Assert.Contains("XFA",Assert.Throws<ToolException>(()=>PdfFormInventory.Read(path,CancellationToken.None)).Message);
    }
    [Fact]
    public async Task Default_context_json_markdown_and_bundle_exclude_dictionary_answers_but_explicit_action_includes_only_visible()
    {
        using var d=new TestDir();var path=d.File("values.pdf",Fixture());var item=Make.Item(path,d.Path);
        var context=await ContextObjects.ExtractAsync(item,Make.Settings(),new ContextExtractionOptions(),CancellationToken.None);
        Assert.DoesNotContain("ContactName",ContextObjects.ToJson(context).ToJsonString());Assert.DoesNotContain("answer-must-not-export",ContextObjects.ToMarkdown(context));
        var bundle=await ContextBundleOperations.CreateAsync([path],Make.Settings(),new(),CancellationToken.None);Assert.DoesNotContain("answer-must-not-export",bundle.ToJsonString());
        var action=ActionRegistry.Create(Make.Settings()).Single(a=>a.Id=="doc.pdf.context.formvalues");Assert.Empty(action.Params);
        var result=await new JobRunner(1).RunAsync(action,[item],Make.NoParams,Make.Settings(),new Tools(null),new Recorder(),CancellationToken.None);
        Assert.Equal(JobStatus.Done,result.Status);Assert.EndsWith("_context_form_values.json",Assert.Single(result.Outputs));var text=File.ReadAllText(result.Outputs[0]);
        Assert.Contains("answer-must-not-export-A",text);Assert.DoesNotContain("answer-must-not-export-B",text);Assert.DoesNotContain("answer-must-not-export-C",text);
        Assert.False(ContextRequests.Options(new Dictionary<string,string>()).IncludePdfFormValues);
        Assert.True(ContextRequests.Options(new Dictionary<string,string>{{"pdf_form_values","true"}}).IncludePdfFormValues);
    }
    [Fact]
    public void Aggregate_names_and_encoded_output_have_independent_limits()
    {
        using var d=new TestDir();var fields=Enumerable.Range(0,270).Select(i=>"<< /FT /Tx /T ("+i+new string('n',4000)+") >>").ToArray();
        var path=d.File("names.pdf",Form(fields));Assert.Contains("aggregate",Assert.Throws<ToolException>(()=>PdfFormInventory.Read(path,CancellationToken.None)).Message);
        var value=new System.Text.Json.Nodes.JsonObject{["value"]=new string('\u0001',1500000)};
        Assert.Throws<ToolException>(()=>ContextBundleOperations.ValidateEncodedSize(value,PdfFormInventory.MaximumEncodedBytes));
    }
    static byte[] Form(string[] fields,string? roots=null,string extra="")
    {
        var objects=new List<string>{"<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>","<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 240] /Resources << >> >>",
            "<< /Fields ["+(roots??string.Join(" ",Enumerable.Range(5,fields.Length).Select(i=>$"{i} 0 R")))+"] "+extra+" >>"};objects.AddRange(fields);return Objects(objects.ToArray());
    }
    static byte[] Fixture()
    {
        const string page = "BT /F1 10 Tf 10 100 Td (page-text-must-not-export) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 240] /Resources << /Font << /F1 8 0 R >> >> /Contents 9 0 R /Annots [5 0 R 6 0 R 7 0 R] >>",
            "<< /Fields [5 0 R 6 0 R 7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 10 80 25] /Ff 2 /T (ContactName) /V (answer-must-not-export-A) >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 30 80 50] /Ff 8192 /T (PasswordField) /V (answer-must-not-export-B) >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 55 80 75] /F 2 /T (HiddenField) /V (answer-must-not-export-C) >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            FormattableString.Invariant($"<< /Length {page.Length} >>\nstream\n{page}\nendstream"),
        ];
        return Objects(objects);
    }
    static byte[] Objects(string[] objects)
    {
        var text = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) text.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        text.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }
}
