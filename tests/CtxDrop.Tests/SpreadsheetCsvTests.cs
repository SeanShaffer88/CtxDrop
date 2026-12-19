using System.IO.Compression;
using System.Xml.Linq;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public sealed class SpreadsheetCsvTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ctxdrop-xlsx-{Guid.NewGuid():N}.xlsx");
    private const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string DocRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace S = Sheet;

    [Fact]
    public void Roundtrip_preserves_values_and_creates_text_cells_not_formulas()
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFFname,name,id,note,empty\r\n\"a,b\",\"x\r\ny\",0003,=1+1,\n雪,  tail  ,0000,_x0041_,");
        string csv = Handlers.DecodePlainTextForConversion(bytes, "CSV");
        var rows = Handlers.ParseDelimitedRows(csv, ',', default);
        SpreadsheetCsv.Write(_path, rows, default);
        using (var zip = ZipFile.OpenRead(_path))
        using (var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            var cells = XDocument.Load(sheet).Descendants(S + "c").ToArray();
            Assert.Equal(15, cells.Length);
            Assert.All(cells, c => Assert.Equal("inlineStr", (string?)c.Attribute("t")));
            Assert.Empty(cells.SelectMany(c => c.Elements(S + "f")));
            Assert.Equal("0003", cells[7].Value);
            Assert.Equal("=1+1", cells[8].Value);
            Assert.Equal("_x005F_x0041_", cells[13].Value);
        }
        var read = SpreadsheetCsv.Read(_path, default);
        Assert.Equal(rows.Count, read.Count);
        for (int r = 0; r < rows.Count; r++) Assert.Equal(rows[r], read[r]);
        Assert.Contains("\"x\r\ny\",0003,=1+1,", Handlers.RenderDelimitedRows(read, ',', "\r\n", default));
    }

    [Fact]
    public void Column_widths_allow_typical_labels_without_trimming_long_values()
    {
        var longValue = new string('x', 100);
        SpreadsheetCsv.Write(_path, [["Short", "Readable notes column"], ["001", longValue]], default);
        using (var zip = ZipFile.OpenRead(_path))
        using (var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            var widths = XDocument.Load(sheet).Descendants(S + "col").Select(col => (int)col.Attribute("width")!).ToArray();
            Assert.Equal([12, 50], widths);
        }
        Assert.Equal(longValue, SpreadsheetCsv.Read(_path, default)[1][1]);
    }

    [Fact]
    public void Stored_values_are_not_display_values_and_gaps_are_preserved()
    {
        Fixture("""
            <sheetData><row r="1"><c r="A1" t="s"><v>0</v></c><c r="C1" s="3"><v>46197</v></c>
            <c r="D1" t="d"><v>2026-06-24</v></c><c r="E1"><f>1+2</f><v>3</v></c><c r="F1" t="b"><v>1</v></c></row>
            <row r="3"><c r="B3" t="inlineStr"><is><t xml:space="preserve">  雪  </t></is></c></row></sheetData>
            """, sharedStrings: "<sst xmlns='" + Sheet + "'><si><r><t>00</t></r><r><t>09</t></r><rPh sb='0' eb='1'><t>ignored</t></rPh></si></sst>");
        var result = SpreadsheetCsv.Read(_path, default);
        Assert.Equal(3, result.Count);
        Assert.Equal(["0009", "", "46197", "2026-06-24", "3", "TRUE"], result[0]);
        Assert.Equal(["", "", "", "", "", ""], result[1]);
        Assert.Equal(["", "  雪  ", "", "", "", ""], result[2]);
    }

    [Fact]
    public void Empty_sheet_exports_no_records()
    {
        Fixture("<sheetData />");
        Assert.Empty(SpreadsheetCsv.Read(_path, default));
    }

    [Theory]
    [InlineData("<sheetData><row r='1' hidden='1' /></sheetData>", "Unhide rows")]
    [InlineData("<cols><col min='1' max='3' hidden='true'/></cols><sheetData/>", "unhide columns")]
    [InlineData("<sheetData/><mergeCells><mergeCell ref='A1:B1'/></mergeCells>", "Unmerge cells")]
    [InlineData("<sheetData><row><c><f>1+2</f><v/></c></row></sheetData>", "no cached value")]
    [InlineData("<sheetData><row><c t='e'><v>#N/A</v></c></row></sheetData>", "error value")]
    [InlineData("<sheetData><row r='1'><c r='XFD1'/></row><row r='100000'/></sheetData>", "too sparse")]
    public void Unsupported_or_ambiguous_workbook_is_rejected(string body, string message)
    {
        Fixture(body);
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => SpreadsheetCsv.Read(_path, default)).Message);
    }

    [Theory]
    [InlineData("<sheet name='Other' sheetId='2' r:id='second'/>", "visible worksheet")]
    [InlineData("", "External workbook links", "External")]
    [InlineData("", "invalid Excel package target", null, "../outside.xml")]
    public void Multiple_sheets_external_links_or_unsafe_targets_are_rejected(string extraSheet, string message,
        string? targetMode = null, string target = "/xl/worksheets/sheet1.xml")
    {
        Fixture("<sheetData/>", extraSheet, targetMode, target);
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => SpreadsheetCsv.Read(_path, default)).Message);
    }

    [Fact]
    public void Does_not_overwrite_a_preexisting_file()
    {
        File.WriteAllText(_path, "keep");
        Assert.ThrowsAny<IOException>(() => SpreadsheetCsv.Write(_path, [["replacement"]], default));
        Assert.Equal("keep", File.ReadAllText(_path));
    }

    [Fact]
    public void Cancelled_write_does_not_create_a_file()
    {
        Assert.Throws<OperationCanceledException>(() => SpreadsheetCsv.Write(_path, [["data"]], new CancellationToken(true)));
        Assert.False(File.Exists(_path));
    }

    private void Fixture(string body, string extraSheet = "", string? targetMode = null,
        string target = "/xl/worksheets/sheet1.xml", string? sharedStrings = null)
    {
        const string rootRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string app = "application/vnd.openxmlformats-officedocument.spreadsheetml";
        using var zip = ZipFile.Open(_path, ZipArchiveMode.Create);
        Add("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Override PartName="/xl/workbook.xml" ContentType="{app}.sheet.main+xml" />
                <Override PartName="/xl/worksheets/sheet1.xml" ContentType="{app}.worksheet+xml" />
                <Override PartName="/xl/sharedStrings.xml" ContentType="{app}.sharedStrings+xml" />
            </Types>
            """);
        Add("_rels/.rels", $"<Relationships xmlns='{rootRel}'><Relationship Id='rIdX' Type='{DocRel}/officeDocument' Target='xl/workbook.xml' /></Relationships>");
        Add("xl/workbook.xml", $"<workbook xmlns='{Sheet}' xmlns:r='{DocRel}'><sheets><sheet name='Data' sheetId='1' r:id='sheetRef'/>{extraSheet}</sheets></workbook>");
        string mode = targetMode is null ? "" : $"TargetMode='{targetMode}'";
        string sharedRel = sharedStrings is null ? "" : $"<Relationship Id='shared' Type='{DocRel}/sharedStrings' Target='sharedStrings.xml'/>";
        Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns='{rootRel}'><Relationship Id='sheetRef' Type='{DocRel}/worksheet' Target='{target}' {mode}/>{sharedRel}</Relationships>");
        Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns='{Sheet}'>{body}</worksheet>");
        if (sharedStrings is not null) Add("xl/sharedStrings.xml", sharedStrings);

        void Add(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }

    public void Dispose() => File.Delete(_path);
}
