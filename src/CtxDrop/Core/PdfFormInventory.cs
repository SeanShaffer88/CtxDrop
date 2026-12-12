using System.Text.Json;
using System.Text.Json.Nodes;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.AcroForms.Fields;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Tokens;

namespace CtxDrop.Core;

/// <summary>One eligibility policy for names-only inventory and explicitly requested visible form answers.</summary>
internal static class PdfFormInventory
{
    internal const int MaximumNameCharacters=1024*1024;
    internal const long MaximumEncodedBytes=8L*1024*1024;
    internal sealed record Field(string Name,string Type,int? Page,bool Required,bool ReadOnly);
    internal sealed record Projection(Field Metadata,string? Value);
    internal static async Task Export(JobContext context,CancellationToken ct)
    {
        var fields=Read(context.Item.Path,ct);if(fields.Count==0){context.Skip("This PDF has no supported named form fields.");return;}
        var json=JsonSerializer.SerializeToNode(new{schema="ctxdrop.pdf-form-fields/1",fields},new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true})!;
        ContextBundleOperations.ValidateEncodedSize(json,MaximumEncodedBytes);
        var output=context.NewSuffixed("_form_fields",".json");
        await using var stream=new FileStream(output.TempPath,FileMode.CreateNew,FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream,json,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true},ct).ConfigureAwait(false);
        context.Message=Fmt.Plural(fields.Count,"form field");
    }
    internal static FileStream OpenInput(string path)
    {
        var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>64L*1024*1024){input.Dispose();throw new ToolException("This PDF is larger than the 64 MB form export limit.");}return input;
    }
    internal static IReadOnlyList<Field> Read(string path,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var input=OpenInput(path);using var document=PdfDocument.Open(input,new ParsingOptions{MaxStackDepth=64});
            return Project(document,false,ct).Select(x=>x.Metadata).ToArray();
        }
        catch(PdfDocumentEncryptedException){throw new ToolException("This PDF is protected. Save an unlocked copy before you export form fields.");}
        catch(Exception ex)when(ex is PdfDocumentFormatException or IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {throw new ToolException("CtxDrop cannot read form fields from this PDF. The source was not changed.");}
    }
    internal static IReadOnlyList<Projection> Project(PdfDocument document,bool includeValues,CancellationToken ct)
    {
        if(document.IsEncrypted)throw new ToolException("This PDF is protected. Save an unlocked copy before you export form fields.");
        if(document.NumberOfPages>500)throw new ToolException("This PDF has more than 500 pages. Export fields from a smaller PDF.");
        if(!document.TryGetForm(out var form)||form is null)return [];
        if(form.Dictionary.Data.ContainsKey("XFA"))throw new ToolException("This PDF uses an XFA form. CtxDrop cannot export its fields.");
        var result=new List<Projection>();var seen=new HashSet<(string,string,int?)>();int visits=0,names=0,values=0;
        foreach(var field in form.Fields)Visit(field,"",0,0,false);
        return result.OrderBy(x=>x.Metadata.Page??int.MaxValue).ThenBy(x=>x.Metadata.Name,StringComparer.Ordinal).ThenBy(x=>x.Metadata.Type,StringComparer.Ordinal).ToArray();
        void ChargeVisit(int depth){ct.ThrowIfCancellationRequested();if(++visits>5000||depth>20)throw new ToolException("This PDF has too many nested form fields for one export.");}
        bool Hidden(DictionaryToken dictionary)
        {
            if(!dictionary.Data.TryGetValue("F",out var flag))return false;
            int depth=0;
            while(flag is IndirectReferenceToken reference)
            {
                ChargeVisit(++depth);if(depth>20)return true;
                flag=document.Structure.TokenScanner.Get(reference.Data)?.Data;
            }
            // Malformed or unresolved visibility flags are not evidence of a visible control.
            return flag is not NumericToken number||(number.Int&(1|2|32))!=0;
        }
        DictionaryToken? Dictionary(IToken token)=>token is DictionaryToken direct?direct:token is IndirectReferenceToken reference?document.Structure.TokenScanner.Get(reference.Data)?.Data as DictionaryToken:null;
        bool VisibleWidgets(DictionaryToken dictionary,int depth,bool inheritedHidden,bool requireAll=false)
        {
            if(inheritedHidden||Hidden(dictionary))return false;
            if(!dictionary.Data.TryGetValue("Kids",out var kidsToken))return true;
            if(kidsToken is not ArrayToken kids)return false;
            bool visible=false,all=true;
            foreach(var child in kids.Data)
            {
                ChargeVisit(depth+1);var widget=Dictionary(child);if(widget is null){all=false;continue;}
                if(widget.Data.TryGetValue("Subtype",out var subtype)&&subtype is NameToken name&&name.Data=="Widget")
                {bool childVisible=VisibleWidgets(widget,depth+1,false,requireAll);visible|=childVisible;all&=childVisible;}
                else all=false;
            }
            return visible&&(!requireAll||all);
        }
        void Visit(AcroFieldBase field,string parent,int depth,uint inheritedFlags,bool inheritedHidden)
        {
            ChargeVisit(depth);string part=field.Information.PartialName??"";
            if(part.Length>4096||parent.Length+(part.Length==0?0:part.Length+(parent.Length>0?1:0))>4096)throw new ToolException("This PDF has a form field name longer than 4,096 characters.");
            string name=part.Length==0?parent:parent.Length==0?part:parent+"."+part;uint flags=field.FieldFlags|inheritedFlags;
            bool hidden=inheritedHidden||Hidden(field.Dictionary);if(hidden)return;
            if(field is AcroNonTerminalField group){foreach(var child in group.Children)Visit(child,name,depth+1,flags,hidden);return;}
            const uint privateText=(1u<<13)|(1u<<20);
            string? type=field switch{AcroTextField when(flags&privateText)==0=>"text",AcroCheckboxField=>"checkbox",AcroRadioButtonField=>"radio",AcroComboBoxField=>"combo_box",AcroListBoxField=>"list_box",_=>null};
            if(type is null||string.IsNullOrWhiteSpace(name)||!VisibleWidgets(field.Dictionary,depth,hidden))return;
            int? page=field.PageNumber is >0&&field.PageNumber<=document.NumberOfPages?field.PageNumber:null;
            if(!seen.Add((name,type,page)))return;
            if(name.Length>MaximumNameCharacters-names)throw new ToolException("PDF form names exceed the 1 Mi character aggregate limit.");names+=name.Length;
            string? value=null;
            if(includeValues)
            {
                // A field-level selection can refer only to a hidden child widget. Without proof
                // that every widget is visible, preserve metadata but suppress its answer.
                value=!VisibleWidgets(field.Dictionary,depth,hidden,requireAll:true)?"":field switch{AcroTextField text=>text.Value??"",AcroCheckboxField check=>check.IsChecked?"true":"false",AcroRadioButtonField radio=>radio.IsSelected?radio.CurrentValue?.Data??"":"",AcroComboBoxField combo=>string.Join(", ",combo.SelectedOptions),AcroListBoxField list=>string.Join(", ",list.SelectedOptions),_=>""};
                if(value.Length>4*1024*1024-values)throw new ToolException("Visible PDF form values exceed the 4 Mi character aggregate context limit.");values+=value.Length;
            }
            result.Add(new(new(name,type,page,(flags&2)!=0,(flags&1)!=0),value));
        }
    }
}
