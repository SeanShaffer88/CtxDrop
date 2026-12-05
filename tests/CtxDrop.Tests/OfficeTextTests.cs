using System.Xml;

namespace CtxDrop.Tests;

/// <summary>Text from LibreOffice's flat XML: spreadsheets row by row, PDF pages and slides in reading order.</summary>
public class OfficeTextTests
{
    const string Ns = """
        xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
        xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
        xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
        xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"
        xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0"
        xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0"
        xmlns:presentation="urn:oasis:names:tc:opendocument:xmlns:presentation:1.0"
        """;

    static string Sheet(string xml) => OfficeText.Spreadsheet(new StringReader(xml), 1_000_000);
    static string Draw(string xml, string label = "Page") => OfficeText.Drawing(new StringReader(xml), label, 1_000_000);

    [Fact]
    public void Spreadsheet_rows_become_csv_lines_for_every_sheet()
    {
        var xml = $"""
            <office:document {Ns}><office:body><office:spreadsheet>
             <table:table table:name="Budget">
              <table:table-row><table:table-cell><text:p>Item</text:p></table:table-cell><table:table-cell><text:p>Note</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell><text:p>Maps</text:p></table:table-cell><table:table-cell><text:p>big, "glossy"</text:p></table:table-cell><table:table-cell table:number-columns-repeated="1020"/></table:table-row>
              <table:table-row table:number-rows-repeated="2"><table:table-cell table:number-columns-repeated="3"/></table:table-row>
              <table:table-row><table:table-cell table:number-columns-repeated="2"/><table:table-cell><text:p>a</text:p><text:p>b</text:p></table:table-cell></table:table-row>
              <table:table-row><table:covered-table-cell><text:p>merged</text:p></table:covered-table-cell></table:table-row>
              <table:table-row table:number-rows-repeated="1048570"><table:table-cell table:number-columns-repeated="1024"/></table:table-row>
             </table:table>
             <table:table table:name="Empty"/>
            </office:spreadsheet></office:body></office:document>
            """;
        Assert.Equal("[Budget]\nItem,Note\nMaps,\"big, \"\"glossy\"\"\"\n\n\n,,a b\nmerged\n[Empty]\n", Sheet(xml));
    }

    [Fact]
    public void Long_runs_of_repeated_rows_are_summarized()
    {
        var xml = $"""
            <office:document {Ns}><office:body><office:spreadsheet><table:table table:name="S">
             <table:table-row><table:table-cell><text:p>x</text:p></table:table-cell></table:table-row>
             <table:table-row table:number-rows-repeated="5000"><table:table-cell/></table:table-row>
             <table:table-row table:number-rows-repeated="3000"><table:table-cell><text:p>same</text:p></table:table-cell></table:table-row>
            </table:table></office:spreadsheet></office:body></office:document>
            """;
        Assert.Equal("[S]\nx\n(5,000 empty rows)\nsame\n(2,999 identical rows)\n", Sheet(xml));
    }

    [Fact]
    public void Pdf_text_boxes_are_read_top_to_bottom_left_to_right()
    {
        // LibreOffice may list boxes in any order; a line can arrive in fragments.
        var xml = $"""
            <office:document {Ns}>
             <office:master-styles><style:master-page><draw:frame svg:x="1cm" svg:y="0.5cm" svg:width="2cm" svg:height="0.4cm"><draw:text-box><text:p>Header on every page</text:p></draw:text-box></draw:frame></style:master-page></office:master-styles>
             <office:body><office:drawing>
              <draw:page draw:name="page1">
               <draw:frame svg:x="2cm" svg:y="5cm" svg:width="3cm" svg:height="0.4cm"><draw:text-box><text:p>last line</text:p></draw:text-box></draw:frame>
               <draw:frame svg:x="4.03cm" svg:y="3cm" svg:width="1cm" svg:height="0.4cm"><draw:text-box><text:p>off</text:p></draw:text-box></draw:frame>
               <draw:frame svg:x="2cm" svg:y="3.02cm" svg:width="2cm" svg:height="0.4cm"><draw:text-box><text:p>Kick</text:p></draw:text-box></draw:frame>
               <draw:frame svg:x="6cm" svg:y="3cm" svg:width="2cm" svg:height="0.4cm"><draw:text-box><text:p>Monday</text:p></draw:text-box></draw:frame>
               <draw:frame svg:x="2cm" svg:y="1in" svg:width="5cm" svg:height="12pt"><draw:text-box><text:p>Title<text:s text:c="2"/>here</text:p></draw:text-box></draw:frame>
              </draw:page>
              <draw:page draw:name="page2"/>
             </office:drawing></office:body></office:document>
            """;
        Assert.Equal("[Page 1]\nTitle  here\nKickoff Monday\nlast line\n[Page 2]\n", Draw(xml));
    }

    [Fact]
    public void Slides_keep_text_box_paragraphs_and_skip_speaker_notes()
    {
        var xml = $"""
            <office:document {Ns}><office:body><office:presentation>
             <draw:page draw:name="s1">
              <draw:frame svg:x="1cm" svg:y="1cm" svg:width="20cm" svg:height="2cm"><draw:text-box><text:p>Agenda</text:p></draw:text-box></draw:frame>
              <draw:frame svg:x="1cm" svg:y="4cm" svg:width="20cm" svg:height="8cm"><draw:text-box><text:list><text:list-item><text:p>One</text:p></text:list-item><text:list-item><text:p>Two<text:note><text:note-body><text:p>footnote</text:p></text:note-body></text:note></text:p></text:list-item></text:list></draw:text-box></draw:frame>
              <presentation:notes><draw:frame svg:x="1cm" svg:y="1cm" svg:width="5cm" svg:height="5cm"><draw:text-box><text:p>Say hello</text:p></draw:text-box></draw:frame></presentation:notes>
             </draw:page>
             <draw:page draw:name="s2"><draw:custom-shape svg:x="0cm" svg:y="0cm" svg:width="1cm" svg:height="1cm"><text:p>Thanks</text:p></draw:custom-shape></draw:page>
            </office:presentation></office:body></office:document>
            """;
        Assert.Equal("[Slide 1]\nAgenda\nOne\nTwo\n[Slide 2]\nThanks\n", Draw(xml, "Slide"));
    }

    [Fact]
    public void Doctype_is_refused_and_output_is_capped()
    {
        var evil = """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///c:/windows/win.ini">]><x>&e;</x>""";
        Assert.Throws<XmlException>(() => Sheet(evil));
        var big = $"""
            <office:document {Ns}><office:body><office:spreadsheet><table:table table:name="S">
             <table:table-row table:number-rows-repeated="900"><table:table-cell><text:p>{new string('x', 100)}</text:p></table:table-cell></table:table-row>
            </table:table></office:spreadsheet></office:body></office:document>
            """;
        Assert.Throws<OfficeText.TooLargeException>(() => OfficeText.Spreadsheet(new StringReader(big), 10_000));
    }

    [Theory]
    [InlineData("2.54cm", 2.54)]
    [InlineData("10mm", 1.0)]
    [InlineData("1in", 2.54)]
    [InlineData("72pt", 2.54)]
    [InlineData("", 0)]
    [InlineData("junk", 0)]
    public void Lengths_convert_to_cm(string s, double cm) => Assert.Equal(cm, OfficeText.Length(s), 6);
}
