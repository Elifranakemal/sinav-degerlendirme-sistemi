using System.Text;
using System.Text.Json.Nodes;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Chart = DocumentFormat.OpenXml.Drawing.Charts;
using Draw = DocumentFormat.OpenXml.Drawing;
using MathText = DocumentFormat.OpenXml.Math.Text;
using Vml = DocumentFormat.OpenXml.Vml;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace Sds.Api.Services;

/// <summary>
/// Sınav kağıdını Gemini istek parçalarına çevirir (Kaan, kaan/oc-eslestirme). PDF ve görsel olduğu gibi gider; .docx'te metin,
/// denklem ve gömülü görseller belgedeki sırasıyla iç içe gönderilir ki şekil ait olduğu sorunun yanında kalsın.
/// Word'ün kendi grafikleri (Ekle > Grafik) görüntü olmadığından önbellekteki verileriyle metne çevrilir;
/// fosforlu/kalın/altı çizili metin [işaretli]…[/işaretli] ile sarılır (cevap anahtarı çoğu zaman böyle verilir).
/// </summary>
public static class PaperParts
{
    /// <summary>Satır içi gönderimde base64 öncesi üst sınır; üstü Files API gerektirir.</summary>
    const int MaxInlineBytes = 15 * 1024 * 1024;
    static readonly HashSet<string> GeminiImageTypes = ["image/png", "image/jpeg", "image/webp", "image/heic", "image/heif"];

    public static (List<JsonNode> Parts, List<string> Warnings) For(string contentType, byte[] data)
    {
        if (data.Length > MaxInlineBytes)
            throw AppException.BadRequest("Sınav kağıdı yapay zeka için çok büyük (15 MB üstü). Görselleri sıkıştırıp ya da PDF'i küçültüp yeniden yükleyin.");
        return contentType switch
        {
            "application/pdf" or "image/png" or "image/jpeg" => ([Inline(contentType, data)], []),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => DocxParts(data),
            _ => throw AppException.BadRequest("Bu doküman biçimi yapay zekayla okunamıyor (eski .doc). Sınav kağıdını PDF ya da DOCX olarak yükleyin."),
        };
    }

    static JsonObject Inline(string mime, byte[] data) =>
        new() { ["inlineData"] = new JsonObject { ["mimeType"] = mime, ["data"] = Convert.ToBase64String(data) } };

    static JsonObject TextPart(string text) => new() { ["text"] = text };

