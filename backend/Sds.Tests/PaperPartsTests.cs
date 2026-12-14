using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sds.Api.Services;
using A = DocumentFormat.OpenXml.Drawing;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Sds.Tests;

/// <summary>Word kağıdının yapay zekâ parçalarına çevrilmesi (Kaan, kaan/oc-eslestirme; ağ çağrısı yok).</summary>
public class PaperPartsTests
{
    const string Png1x1 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public void Docx_keeps_images_next_to_their_question_and_restores_auto_numbers()
    {
        var (parts, warnings) = PaperParts.DocxParts(Docx(main =>
        {
            Paragraph Numbered(string text, int level) => new(
                new ParagraphProperties(new NumberingProperties(new NumberingLevelReference { Val = level }, new NumberingId { Val = 1 })),
                new Run(new Text(text)));
            return [Numbered("Aşağıdaki grafiği yorumlayınız.", 0), Picture(main, ImagePartType.Png, Convert.FromBase64String(Png1x1)), Numbered("Alt madde", 1), Numbered("İkinci soru", 0)];
        }));

        Assert.Empty(warnings);
        var kinds = parts.Select(p => p!["inlineData"] is null ? "text" : "image").ToList();
        Assert.Equal(["text", "image", "text"], kinds);

        var first = parts[0]!["text"]!.GetValue<string>();
        Assert.Contains("1. Aşağıdaki grafiği yorumlayınız.", first);
        Assert.Equal("image/png", parts[1]!["inlineData"]!["mimeType"]!.GetValue<string>());
        var second = parts[2]!["text"]!.GetValue<string>();
        Assert.Contains("a) Alt madde", second);
        Assert.Contains("2. İkinci soru", second);
    }

    [Fact]
    public void Docx_native_chart_is_sent_as_its_cached_data_with_series_colors()
    {
        var (parts, warnings) = PaperParts.DocxParts(Docx(main =>
        [
            new Paragraph(new Run(new Text("6) Şekildeki kırmızı eğri neyi gösterir?"))),
            ChartParagraph(main, LineChart(("Seri 1", "E53935", ["0", "2"], ["0", "6,3"]), ("Seri 2", "1E88E5", ["0", "2"], ["10", "3,7"]))),
        ]));

        Assert.Empty(warnings);
        var text = string.Concat(parts.Select(p => p!["text"]?.GetValue<string>()));
        Assert.StartsWith("(Not: Bu Word belgesi metne çevrildi.", text);
        Assert.Contains("[grafik: çizgi; eksenler: t (ms)", text);
        Assert.Contains("seri \"Seri 1\" (kırmızı, #E53935): 0: 0, 2: 6,3", text);
        Assert.Contains("seri \"Seri 2\" (mavi, #1E88E5): 0: 10, 2: 3,7", text);
    }

    [Fact]
    public void Docx_chart_theme_colors_come_from_the_document_theme_and_office_auto_order()
    {
        var (parts, _) = PaperParts.DocxParts(Docx(main =>
        {
            var theme = main.AddNewPart<ThemePart>();
            using (var s = new MemoryStream(Encoding.UTF8.GetBytes("<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Okul\"><a:themeElements><a:clrScheme name=\"Okul\">"
                + "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:accent1><a:srgbClr val=\"2E7D32\"/></a:accent1><a:accent2><a:srgbClr val=\"C00000\"/></a:accent2>"
                + "</a:clrScheme></a:themeElements></a:theme>"))) theme.FeedData(s);
            return [ChartParagraph(main, LineChart(("Gerilim", null, ["0"], ["2"]), ("Akım", "scheme:accent2", ["0"], ["1"])))];
        }));

        var text = string.Concat(parts.Select(p => p!["text"]?.GetValue<string>()));
        Assert.Contains("seri \"Gerilim\" (yeşil, #2E7D32)", text); // biçimsiz 1. seri: Office otomatik sırası → belge temasının accent1'i
        Assert.Contains("seri \"Akım\" (kırmızı, #C00000)", text); // belge temasının accent2'si (Office varsayılanında turuncu olurdu)
    }

