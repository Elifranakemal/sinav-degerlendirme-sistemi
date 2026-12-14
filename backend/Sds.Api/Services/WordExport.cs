using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Sds.Api.Dtos;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Sds.Api.Services;

/// <summary>Sınav raporunu Word (.docx) olarak üretir; değerler ekrandaki ve Excel'deki rapordan gelir (aynı <see cref="ExamReportDto"/>).</summary>
public static class WordExport
{
    static string Hex(string c) => c.TrimStart('#');

    static W.RunProperties Font(int size, bool bold = false, string? color = null)
    {
        // Şema sırası: rFonts, b, color, sz.
        var props = new W.RunProperties(new W.RunFonts { Ascii = "Segoe UI", HighAnsi = "Segoe UI", ComplexScript = "Segoe UI" });
        if (bold) props.Append(new W.Bold());
        props.Append(new W.Color { Val = Hex(color ?? ReportStyle.Ink) }, new W.FontSize { Val = size.ToString() });
        return props;
    }

    static W.Run Run(string text, int size, bool bold = false, string? color = null) =>
        new(Font(size, bold, color), new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });

    /// <summary>Başlık (heading) solda sarı çizgiyle, arayüzdeki kart başlıkları gibi.</summary>
    internal static W.Paragraph P(string text, int size = 22, bool heading = false, string? color = null)
    {
        var pp = new W.ParagraphProperties();
        if (heading) pp.Append(new W.KeepNext()); // başlık sayfa sonunda grafiğinden/tablosundan ayrı kalmasın
        if (heading) pp.Append(new W.ParagraphBorders(new W.LeftBorder { Val = W.BorderValues.Single, Size = 24, Space = 6, Color = Hex(ReportStyle.Brand) }));
        pp.Append(new W.SpacingBetweenLines { Before = heading ? "280" : "40", After = "100" });
        return new W.Paragraph(pp, Run(text, heading ? 26 : size, heading, color));
    }

    /// <summary>Raporun en üstündeki sarı bant: başlık + sistem adı.</summary>
    internal static W.Paragraph Banner(string title)
    {
        W.BorderType B<T>() where T : W.BorderType, new() => new T { Val = W.BorderValues.Single, Size = 4, Space = 6, Color = Hex(ReportStyle.Brand) };
        return new W.Paragraph(
            new W.ParagraphProperties(
                new W.ParagraphBorders(B<W.TopBorder>(), B<W.LeftBorder>(), B<W.BottomBorder>(), B<W.RightBorder>()),
                new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = Hex(ReportStyle.Brand), Color = "auto" },
                new W.SpacingBetweenLines { After = "200" }),
            Run(title, 32, bold: true), new W.Run(new W.Break()), Run(ReportStyle.AppName, 16));
    }

    static W.TableCell Cell(string text, bool bold, string? fill = null, bool head = false)
    {
        var tcp = new W.TableCellProperties(); // şema sırası: tcBorders, shd
        if (head) tcp.Append(new W.TableCellBorders(new W.BottomBorder { Val = W.BorderValues.Single, Size = 8, Color = Hex(ReportStyle.BrandDark) }));
        if (fill is not null) tcp.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = Hex(fill), Color = "auto" });
        var status = ReportStyle.StatusColor(text);
        return new W.TableCell(tcp, new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { Before = "0", After = "0" }),
            Run(text, 18, bold || status is not null, status)));
    }

    /// <summary>header boşsa iki sütunlu bilgi tablosu (etiket sütunu sarımsı, kalın); doluysa gri başlık satırı (her sayfada tekrar) + zebra satırlar.</summary>
    internal static W.Table Table(string[] header, IEnumerable<string[]> rows)
    {
        var line = Hex(ReportStyle.Line);
        var t = new W.Table(new W.TableProperties(new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct }, new W.TableBorders(
            new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = line }, new W.LeftBorder { Val = W.BorderValues.Single, Size = 4, Color = line },
            new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = line }, new W.RightBorder { Val = W.BorderValues.Single, Size = 4, Color = line },
            new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = line }, new W.InsideVerticalBorder { Val = W.BorderValues.Nil }),
            new W.TableCellMarginDefault(new W.TopMargin { Width = "60", Type = W.TableWidthUnitValues.Dxa }, new W.TableCellLeftMargin { Width = 100, Type = W.TableWidthValues.Dxa },
                new W.BottomMargin { Width = "60", Type = W.TableWidthUnitValues.Dxa }, new W.TableCellRightMargin { Width = 100, Type = W.TableWidthValues.Dxa })));
        var info = header.Length == 0;
        var list = rows.ToList();
        var cols = info ? 2 : header.Length;
        // Bilgi tablosu: dar etiket sütunu (sabit düzen); veri tabloları içeriğe göre otomatik.
        if (info) t.GetFirstChild<W.TableProperties>()!.InsertAfter(new W.TableLayout { Type = W.TableLayoutValues.Fixed }, t.GetFirstChild<W.TableProperties>()!.GetFirstChild<W.TableBorders>());
        t.Append(info
            ? new W.TableGrid(new W.GridColumn { Width = "3400" }, new W.GridColumn { Width = "11998" })
            : new W.TableGrid(Enumerable.Range(0, cols).Select(_ => new W.GridColumn { Width = (15398 / cols).ToString() })));
        if (!info) t.Append(new W.TableRow([new W.TableRowProperties(new W.TableHeader()), .. header.Select(h => Cell(h, true, ReportStyle.Head, head: true))]));
        var n = 0;
        foreach (var r in list)
        {
            var zebra = n++ % 2 == 1 ? ReportStyle.Zebra : null;
            t.Append(new W.TableRow(r.Select((c, i) => info && i == 0 ? Cell(c, true, ReportStyle.Soft) : Cell(c, false, zebra))));
        }
        return t;
    }

    /// <summary>Rapor grafiği (PDF'tekiyle aynı çizim) satır içi görsel olarak.</summary>
    internal static W.Paragraph Chart(MainDocumentPart main, ReportChart ch) => Image(main, ReportDoc.ChartPng(ch), ReportDoc.WordWidth, ReportDoc.ChartHeight(ch));

    /// <summary>PNG'yi satır içi görsel olarak ekler (genişlik/yükseklik pt).</summary>
    internal static W.Paragraph Image(MainDocumentPart main, byte[] png, float widthPt, float heightPt)
    {
        var part = main.AddImagePart(ImagePartType.Png);
        using (var s = new MemoryStream(png)) part.FeedData(s);
        var rid = main.GetIdOfPart(part);
        long cx = (long)(widthPt * 12700), cy = (long)(heightPt * 12700);
        var id = (uint)main.ImageParts.Count();
        var inline = new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = id, Name = $"Grafik {id}" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new Pic.Picture(
                    new Pic.NonVisualPictureProperties(new Pic.NonVisualDrawingProperties { Id = 0U, Name = $"grafik{id}.png" }, new Pic.NonVisualPictureDrawingProperties()),
                    new Pic.BlipFill(new A.Blip { Embed = rid }, new A.Stretch(new A.FillRectangle())),
                    new Pic.ShapeProperties(new A.Transform2D(new A.Offset { X = 0L, Y = 0L }, new A.Extents { Cx = cx, Cy = cy }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U };
        return new W.Paragraph(new W.ParagraphProperties(new W.KeepNext()), new W.Run(new W.Drawing(inline)));
    }

    static string F(decimal? d) => d?.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) ?? "-";

    public static byte[] ExamReport(ExamReportDto r)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body());
            var body = main.Document.Body!;
            body.Append(Banner($"Sınav Raporu — {r.CourseCode} {r.CourseName}"));

            var info = new List<string[]>();
            if (r.Header is { } h)
                info.AddRange([["Akademik yıl", h.AcademicYear], ["Dönem", h.Season], ["Fakülte", h.Faculty], ["Bölüm", h.Department],
                    ["Öğretim elemanı", h.Instructor], ["Rapor tarihi", h.ReportDate.ToString("dd.MM.yyyy HH:mm")]]);
            info.AddRange([["Ders", $"{r.CourseCode} - {r.CourseName}"], ["Sınav", ExcelExport.ExamTypeName(r.Type)], ["Kitapçıklar", string.Join(", ", r.Booklets)],
                ["Maksimum puan", F(r.MaxScore)], ["Kayıtlı / giren", $"{r.EnrolledCount} / {r.AttendedCount}"]]);
            body.Append(Table([], info));

            body.Append(P("Sınıf geneli", heading: true));
            body.Append(Table([], [["Ortalama", F(r.Stats.Mean)], ["Medyan", F(r.Stats.Median)], ["Standart sapma", F(r.Stats.StdDev)],
                ["En düşük / en yüksek", $"{F(r.Stats.Min)} / {F(r.Stats.Max)}"], [$"Başarı oranı (geçme eşiği {r.PassThreshold})", $"%{F(r.PassRate)}"]]));

            if (ReportDocs.DistributionChart(r.Distribution) is { } dist) { body.Append(P("Başarı dağılımı", heading: true)); body.Append(Chart(main, dist)); }

            body.Append(P("Soru bazlı", heading: true));
            if (ReportDocs.QuestionChart(r) is { } qc) body.Append(Chart(main, qc));
            body.Append(Table(["Kitapçık", "Soru", "Puan", "Doğru cevap", "Başarı (%)", "Ayırt edicilik"],
                r.Questions.Select(q => new[] { q.Booklet, q.No.ToString(), F(q.Points), q.CorrectAnswer, F(q.SuccessRate), F(q.Discrimination) })));

            body.Append(P("Öğrenme çıktıları", heading: true));
            if (ReportDocs.OutcomeChart(r.Outcomes.Select(o => (o.OrderNo, o.AchievedRate)), r.OutcomeTarget) is { } oc) body.Append(Chart(main, oc));
            body.Append(Table(["ÖÇ", "Açıklama", "Başarı (%)", $"Sağlayan (%) — hedef %{r.OutcomeTarget}", "Durum"],
                r.Outcomes.Select(o => new[] { $"ÖÇ{o.OrderNo}", o.Description, o.SuccessRate is { } sr ? F(sr) : "Ölçülmedi", F(o.AchievedRate),
                    o.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" } })));

            if (r.Exemplars is { Count: > 0 } ex)
            {
                body.Append(P("Örnek kâğıtlar", heading: true));
                body.Append(Table(["Düzey", "Öğrenci No", "Ad Soyad", "Puan"], ex.Select(x => new[] { x.Level, x.StudentNo, x.FullName, F(x.Score) })));
            }

            body.Append(P("Öğrenciler", heading: true));
            body.Append(r.ExtraLabel is null
                ? Table(["Öğrenci No", "Ad Soyad", "Kitapçık", "Puan"], r.Students.Select(s => new[] { s.StudentNo, s.FullName, s.Booklet, F(s.Score) }))
                : Table(["Öğrenci No", "Ad Soyad", "Kitapçık", "Puan", r.ExtraLabel], r.Students.Select(s => new[] { s.StudentNo, s.FullName, s.Booklet, F(s.Score), s.Extra ?? "" })));

            if (r.Absent is { Count: > 0 } absent)
            {
                body.Append(P("Sınava girmeyenler", heading: true));
                body.Append(Table(["Öğrenci No", "Ad Soyad", "Neden"], absent.Select(a => new[] { a.StudentNo, a.FullName, a.Reason ?? "Belirtilmedi" })));
            }
            main.Document.Save();
        }
        return ms.ToArray();
    }
}