    /// <summary>
    /// Word belgesini sırayla gezer: paragraf metni, denklem metni ve gömülü görseller belgedeki yerlerinde kalır.
    /// Otomatik numaralı paragraflara (Word listeleri) numara yeniden yazılır; metinde görünmedikleri için model soruları sayabilsin.
    /// </summary>
    internal static (List<JsonNode> Parts, List<string> Warnings) DocxParts(byte[] data)
    {
        var parts = new List<JsonNode>();
        var warnings = new List<string>();
        var text = new StringBuilder();
        var imageBytes = 0;
        void Flush()
        {
            if (text.ToString().Trim().Length > 0) parts.Add(TextPart(text.ToString()));
            text.Clear();
        }

        try
        {
            using var ms = new MemoryStream(data);
            using var word = WordprocessingDocument.Open(ms, false);
            var main = word.MainDocumentPart;
            var body = main?.Document.Body ?? throw AppException.BadRequest("Word dosyasında içerik bulunamadı.");
            var counters = new Dictionary<(int Num, int Level), int>();
            var skipped = 0;
            var marked = false;
            var annotated = false;
            var theme = ThemeColors(main!);

            foreach (var p in body.Descendants<Word.Paragraph>())
            {
                var numPr = p.ParagraphProperties?.NumberingProperties;
                if (numPr?.NumberingId?.Val?.Value is int num && num != 0)
                {
                    var level = numPr.NumberingLevelReference?.Val?.Value ?? 0;
                    var n = counters[(num, level)] = counters.GetValueOrDefault((num, level)) + 1;
                    foreach (var deeper in counters.Keys.Where(k => k.Num == num && k.Level > level).ToList()) counters.Remove(deeper);
                    text.Append(level switch { 0 => $"{n}. ", 1 => $"{(char)('a' + (n - 1) % 26)}) ", _ => "- " });
                }

                var seen = new HashSet<string>();
                foreach (var el in p.Descendants())
                {
                    switch (el)
                    {
                        case Word.Text t:
                            var isMarked = IsMarked(t.Parent as Word.Run);
                            if (isMarked != marked) text.Append(isMarked ? "[işaretli]" : "[/işaretli]");
                            annotated |= isMarked;
                            marked = isMarked;
                            text.Append(t.Text);
                            break;
                        case MathText mt: text.Append(mt.Text); break;
                        case Word.TabChar: text.Append('\t'); break;
                        case Word.Break: text.Append('\n'); break;
                        case Draw.Blip { Embed.Value: { } rid } when seen.Add(rid): AddImage(rid); break;
                        case Vml.ImageData { RelationshipId.Value: { } rid } when seen.Add(rid): AddImage(rid); break;
                        case Chart.ChartReference { Id.Value: { } rid } when seen.Add(rid):
                            var chart = main!.GetPartById(rid) is ChartPart cp ? ChartText(cp, theme) : null;
                            if (chart is null) Unreadable();
                            else { text.Append('\n').Append(chart).Append('\n'); annotated = true; }
                            break;
                        // Yeni grafik türleri (histogram, şelale...) ve SmartArt: önbellekte okunabilir veri yok.
                        case Draw.GraphicData { Uri.Value: { } uri } when uri.Contains("chartex") || uri.EndsWith("/diagram"): Unreadable(); break;
                        // Word şekilleriyle çizilmiş grup/kanvas (devre, akış şeması): görüntüsü yok; içinde resim varsa o zaten gider.
                        case Draw.GraphicData { Uri.Value: { } uri } gd when (uri.EndsWith("wordprocessingGroup") || uri.EndsWith("wordprocessingCanvas")) && !gd.Descendants<Draw.Blip>().Any():
                            Unreadable();
                            break;
                    }
                }
                if (marked) text.Append("[/işaretli]");
                marked = false;
                text.Append('\n');

                void Unreadable()
                {
                    text.Append(" [görsel: okunamadı] ");
                    skipped++;
                }

                void AddImage(string rid)
                {
                    if (main!.GetPartById(rid) is not ImagePart img) return;
                    using var s = img.GetStream();
                    using var buf = new MemoryStream();
                    s.CopyTo(buf);
                    imageBytes += (int)buf.Length;
                    if (!GeminiImageTypes.Contains(img.ContentType) || imageBytes > MaxInlineBytes)
                    {
                        Unreadable();
                        return;
                    }
                    Flush();
                    parts.Add(Inline(img.ContentType, buf.ToArray()));
                }
            }
            Flush();
            if (annotated)
                parts.Insert(0, TextPart("(Not: Bu Word belgesi metne çevrildi. [işaretli]…[/işaretli] arası belgede fosforlu, kalın ya da altı çizili; [grafik: …] Word'ün kendi grafiğinin verisidir.)"));
            if (skipped > 0)
                warnings.Add($"Word dosyasındaki {skipped} görsel ya da grafik yapay zekaya gönderilemedi (desteklenmeyen biçim, okunamayan grafik ya da çok büyük). Görselli sorular için kağıdı PDF olarak yüklemek daha güvenilirdir.");
        }
        catch (Exception ex) when (ex is not AppException)
        {
            throw AppException.BadRequest("Word dosyası açılamadı; kağıdı PDF olarak yükleyin.");
        }
        if (parts.Count == 0) throw AppException.BadRequest("Word dosyasında okunabilir içerik bulunamadı; kağıdı PDF olarak yükleyin.");
        return (parts, warnings);
    }

