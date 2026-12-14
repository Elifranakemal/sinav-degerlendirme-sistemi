using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Sds.Api.Services;

/// <summary>Bölüm: Header boşsa iki sütunlu bilgi tablosu, doluysa başlıklı tablo; Note tablonun altına yazı.</summary>
/// <summary>Chart verilirse tablonun üstünde sütun grafiği çizilir (PDF/Word); Rows boşsa yalnız grafik.</summary>
public record ReportSection(string? Heading, string[] Header, List<string[]> Rows, string? Note = null, ReportChart? Chart = null);

/// <summary>Sütun grafiği verisi. Values null = ölçülmedi. Target verilirse altındaki çubuklar kırmızı.</summary>
public record ReportChart(string[] Labels, decimal?[] Values, decimal Max = 100, int? Target = null);

/// <summary>Arayüzle aynı renkler (frontend/src/index.css @theme): Selçuk sarısı vurgu, koyu mürekkep, gri çizgiler.</summary>
public static class ReportStyle
{
    public const string AppName = "Sınav Başarısı Analiz ve Değerlendirme Sistemi";
    public const string Brand = "#ffd600";
    public const string BrandDark = "#f5c400";
    public const string Soft = "#fffbe6";
    public const string Ink = "#1f2937";
    public const string Muted = "#6b7280";
    public const string Line = "#e5e7eb";
    public const string Head = "#f3f4f6";
    public const string Zebra = "#fafafa";
    public const string Good = "#15803d";
    public const string Bad = "#dc2626";

    /// <summary>Durum hücreleri (Sağlandı / Geçti yeşil, Sağlanmadı / Kaldı kırmızı); diğerleri null.</summary>
    public static string? StatusColor(string v) => v switch
    {
        "Sağlandı" or "Geçti" or "Şartlı geçti" or "Evet" => Good,
        "Sağlanmadı" or "Kaldı" or "Kaldı (işaretli)" or "Hayır" => Bad,
        _ => null,
    };
}

/// <summary>
/// Biçimden bağımsız rapor: tek model, üç çıktı (PDF, Excel, Word). Yeni raporlar yalnız bunu üretir; böylece üst bilgi ve
/// değerler üç biçimde de aynı olur. Üst bilgi <see cref="ReportInfo"/> ile kurulur.
/// </summary>
public record ReportDoc(string Title, List<string[]> Info, List<ReportSection> Sections)
{
    /// <summary>Rapor tarihi Türkiye saatiyle (Docker/sunucu UTC çalışır). shortcut: sabit UTC+3 (Türkiye'de yaz saati yok), başka ülkede kullanılırsa saat dilimi ayarı gerekir.</summary>
    // Türkiye saati; "Utc" etiketi kalırsa tarayıcı JSON'daki "Z" yüzünden bir kez daha +3 ekler.
    public static DateTime Now() => DateTime.SpecifyKind(DateTime.UtcNow.AddHours(3), DateTimeKind.Unspecified);

