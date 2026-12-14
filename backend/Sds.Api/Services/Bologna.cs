using System.Net;
using Microsoft.Extensions.Caching.Memory;
using System.Text.RegularExpressions;

namespace Sds.Api.Services;

/// <summary>Bologna bilgi paketindeki bir program (ör. Teknoloji Fakültesi · Bilgisayar Mühendisliği (Lisans)).</summary>
public record BolognaProgram(string Id, string Name, string Faculty, string Level);

/// <summary>Programın ders listesindeki satır; DetailId ders ayrıntısını (saat, AKTS, öğrenme çıktıları) getirmek içindir.</summary>
public record BolognaCourse(string Code, string Name, int Semester, int Ects, bool Elective, string DetailId);

/// <param name="ProgramOutcomes">PÇ no → metin (ÖÇ×PÇ tablosunun satır başlıkları).</param>
/// <param name="ProgramLinks">D.Ö.Ç. no → katkı verdiği PÇ numaraları (tabloda işaretli kutular).</param>
/// <param name="Teachers">"Ders Öğretim Üyeleri" tablosundaki öğretim elemanları (yoksa koordinatör), unvanlı ve büyük harfli: "DR. ÖĞRETİM ÜYESİ SEMA SERVİ".</param>
public record BolognaCourseDetail(int TheoryHours, int PracticeHours, int Ects, List<string> Outcomes,
    Dictionary<int, string>? ProgramOutcomes = null, Dictionary<int, List<int>>? ProgramLinks = null, List<string>? Teachers = null);

/// <summary>Bölümün selcuk.edu.tr akademik personel sayfasındaki kişi: unvan ("Doç. Dr."), ad ("İLKAY ÇINAR") ve kurumsal e-posta.</summary>
/// <param name="Unit">Yalnız personel aramasından gelen kişide: çalıştığı birim ("Fen Fakültesi", "Yabancı Diller Yüksekokulu").</param>
public record StaffMember(string Title, string Name, string Email, string? Unit = null);

/// <summary>Üniversitenin Bologna sitesinden okuma (bologna.selcuk.edu.tr). Testlerde sahtesi kullanılır.</summary>
public interface IBolognaClient
{
    Task<List<BolognaProgram>> ProgramsAsync();
    Task<List<BolognaCourse>> CoursesAsync(string programId);
    Task<BolognaCourseDetail> DetailAsync(string programId, string detailId);
    /// <summary>Programın bölümünün akademik personeli (ad + e-posta); Bologna e-posta vermediği için üniversite sitesinden okunur.</summary>
    Task<List<StaffMember>> StaffAsync(string programId);
    /// <summary>Üniversitenin personel araması (ad → unvan, e-posta, birim): derse başka bölüm ya da fakülteden giren öğretim elemanı için.</summary>
    Task<List<StaffMember>> FindStaffAsync(string name);
}