    [Fact]
    public void Docx_shape_group_drawn_in_word_is_warned_but_group_with_picture_is_not()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" "
            + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
            + "xmlns:wpg=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\" xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" "
            + "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:v=\"urn:schemas-microsoft-com:vml\"";
        static string Group(string inner) =>
            "<mc:AlternateContent><mc:Choice Requires=\"wpg\"><w:drawing><wp:inline><wp:extent cx=\"1\" cy=\"1\"/><wp:docPr id=\"1\" name=\"Grup\"/><a:graphic>"
            + $"<a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\"><wpg:wgp><wpg:cNvGrpSpPr/><wpg:grpSpPr/>{inner}</wpg:wgp></a:graphicData>"
            + "</a:graphic></wp:inline></w:drawing></mc:Choice><mc:Fallback><w:pict><v:group><v:rect/></v:group></w:pict></mc:Fallback></mc:AlternateContent>";
        const string shape = "<wps:wsp><wps:spPr><a:prstGeom prst=\"rect\"/></wps:spPr><wps:bodyPr/></wps:wsp>";

        var (_, drawn) = PaperParts.DocxParts(Docx(_ => [new Paragraph($"<w:p {ns}><w:r>{Group(shape + shape)}</w:r></w:p>")]));
        Assert.Contains("1 görsel ya da grafik", Assert.Single(drawn));