    public static string F(decimal? d) => d?.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) ?? "-";

    /// <summary>Ortak üst bilgi: yıl, dönem, fakülte, bölüm, ders, öğretim elemanı, sınav türü, rapor tarihi (boş olanlar atlanır).</summary>
    public static List<string[]> ReportInfo(string? year = null, string? season = null, string? faculty = null, string? department = null,
        string? course = null, string? instructor = null, string? examType = null) =>
        new (string, string?)[]
        {
            ("Akademik yıl", year), ("Dönem", season), ("Fakülte", faculty), ("Bölüm", department), ("Ders", course),
            ("Öğretim elemanı", instructor), ("Sınav türü", examType), ("Rapor tarihi", Now().ToString("dd.MM.yyyy HH:mm")),
        }.Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => new[] { x.Item1, x.Item2! }).ToList();

    public const string PdfType = "application/pdf";
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>"pdf" | "xlsx" | "docx" → (bayt, içerik türü).</summary>
    public (byte[] Data, string ContentType) Render(string format) => format switch
    {
        "pdf" => (ToPdf(), PdfType),
        "xlsx" => (ToExcel(), XlsxType),
        "docx" => (ToWord(), DocxType),
        _ => throw AppException.BadRequest("Biçim pdf, xlsx ya da docx olmalıdır."),
    };

    /// <summary>Tablo satırlarında sayılar Excel'de sayı olarak yazılır (sıralanır, toplanır); numara gibi uzun ya da sıfırla başlayan değerler metin kalır.</summary>
    static void Put(IXLCell cell, string v, bool table)
    {
        if (table && System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?(0|[1-9]\d{0,6})(,\d+)?$")
            && decimal.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
            cell.Value = d;
        else cell.Value = v;
    }

    public byte[] ToExcel()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Rapor");
        ws.ShowGridLines = false;
        var width = Math.Max(4, Sections.Select(s => s.Header.Length).DefaultIfEmpty(0).Max());
        // Başlık bandı: PDF'teki sarı bant.
        ws.Cell(1, 1).Value = Title;
        ws.Range(1, 1, 1, width).Style.Fill.SetBackgroundColor(XLColor.FromHtml(ReportStyle.Brand)).Font.SetBold().Font.SetFontSize(14);
        ws.Row(1).Height = 26;
        ws.Row(1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        var row = 3;
        foreach (var i in Info)
        {
            ws.Cell(row, 1).Value = i[0];
            ws.Cell(row, 2).Value = i[1];
            ws.Cell(row, 1).Style.Font.SetFontColor(XLColor.FromHtml(ReportStyle.Muted));
            ws.Range(row, 1, row, width).Style.Fill.SetBackgroundColor(XLColor.FromHtml(ReportStyle.Soft));
            ws.Cell(row++, 2).Style.Font.Bold = true;
        }
        foreach (var s in Sections)
        {
            row++;
            if (s.Heading is not null)
            {
                ws.Cell(row, 1).Value = s.Heading;
                ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(12).Border.SetLeftBorder(XLBorderStyleValues.Thick).Border.SetLeftBorderColor(XLColor.FromHtml(ReportStyle.Brand));
                row++;
            }
            if (s.Chart is { } ch) row += ExcelChart(ws, row, ch);
            if (s.Header.Length > 0)
            {
                for (var c = 0; c < s.Header.Length; c++) ws.Cell(row, c + 1).Value = s.Header[c];
                ExcelHead(ws.Range(row, 1, row, s.Header.Length));
                row++;
            }
            // Yalnız grafikli bölüm: grafiğin altına verisi de etiket/değer satırı olarak yazılır (sıralanabilsin, kopyalanabilsin).
            var rows = s.Rows.Count == 0 && s.Chart is { } c2 ? c2.Labels.Select((l, i) => new[] { l, F(c2.Values[i]) }).ToList() : s.Rows;
            for (var k = 0; k < rows.Count; k++)
            {
                var r = rows[k];
                for (var c = 0; c < r.Length; c++)
                {
                    Put(ws.Cell(row, c + 1), r[c], s.Header.Length > 0);
                    if (ReportStyle.StatusColor(r[c]) is { } color) ws.Cell(row, c + 1).Style.Font.SetFontColor(XLColor.FromHtml(color)).Font.SetBold();
                }
                var line = ws.Range(row, 1, row, Math.Max(2, s.Header.Length));
                line.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(XLColor.FromHtml(ReportStyle.Line));
                if (s.Header.Length == 0) ws.Cell(row, 1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml(ReportStyle.Soft));
                else if (k % 2 == 1) line.Style.Fill.SetBackgroundColor(XLColor.FromHtml(ReportStyle.Zebra));
                row++;
            }
            if (s.Note is not null) { ws.Cell(row, 1).Value = s.Note; ws.Cell(row++, 1).Style.Font.SetFontColor(XLColor.FromHtml(ReportStyle.Muted)).Font.SetFontSize(9); }
        }
        ws.Columns().AdjustToContents(3, row, 8, 60);
        // A sütunundaki uzun bölüm notları sütunu şişirmesin; not metni boş komşu hücrelere taşar.
        if (ws.Column(1).Width > 28) ws.Column(1).Width = 28;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Tablo başlık satırı: gri zemin, kalın, altında koyu sarı çizgi (PDF/Word ile aynı).</summary>
    internal static void ExcelHead(IXLRange r) => r.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml(ReportStyle.Head))
        .Border.SetBottomBorder(XLBorderStyleValues.Medium).Border.SetBottomBorderColor(XLColor.FromHtml(ReportStyle.BrandDark));

    /// <summary>Grafiği (PDF/Word'deki çizimin PNG'si) hücreye yerleştirir; kapladığı satır sayısını döndürür.</summary>
    internal static int ExcelChart(IXLWorksheet ws, int row, ReportChart ch)
    {
        // PNG 144 dpi; ekranda pt başına 96/72 piksel ile gerçek boyutunda görünür.
        var w = (int)(WordWidth * 96 / 72);
        var h = (int)(ChartHeight(ch) * 96 / 72);
        ws.AddPicture(new MemoryStream(ChartPng(ch))).MoveTo(ws.Cell(row, 1)).WithSize(w, h);
        return (int)Math.Ceiling(h / 20.0) + 1; // varsayılan satır yüksekliği 15 pt = 20 px
    }

    public byte[] ToWord()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body());
            var body = main.Document.Body!;
            body.Append(WordExport.Banner(Title));
            body.Append(WordExport.Table([], Info));
            foreach (var s in Sections)
            {
                if (s.Heading is not null) body.Append(WordExport.P(s.Heading, heading: true));
                if (s.Chart is { } ch) body.Append(WordExport.Chart(main, ch));
                if (s.Rows.Count > 0) body.Append(WordExport.Table(s.Header, s.Rows));
                if (s.Note is not null) body.Append(WordExport.P(s.Note, 16, color: ReportStyle.Muted));
            }
            // A4 yatay (PDF ile aynı): çok sütunlu tablolar sığsın.
            body.Append(new W.SectionProperties(new W.PageSize { Width = 16838U, Height = 11906U, Orient = W.PageOrientationValues.Landscape }, new W.PageMargin { Top = 720, Right = 720U, Bottom = 720, Left = 720U, Header = 360U, Footer = 360U, Gutter = 0U }));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>Word sayfasının yazı alanı genişliği (pt): A4 yatay eksi 2×0,5 inç kenar.</summary>
    internal const float WordWidth = 770;
    const float BarHeight = 110;
    const int PerRow = 30;

    internal static float ChartHeight(ReportChart ch) => (int)Math.Ceiling(ch.Labels.Length / (double)PerRow) * (BarHeight + 22) + (ch.Target is null ? 0 : 16) + 14;

    /// <summary>Grafiği tek sayfalık QuestPDF belgesi olarak PNG'ye çizer; Word'e PDF'tekiyle aynı görünümde gömülür.</summary>
    internal static byte[] ChartPng(ReportChart ch)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(d => d.Page(p =>
        {
            p.Size(new PageSize(WordWidth, ChartHeight(ch)));
            p.Margin(6);
            p.PageColor(Colors.White);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor(ReportStyle.Ink));
            p.Content().Element(c => Chart(c, ch));
        })).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 144 }).First();
    }

    /// <summary>Sütun grafiği: çubuk yüksekliği değer/Max; hedefin altı kırmızı, ölçülmeyen gri. 30'dan fazla çubuk alt satıra geçer.</summary>
    static void Chart(IContainer c, ReportChart ch) => c.Column(col =>
    {
        col.Spacing(6);
        var many = ch.Labels.Length > 20;
        foreach (var chunk in Enumerable.Range(0, ch.Labels.Length).Chunk(PerRow))
            col.Item().Row(row =>
            {
                var gap = many ? 2f : 6f;
                row.Spacing(gap);
                // Sabit çubuk genişliği: az çubuk sayfayı kaplamasın, alt satırlar üsttekiyle hizalı kalsın.
                var n = Math.Min(ch.Labels.Length, PerRow);
                var width = Math.Min(70f, (740f - gap * (n - 1)) / n);
                foreach (var i in chunk)
                {
                    var v = ch.Values[i];
                    var frac = v is null || ch.Max <= 0 ? 0f : (float)Math.Clamp(v.Value / ch.Max, 0, 1);
                    var color = v is null ? ReportStyle.Line : ch.Target is { } t && v < t ? ReportStyle.Bad : ReportStyle.Brand;
                    row.ConstantItem(width).Column(b =>
                    {
                        b.Item().Height(BarHeight).AlignBottom().Column(bar =>
                        {
                            bar.Item().AlignCenter().Text(v is null ? "—" : many ? v.Value.ToString("0") : F(v)).FontSize(many ? 6 : 8).FontColor(ReportStyle.Muted);
                            bar.Item().Height(Math.Max(1f, BarHeight * 0.8f * frac)).Background(color);
                        });
                        b.Item().BorderTop(0.75f).BorderColor(ReportStyle.Ink).PaddingTop(2).AlignCenter().Text(ch.Labels[i]).FontSize(many ? 6 : 8);
                    });
                }
            });
        if (ch.Target is { } target)
            col.Item().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7).FontColor(ReportStyle.Muted));
                t.Span("■ ").FontColor(ReportStyle.Brand); t.Span($"hedef (%{target}) ve üstü    ");
                t.Span("■ ").FontColor(ReportStyle.Bad); t.Span("hedefin altı    ");
                t.Span("■ ").FontColor(ReportStyle.Line); t.Span("ölçülmedi");
            });
    });

    public byte[] ToPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(28);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor(ReportStyle.Ink));
            p.Header().Background(ReportStyle.Brand).PaddingVertical(8).PaddingHorizontal(12).Row(r =>
            {
                r.RelativeItem().Text(Title).FontSize(15).Bold();
                r.AutoItem().AlignMiddle().Text(ReportStyle.AppName).FontSize(8);
            });
            p.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(10);
                // Üst bilgi: sarımsı kart, dört sütunlu etiket/değer ızgarası.
                col.Item().Background(ReportStyle.Soft).Border(0.5f).BorderColor(ReportStyle.BrandDark).Padding(8).Table(t =>
                {
                    t.ColumnsDefinition(c => { for (var i = 0; i < 4; i++) c.RelativeColumn(); });
                    foreach (var i in Info)
                        t.Cell().PaddingVertical(3).PaddingRight(8).Column(x =>
                        {
                            x.Item().Text(i[0]).FontSize(7).FontColor(ReportStyle.Muted);
                            x.Item().Text(i[1]).Bold();
                        });
                });
                foreach (var s in Sections)
                    col.Item().EnsureSpace(90).Column(sc =>
                    {
                        if (s.Heading is not null)
                            sc.Item().PaddingVertical(4).BorderLeft(3).BorderColor(ReportStyle.Brand).PaddingLeft(6).Text(s.Heading).FontSize(12).Bold();
                        if (s.Chart is { } ch) sc.Item().ShowEntire().Border(0.5f).BorderColor(ReportStyle.Line).Padding(8).Element(c => Chart(c, ch));
                        if (s.Rows.Count > 0) sc.Item().PaddingTop(s.Chart is null ? 0 : 6).Element(c => PdfTable(c, s));
                        if (s.Note is not null) sc.Item().PaddingTop(3).Text(s.Note).FontSize(8).FontColor(ReportStyle.Muted);
                    });
            });
            p.Footer().BorderTop(0.5f).BorderColor(ReportStyle.Line).PaddingTop(4).Row(r =>
            {
                r.RelativeItem().Text($"{ReportStyle.AppName} · {Now():dd.MM.yyyy HH:mm}").FontSize(7).FontColor(ReportStyle.Muted);
                r.AutoItem().Text(t => { t.DefaultTextStyle(x => x.FontSize(7).FontColor(ReportStyle.Muted)); t.Span("Sayfa "); t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
            });
        })).GeneratePdf();
    }

    /// <summary>Header boşsa iki sütunlu bilgi tablosu (etiket sütunu sarımsı); doluysa her sayfada tekrarlanan başlık + zebra satırlar.</summary>
    static void PdfTable(IContainer container, ReportSection s)
    {
        var info = s.Header.Length == 0;
        var cols = info ? 2 : s.Header.Length;
        container.Border(0.5f).BorderColor(ReportStyle.Line).Table(t =>
        {
            t.ColumnsDefinition(c => { for (var i = 0; i < cols; i++) { if (info && i == 0) c.ConstantColumn(150); else c.RelativeColumn(); } });
            if (!info)
                t.Header(h => { foreach (var x in s.Header) h.Cell().Background(ReportStyle.Head).BorderBottom(1).BorderColor(ReportStyle.BrandDark).Padding(4).Text(x).Bold(); });
            for (var r = 0; r < s.Rows.Count; r++)
                for (var i = 0; i < cols; i++)
                {
                    var v = i < s.Rows[r].Length ? s.Rows[r][i] : "";
                    var bg = info && i == 0 ? ReportStyle.Soft : r % 2 == 1 ? ReportStyle.Zebra : Colors.White;
                    var text = t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(ReportStyle.Line).Padding(4).Text(v);
                    if (info && i == 0) text.Bold();
                    if (ReportStyle.StatusColor(v) is { } color) text.FontColor(color).SemiBold();
                }
        });
    }
}