/// <summary>
/// Bologna sitesi HTML sayfaları döner (API yok): program ağacı, dönem tablolarıyla ders listesi ve ders ayrıntısı penceresi.
/// Sayfa düzeni değişirse ayrıştırıcılar boş liste döner; servis bunu "okunamadı" hatasına çevirir.
/// </summary>
public partial class BolognaClient(HttpClient http, IMemoryCache cache) : IBolognaClient
{
    /// <summary>Sayfalar 30 dk bellekte: önizlemeden sonra aktarım aynı sayfaları yeniden indirmez (site ders başına 1-3 sn yanıt veriyor).</summary>
    async Task<string> GetAsync(string url) =>
        (await cache.GetOrCreateAsync("bologna:" + url, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
            return await DownloadAsync(url);
        }))!;

    /// <summary>Site yükte bazı istekleri asılı bırakıyor: istek başına 20 sn, en çok 3 deneme.</summary>
    async Task<string> DownloadAsync(string url)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                using var r = await http.GetAsync(url, timeout.Token);
                if (r.IsSuccessStatusCode) return await r.Content.ReadAsStringAsync(timeout.Token);
                if (attempt == 3 || (int)r.StatusCode < 500) throw Unreachable();
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                if (attempt == 3) throw Unreachable();
            }
        }
    }

    static AppException Unreachable() => new(StatusCodes.Status502BadGateway,
        "Bologna sitesi yanıt vermedi. Okunabilen dersler saklandı; biraz sonra yeniden denediğinizde kalanlar okunur.");

    public async Task<List<BolognaProgram>> ProgramsAsync()
    {
        var all = new List<BolognaProgram>();
        foreach (var level in new[] { "lisans", "onlisans" })
            all.AddRange(ParsePrograms(await GetAsync($"tr/partialBirimListele/?id={level}")));
        return all.DistinctBy(p => p.Id).ToList();
    }

    public async Task<List<BolognaCourse>> CoursesAsync(string programId) =>
        ParseCourses(await GetAsync($"tr/Dersler/{Uri.EscapeDataString(programId)}"));

    public async Task<BolognaCourseDetail> DetailAsync(string programId, string detailId) =>
        ParseDetail(await GetAsync($"Home/IDersAyrinti?id={Uri.EscapeDataString(detailId)}&lang=tr&programId={Uri.EscapeDataString(programId)}"));

    const string University = "https://www.selcuk.edu.tr";

    /// <summary>
    /// Bologna program kimliği "{fakülte}-{bölüm}-…" biçiminde; üniversite sitesinde fakülte birimi /birim/{fakülte}/{id},
    /// bölüm birimi /birim/{fakülte}-{bölüm}/{id}, akademik personel /birim/personel/{bölüm id}/0/sayfa/{n}.
    /// shortcut: fakültenin site adı Bologna'dakiyle aynı olmalı (Teknoloji: "teknoloji"); farklıysa boş liste döner ve dersler hocasız açılır — gerekirse bölüme personel sayfası bağlama alanı eklenir.
    /// </summary>
    public async Task<List<StaffMember>> StaffAsync(string programId)
    {
        var parts = programId.Split('-');
        if (parts.Length < 2) return [];
        var faculty = Regex.Match(await GetAsync($"{University}/Anasayfa/Akademik"), $@"href=""/birim/{Regex.Escape(parts[0])}/(\d+)""");
        if (!faculty.Success) return [];
        var deptId = DepartmentUnit(await GetAsync($"{University}/birim/{parts[0]}/{faculty.Groups[1].Value}"), parts[0] + "-" + parts[1]);
        if (deptId is null) return [];
        // Liste sayfalı (/sayfa/1, /sayfa/2 …; Arş. Gör. ve Öğr. Gör. sonraki sayfalarda): boş sayfaya kadar, en çok 20 sayfa.
        var all = new List<StaffMember>();
        for (var page = 1; page <= 20; page++)
        {
            var found = ParseStaff(await GetAsync($"{University}/birim/personel/{deptId}/0/sayfa/{page}"));
            if (found.Count == 0 || found.All(m => all.Any(x => x.Email == m.Email))) break;
            all.AddRange(found.Where(m => !all.Any(x => x.Email == m.Email)));
        }
        return all;
    }

    /// <summary>
    /// Fakülte sayfasında bölümün birim kimliği: /birim/{fakülte}-{bölüm}/{id}. Bazı bölümlerde adreste ek var
    /// ("teknoloji-metalurji_ve_malzeme_muhendisligi-fakulte_bolum/6468"); ek kabul edilir, başka bölümün adının önek olması kabul edilmez.
    /// </summary>
    public static string? DepartmentUnit(string facultyHtml, string slug)
    {
        var m = Regex.Match(facultyHtml, $@"href=""/birim/{Regex.Escape(slug)}(?:-[a-z0-9_]+)?/(\d+)""");
        return m.Success ? m.Groups[1].Value : null;
    }

    public async Task<List<StaffMember>> FindStaffAsync(string name) =>
        ParseSearch(await GetAsync($"{University}/api/search?q={Uri.EscapeDataString(name)}"));

    static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// selcuk.edu.tr/api/search yanıtı: [{ results: [{ title: "BAHAR KUNUL", metadata: { Unvan, "E-posta", Birim, FiiliBirim } }] }].
    /// Birim olarak fiilen çalıştığı birim alınır (kadrosu başka MYO'da olup bölümde çalışan hoca). E-postasız sonuç (haber, sayfa) atlanır.
    /// </summary>
    public static List<StaffMember> ParseSearch(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        static string S(System.Text.Json.JsonElement e, string key) =>
            e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()!.Trim() : "";
        var groups = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        var list = new List<StaffMember>();
        foreach (var g in groups)
        {
            if (!g.TryGetProperty("results", out var results) || results.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
            foreach (var r in results.EnumerateArray())
            {
                var md = r.TryGetProperty("metadata", out var m) ? m : default;
                var email = S(md, "E-posta").ToLowerInvariant();
                var name = Clean(S(r, "title"));
                if (!email.Contains('@') || name.Length == 0) continue;
                var unit = S(md, "FiiliBirim") is { Length: > 0 } actual ? actual : S(md, "Birim");
                list.Add(new StaffMember(Tr.TextInfo.ToTitleCase(S(md, "Unvan").ToLower(Tr)), name, email, unit.Length > 0 ? unit : null));
            }
        }
        return list.DistinctBy(x => x.Email).ToList();
    }

    /// <summary>Personel kartları: unvan (staff-title), ad (staff-name) ve mailto bağlantısı; e-postasız kart atlanır.</summary>
    public static List<StaffMember> ParseStaff(string html) =>
        Regex.Split(html, @"<div class=""staff-card[\s""]").Skip(1).Select(card => new StaffMember(
                Clean(Regex.Match(card, @"class=""staff-title"">(.*?)</span>", RegexOptions.Singleline).Groups[1].Value),
                Clean(Regex.Match(card, @"class=""staff-name"">(.*?)</h3>", RegexOptions.Singleline).Groups[1].Value),
                Regex.Match(card, @"mailto:([^""?]+)").Groups[1].Value.Trim().ToLowerInvariant()))
            .Where(m => m.Name.Length > 0 && m.Email.Contains('@')).DistinctBy(m => m.Email).ToList();

    static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(Tags().Replace(s, " ")), @"\s+", " ").Trim();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    /// <summary>
    /// Program ağacı: fakülte ve bölüm başlıkları (&lt;text style=""&gt;) ve altında program satırları (ad + "(Lisans)" + DERSLER bağlantısı).
    /// </summary>
    public static List<BolognaProgram> ParsePrograms(string html)
    {
        var list = new List<BolognaProgram>();
        string faculty = "";
        var tokens = new Regex(
            @"<text style="""">(?<group>[^<]*)</text>|<text style=""color: #2d3e50;"">(?<name>[^<]*)</text>\s*<span[^>]*>\((?<level>[^)]*)\)</span>.*?/tr/Dersler/(?<id>[^""]+)""",
            RegexOptions.Singleline);
        foreach (Match m in tokens.Matches(html))
        {
            if (m.Groups["group"].Success)
            {
                var g = Clean(m.Groups["group"].Value);
                if (Regex.IsMatch(g, "Fakülte|Yüksekokul|Meslek|Konservatuvar|Enstitü", RegexOptions.IgnoreCase)) faculty = g;
                continue;
            }
            list.Add(new BolognaProgram(m.Groups["id"].Value, Clean(m.Groups["name"].Value), faculty, Clean(m.Groups["level"].Value)));
        }
        return list;
    }

    /// <summary>Ders listesi: "Dönem N" başlıklı tablolar; her satırda kod, ad (ayrıntı kimliğiyle), AKTS ve tür.</summary>
    public static List<BolognaCourse> ParseCourses(string html)
    {
        var list = new List<BolognaCourse>();
        var semester = 0;
        foreach (Match m in Regex.Matches(html, @"<tr>(.*?)</tr>", RegexOptions.Singleline))
        {
            var row = m.Groups[1].Value;
            var header = Regex.Match(row, @"D(?:&#246;|ö)nem\s+(\d+)\s*</th>");
            if (header.Success) { semester = int.Parse(header.Groups[1].Value); continue; }
            var id = Regex.Match(row, @"sDgetir\('(\d+)'\)");
            var cells = Regex.Matches(row, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(c => Clean(c.Groups[1].Value)).ToList();
            if (!id.Success || cells.Count < 4 || !Regex.IsMatch(cells[0], @"^\d+$")) continue;
            list.Add(new BolognaCourse(cells[0], cells[1], semester, int.TryParse(cells[2], out var ects) ? ects : 0,
                cells[3].Contains("Seçmeli", StringComparison.OrdinalIgnoreCase), id.Groups[1].Value));
        }
        return list;
    }

    /// <summary>Ders ayrıntısı: "Teorik Saati / Uygulama Saati" değeri ve "D.Ö.Ç.n" satırlarındaki öğrenme çıktıları.</summary>
    public static BolognaCourseDetail ParseDetail(string html)
    {
        var cells = Regex.Matches(html, @"<t[dh][^>]*>(.*?)</t[dh]>", RegexOptions.Singleline).Select(c => Clean(c.Groups[1].Value)).ToList();
        int theory = 0, practice = 0, ects = 0;
        var hours = cells.FindIndex(c => c.StartsWith("Teorik Saati", StringComparison.OrdinalIgnoreCase));
        if (hours >= 0)
        {
            // Başlıklar: Dönem | Dersin Kodu | Teorik/Uygulama | AKTS, ardından aynı sırada değerler.
            var head = cells.FindIndex(c => c == "Dönem");
            var offset = head >= 0 ? hours - head : 2;
            var values = head >= 0 ? cells.Skip(head + 4).ToList() : [];
            var tu = Regex.Match(values.ElementAtOrDefault(offset) ?? "", @"(\d+)\s*/\s*(\d+)");
            if (tu.Success) { theory = int.Parse(tu.Groups[1].Value); practice = int.Parse(tu.Groups[2].Value); }
            int.TryParse(values.ElementAtOrDefault(offset + 1), out ects);
        }
        var outcomes = new List<string>();
        for (var i = 0; i < cells.Count - 1; i++)
            // Harf içermeyen hücre ("-") Bologna'nın boş yer tutucusudur, çıktı değildir.
            if (Regex.IsMatch(cells[i], @"^D\.Ö\.Ç\.\s*\d+$") && Regex.IsMatch(cells[i + 1], @"\p{L}")) outcomes.Add(cells[i + 1]);
        var (programs, links) = ParseProgramMatrix(html);
        return new BolognaCourseDetail(theory, practice, ects, outcomes, programs, links, ParseTeachers(cells));
    }

    /// <summary>"Ders Öğretim Üyeleri": tip hücresinin ardından ad hücresi. Öğretim elemanı yazılmamışsa koordinatör dersi verir sayılır.</summary>
    static List<string> ParseTeachers(List<string> cells)
    {
        List<string> Of(string type) => cells.Select((c, i) => (c, i))
            .Where(x => x.c == type && x.i + 1 < cells.Count && Regex.IsMatch(cells[x.i + 1], @"\p{L}"))
            .Select(x => cells[x.i + 1]).Distinct().ToList();
        var teachers = Of("Öğretim Elemanı");
        return teachers.Count > 0 ? teachers : Of("Koordinatör");
    }

    /// <summary>"Ders öğrenim çıktıları ve program çıktıları ilişkileri" tablosu: satır = PÇ (metin ipucu başlığında), sütun = D.Ö.Ç. sırası, işaretli kutu = katkı.</summary>
    static (Dictionary<int, string>, Dictionary<int, List<int>>) ParseProgramMatrix(string html)
    {
        var programs = new Dictionary<int, string>();
        var links = new Dictionary<int, List<int>>();
        foreach (Match row in Regex.Matches(html, @"<tr>(.*?)</tr>", RegexOptions.Singleline))
        {
            var label = Regex.Match(row.Groups[1].Value, @"<span[^>]*title=""(?<t>[^""]*)""[^>]*>(?<n>.*?)</span>", RegexOptions.Singleline);
            var no = Regex.Match(label.Success ? Clean(label.Groups["n"].Value) : "", @"^PÇ\s*(\d+)$");
            var boxes = Regex.Matches(row.Groups[1].Value, @"<input[^>]*CheckGelen[^>]*>");
            if (!no.Success || boxes.Count == 0) continue;
            var pc = int.Parse(no.Groups[1].Value);
            programs[pc] = Clean(label.Groups["t"].Value);
            for (var j = 0; j < boxes.Count; j++)
                if (Regex.IsMatch(boxes[j].Value, @"\schecked[\s>=]")) (links.TryGetValue(j + 1, out var l) ? l : links[j + 1] = []).Add(pc);
        }
        return (programs, links);
    }
}