        var (parts, withPicture) = PaperParts.DocxParts(Docx(main =>
        {
            var img = main.AddImagePart(ImagePartType.Png);
            using (var s = new MemoryStream(Convert.FromBase64String(Png1x1))) img.FeedData(s);
            var pic = $"<pic:pic><pic:nvPicPr><pic:cNvPr id=\"0\" name=\"r\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed=\"{main.GetIdOfPart(img)}\"/></pic:blipFill><pic:spPr/></pic:pic>";
            return [new Paragraph($"<w:p {ns}><w:r>{Group(shape + pic)}</w:r></w:p>")];
        }));
        Assert.Empty(withPicture);
        Assert.Contains(parts, p => p!["inlineData"] is not null);
    }

    [Fact]
    public void Docx_unreadable_chart_or_image_is_marked_and_warned_not_dropped()
    {
        var (parts, warnings) = PaperParts.DocxParts(Docx(main =>
        [
            new Paragraph(new Run(new Text("1) Grafiği yorumlayınız."))),
            ChartParagraph(main, "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart><c:plotArea><c:layout/></c:plotArea></c:chart></c:chartSpace>"),
            Picture(main, ImagePartType.Gif, Encoding.ASCII.GetBytes("GIF89a")),
        ]));

        var text = string.Concat(parts.Select(p => p!["text"]?.GetValue<string>()));
        Assert.Equal(2, text.Split("[görsel: okunamadı]").Length - 1);
        Assert.Contains("2 görsel ya da grafik", Assert.Single(warnings));
    }

    [Fact]
    public void Docx_highlighted_bold_or_underlined_runs_are_tagged()
    {
        Run R(string t, params OpenXmlElement[] props) => props.Length == 0 ? new Run(new Text(t) { Space = SpaceProcessingModeValues.Preserve })
            : new Run(new RunProperties(props), new Text(t) { Space = SpaceProcessingModeValues.Preserve });
        var (parts, _) = PaperParts.DocxParts(Docx(_ =>
        [
            new Paragraph(R("A) A+B+C")),
            new Paragraph(R("B) "), R("AB", new Highlight { Val = HighlightColorValues.Yellow }), R("+C", new Highlight { Val = HighlightColorValues.Yellow })),
            new Paragraph(R("C) "), R("A(B+C)", new Bold())),
            new Paragraph(R("D) "), R("ABC", new Underline { Val = UnderlineValues.Single })),
            new Paragraph(R("E) "), R("A+BC", new Bold { Val = false }, new Highlight { Val = HighlightColorValues.None })),
        ]));

        var text = string.Concat(parts.Select(p => p!["text"]?.GetValue<string>()));
        Assert.Contains("(Not: Bu Word belgesi metne çevrildi.", text);
        Assert.Contains("A) A+B+C\n", text);
        Assert.Contains("B) [işaretli]AB+C[/işaretli]\n", text);
        Assert.Contains("C) [işaretli]A(B+C)[/işaretli]\n", text);
        Assert.Contains("D) [işaretli]ABC[/işaretli]\n", text);
        Assert.Contains("E) A+BC\n", text);
    }

    /// <summary>Gövdesi verilen paragraflardan oluşan Word belgesi (diğer testler de kullanır).</summary>
    internal static byte[] Docx(Func<MainDocumentPart, OpenXmlElement[]> body)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(body(main)));
        }
        return ms.ToArray();
    }

    internal static Paragraph Picture(MainDocumentPart main, PartTypeInfo type, byte[] data)
    {
        var img = main.AddImagePart(type);
        using (var s = new MemoryStream(data)) img.FeedData(s);
        return new Paragraph(new Run(new Drawing(new DW.Inline(new A.Graphic(new A.GraphicData(
            new Pic.Picture(new Pic.BlipFill(new A.Blip { Embed = main.GetIdOfPart(img) })))
        { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })))));
    }

    static Paragraph ChartParagraph(MainDocumentPart main, string chartXml)
    {
        var part = main.AddNewPart<ChartPart>();
        using (var s = new MemoryStream(Encoding.UTF8.GetBytes(chartXml))) part.FeedData(s);
        return new Paragraph(new Run(new Drawing(new DW.Inline(new A.Graphic(new A.GraphicData(
            new C.ChartReference { Id = main.GetIdOfPart(part) })
        { Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart" })))));
    }

    /// <summary>Excel'in Word'e yazdığı biçimde (önbellekli strRef/numRef) çizgi grafiği.</summary>
    static string LineChart(params (string Name, string? Color, string[] Cats, string[] Vals)[] series)
    {
        static string Pts(string[] v) => $"<c:ptCount val=\"{v.Length}\"/>" + string.Concat(v.Select((x, i) => $"<c:pt idx=\"{i}\"><c:v>{x}</c:v></c:pt>"));
        var ser = string.Concat(series.Select((s, i) =>
            $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>Sayfa1!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{s.Name}</c:v></c:pt></c:strCache></c:strRef></c:tx>"
            + (s.Color switch
            {
                null => "",
                var c when c.StartsWith("scheme:") => $"<c:spPr><a:ln><a:solidFill><a:schemeClr val=\"{c[7..]}\"/></a:solidFill></a:ln></c:spPr>",
                var c => $"<c:spPr><a:ln><a:solidFill><a:srgbClr val=\"{c}\"/></a:solidFill></a:ln></c:spPr>",
            })
            + $"<c:cat><c:strRef><c:f>Sayfa1!$A$2:$A$3</c:f><c:strCache>{Pts(s.Cats)}</c:strCache></c:strRef></c:cat>"
            + $"<c:val><c:numRef><c:f>Sayfa1!$B$2:$B$3</c:f><c:numCache>{Pts(s.Vals)}</c:numCache></c:numRef></c:val></c:ser>"));
        return "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><c:chart><c:plotArea><c:layout/>"
            + $"<c:lineChart><c:grouping val=\"standard\"/>{ser}<c:axId val=\"1\"/><c:axId val=\"2\"/></c:lineChart>"
            + "<c:catAx><c:axId val=\"1\"/><c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>t (ms)</a:t></a:r></a:p></c:rich></c:tx></c:title><c:crossAx val=\"2\"/></c:catAx>"
            + "<c:valAx><c:axId val=\"2\"/><c:crossAx val=\"1\"/></c:valAx></c:plotArea></c:chart></c:chartSpace>";
    }
}