    /// <summary>Koşu kendi biçimiyle fosforlu, gölgeli, kalın ya da altı çizili mi (stil üzerinden gelen biçim sayılmaz).</summary>
    static bool IsMarked(Word.Run? run)
    {
        var rp = run?.RunProperties;
        if (rp is null) return false;
        var highlight = rp.Highlight?.Val is { } h && h.Value != Word.HighlightColorValues.None;
        var shaded = rp.Shading?.Fill?.Value is { } fill && !fill.Equals("auto", StringComparison.OrdinalIgnoreCase) && !fill.Equals("FFFFFF", StringComparison.OrdinalIgnoreCase);
        var bold = rp.Bold is { } b && (b.Val is null || b.Val.Value);
        var underline = rp.Underline?.Val is { } u && u.Value != Word.UnderlineValues.None;
        return highlight || shaded || bold || underline;
    }

    /// <summary>
    /// Word grafiğini önbellekteki verisinden metne çevirir: tür, başlık, eksen başlıkları, her seri için ad, renk ve "kategori: değer" çiftleri.
    /// Seri bulunamazsa null (okunamadı).
    /// </summary>
    internal static string? ChartText(ChartPart part, IReadOnlyDictionary<string, string>? theme = null)
    {
        try
        {
            var space = part.ChartSpace;
            var plot = space?.Descendants<Chart.PlotArea>().FirstOrDefault();
            if (plot is null) return null;
            static string Texts(OpenXmlElement? e) => e is null ? "" : string.Concat(e.Descendants<Draw.Text>().Select(t => t.Text)).Trim();
            static List<string> Values(OpenXmlElement ser, params string[] names) =>
                ser.Elements().FirstOrDefault(e => names.Contains(e.LocalName))?.Descendants().Where(e => e.LocalName == "v").Select(e => e.InnerText.Trim()).ToList() ?? [];

            var sb = new StringBuilder();
            foreach (var chart in plot.ChildElements.Where(e => e.LocalName.EndsWith("Chart")))
            {
                var series = chart.Elements().Where(e => e.LocalName == "ser").ToList();
                if (series.Count == 0) continue;
                sb.Append($"[grafik: {ChartKind(chart.LocalName)}");
                var title = Texts(space!.Descendants<Chart.Chart>().FirstOrDefault()?.GetFirstChild<Chart.Title>());
                if (title.Length > 0) sb.Append($"; başlık \"{title}\"");
                var axes = plot.ChildElements.Where(e => e.LocalName.EndsWith("Ax")).Select(a => Texts(a.GetFirstChild<Chart.Title>())).Where(t => t.Length > 0).ToList();
                if (axes.Count > 0) sb.Append($"; eksenler: {string.Join(", ", axes)}");
                for (var i = 0; i < series.Count; i++)
                {
                    var ser = series[i];
                    var name = Values(ser, "tx").FirstOrDefault() ?? $"Seri {i + 1}";
                    var color = ColorName(ser.GetFirstChild<Chart.ChartShapeProperties>(), i, theme ?? OfficeTheme);
                    var cats = Values(ser, "cat", "xVal");
                    var vals = Values(ser, "val", "yVal");
                    // shortcut: ilk 60 nokta gönderilir; çok noktalı grafikte seyreltme gerekirse burada.
                    var pts = vals.Take(60).Select((v, k) => k < cats.Count ? $"{cats[k]}: {v}" : v);
                    sb.Append($"; seri \"{name}\"{(color is null ? "" : $" ({color})")}: {string.Join(", ", pts)}{(vals.Count > 60 ? $" … ({vals.Count} nokta)" : "")}");
                }
                sb.Append(']');
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
        catch (Exception) { return null; }
    }

    static string ChartKind(string localName) => localName.Replace("3D", "") switch
    {
        "lineChart" => "çizgi",
        "barChart" => "çubuk",
        "pieChart" or "doughnutChart" or "ofPieChart" => "pasta",
        "scatterChart" => "dağılım (x-y)",
        "areaChart" => "alan",
        "radarChart" => "radar",
        "bubbleChart" => "kabarcık",
        "stockChart" => "borsa",
        "surfaceChart" => "yüzey",
        var other => other,
    };

    /// <summary>Office varsayılan teması; belgede tema yoksa tema renkleri buna göre çözülür.</summary>
    static readonly Dictionary<string, string> OfficeTheme = new()
    {
        ["accent1"] = "4472C4", ["accent2"] = "ED7D31", ["accent3"] = "A5A5A5", ["accent4"] = "FFC000", ["accent5"] = "5B9BD5", ["accent6"] = "70AD47",
        ["dk1"] = "000000", ["lt1"] = "FFFFFF", ["tx1"] = "000000", ["bg1"] = "FFFFFF",
    };

    /// <summary>Belge temasının renkleri (accent1 → 4472C4 ...); tema yoksa boş.</summary>
    static Dictionary<string, string> ThemeColors(MainDocumentPart main)
    {
        var scheme = main.ThemePart?.Theme?.ThemeElements?.ColorScheme;
        var colors = new Dictionary<string, string>();
        foreach (var c in scheme?.ChildElements ?? Enumerable.Empty<OpenXmlElement>())
            if ((c.Descendants<Draw.RgbColorModelHex>().FirstOrDefault()?.Val?.Value ?? c.Descendants<Draw.SystemColor>().FirstOrDefault()?.LastColor?.Value) is { } hex)
                colors[c.LocalName] = hex;
        if (colors.TryGetValue("dk1", out var dk)) colors["tx1"] = dk;
        if (colors.TryGetValue("lt1", out var lt)) colors["bg1"] = lt;
        return colors;
    }

    /// <summary>
    /// Serinin çizgi/dolgu rengi Türkçe adıyla. Tema rengi belgenin temasından (yoksa Office varsayılanından) çözülür;
    /// biçimi hiç yazılmamış seri Office'in otomatik sırasıyla (accent1, accent2...) boyanır.
    /// </summary>
    static string? ColorName(OpenXmlElement? shape, int index, IReadOnlyDictionary<string, string> theme)
    {
        var hex = shape?.Descendants<Draw.RgbColorModelHex>().FirstOrDefault()?.Val?.Value;
        if (hex is null)
        {
            var scheme = shape is null ? $"accent{index % 6 + 1}" : shape.Descendants<Draw.SchemeColor>().FirstOrDefault()?.Val?.InnerText;
            if (scheme is null) return null;
            hex = theme.GetValueOrDefault(scheme) ?? OfficeTheme.GetValueOrDefault(scheme);
        }
        // shortcut: lumMod/lumOff gibi ton ayarları yok sayılır; renk adı için ana renk yeter.
        if (hex is { Length: 6 })
        {
            var (r, g, b) = (Convert.ToInt32(hex[..2], 16) / 255.0, Convert.ToInt32(hex[2..4], 16) / 255.0, Convert.ToInt32(hex[4..], 16) / 255.0);
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            string name;
            if (max - min < 0.15) name = max < 0.25 ? "siyah" : max > 0.85 ? "beyaz" : "gri";
            else
            {
                var hue = max == r ? 60 * ((g - b) / (max - min)) : max == g ? 60 * (2 + (b - r) / (max - min)) : 60 * (4 + (r - g) / (max - min));
                if (hue < 0) hue += 360;
                name = hue switch { < 15 => "kırmızı", < 40 => "turuncu", < 70 => "sarı", < 165 => "yeşil", < 200 => "turkuaz", < 255 => "mavi", < 290 => "mor", < 340 => "pembe", _ => "kırmızı" };
            }
            return $"{name}, #{hex}";
        }
        return null;
    }
}
