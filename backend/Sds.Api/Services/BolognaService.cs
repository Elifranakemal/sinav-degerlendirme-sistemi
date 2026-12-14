using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// "Bologna'dan Dersleri Getir": bölümün Bologna programı fakülte + bölüm adıyla otomatik bulunur (bulunamazsa admin bağlar);
/// bölüm başkanı yalnız kendi programını görür. Her akademik yıl başında dersleri
/// (kod, ad, yarıyıl, teorik/uygulama saati, AKTS, tür) ve ders öğrenme çıktılarını önce kontrol için listeler, seçtiklerini aktarır.
/// Yeni ders geçen yılki öğretim elemanlarıyla açılır (yoksa atanmamış); var olan dersin bilgileri güncellenir, sınavı girilmiş
/// dersin öğrenme çıktıları soru eşleşmeleri bozulmasın diye değiştirilmez.
/// </summary>
public class BolognaService(AppDbContext db, AccessService access, AuditService audit, IBolognaClient bologna)
{
    /// <summary>Bologna'dan çekmeyi yalnız bölüm başkanı yapar, yalnız kendi bölümünde (admin de çekemez).</summary>
    async Task<(User Me, Department Department)> HeadAsync()
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.DepartmentHead || me.DepartmentId is null) throw AppException.Forbidden("Bologna aktarımını bölüm başkanı yapar.");
        return (me, await db.Departments.FirstAsync(d => d.Id == me.DepartmentId));
    }

    const int FetchLimit = 10;
    static readonly TimeSpan FetchWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Kullanıcı başına 10 dakikada 10 çekim (önizleme + aktarım). Sayım veritabanında: kaç API kopyası olursa olsun tek sınır.
    /// shortcut: sayma ile kayıt ayrı adım, iki kopyadan aynı anda gelen istekler sınırı 1-2 aşabilir; sert sınır gerekirse sayaç satırı kilitlenir.
    /// </summary>
    async Task ThrottleAsync(User me)
    {
        var now = DateTime.UtcNow;
        var recent = await db.BolognaFetches.CountAsync(x => x.UserId == me.Id && x.At > now - FetchWindow);
        if (recent >= FetchLimit)
            throw new AppException(StatusCodes.Status429TooManyRequests, "Bologna'dan çok sık çekim yapıldı; birkaç dakika sonra tekrar deneyin.");
        await db.BolognaFetches.Where(x => x.At < now.AddDays(-1)).ExecuteDeleteAsync(); // eski kayıtları temizle
        db.BolognaFetches.Add(new BolognaFetch { UserId = me.Id, At = now });
        await db.SaveChangesAsync();
    }

    async Task AdminAsync()
    {
        if ((await access.MeAsync()).Role != UserRole.Admin) throw AppException.Forbidden("Bölümün Bologna programını sistem yöneticisi belirler.");
    }

    /// <summary>Admin: bölüme program bağlamak için Bologna'daki tüm programlar. Bölüm başkanı bu listeyi görmez.</summary>
    public async Task<List<BolognaProgramDto>> ProgramsAsync()
    {
        await AdminAsync();
        return (await bologna.ProgramsAsync()).Select(p => new BolognaProgramDto(p.Id, p.Name, p.Faculty, p.Level)).ToList();
    }

    /// <summary>Bölüm başkanı: kendi bölümünün programı (henüz bağlanmamışsa null; ilk çekişte otomatik bulunur).</summary>
    public async Task<BolognaProgramDto?> ProgramAsync()
    {
        var (_, d) = await HeadAsync();
        return d.BolognaProgram is null ? null : new BolognaProgramDto(d.BolognaProgram, d.BolognaProgramName ?? d.BolognaProgram, "", "");
    }

    /// <summary>Admin: bölümün Bologna programını bağlar; boş program bağlantıyı kaldırır (sonraki çekişte yeniden otomatik aranır).</summary>
    public async Task SetDepartmentProgramAsync(int departmentId, SetBolognaProgramRequest req)
    {
        await AdminAsync();
        var d = await db.Departments.FindAsync(departmentId) ?? throw AppException.NotFound("Bölüm bulunamadı.");
        if (string.IsNullOrWhiteSpace(req.ProgramId))
        {
            await audit.AddAsync("Bologna programı kaldırıldı", subject: d.Name, oldValue: d.BolognaProgramName, departmentId: d.Id);
            d.BolognaProgram = d.BolognaProgramName = null;
            await db.SaveChangesAsync();
            return;
        }
        var p = (await bologna.ProgramsAsync()).FirstOrDefault(x => x.Id == req.ProgramId)
                ?? throw AppException.BadRequest("Bu program Bologna listesinde yok.");
        await Link(d, p);
    }

    async Task Link(Department d, BolognaProgram p)
    {
        await audit.AddAsync("Bologna programı bağlandı", subject: d.Name, oldValue: d.BolognaProgramName, newValue: $"{p.Faculty} · {p.Name} ({p.Level})", departmentId: d.Id);
        d.BolognaProgram = p.Id;
        d.BolognaProgramName = $"{p.Name} ({p.Level})";
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Bölümün programı: bağlıysa o; değilse Bologna'da fakülte ve bölüm adı aynı olan program (birden çok düzey varsa lisans).
    /// Tek eşleşme yoksa admin Fakülte / Bölüm ekranından bağlar.
    /// </summary>
    async Task<string> Program(Department d)
    {
        if (d.BolognaProgram is not null) return d.BolognaProgram;
        var faculty = (await db.Faculties.FindAsync(d.FacultyId))!.Name;
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        bool Same(string a, string b) => string.Compare(a.Trim(), b.Trim(), tr, System.Globalization.CompareOptions.IgnoreCase) == 0;
        var matches = (await bologna.ProgramsAsync()).Where(p => Same(p.Name, d.Name) && Same(p.Faculty, faculty)).ToList();
        if (matches.Count > 1) matches = matches.Where(p => Same(p.Level, "Lisans")).ToList();
        if (matches.Count != 1)
            throw AppException.Conflict($"Bologna'da \"{faculty} · {d.Name}\" programı tek başına bulunamadı. Sistem yöneticisi bölümün programını Yönetim Paneli → Fakülte / Bölüm ekranından bağlamalı.");
        await Link(d, matches[0]);
        return d.BolognaProgram!;
    }

    /// <summary>
    /// Öğretim elemanı: ders açma talebi için kendi bölümünün Bologna ders listesinde kod/ad arar (ders ayrıntısı çekilmez, hızlıdır).
    /// Bologna'ya ya da programa ulaşılamazsa Available=false döner; arayüz elle girişe düşer.
    /// </summary>
    public async Task<CourseCatalogDto> CatalogAsync(string? q)
    {
        var me = await access.MeAsync();
        var year = CourseService.CurrentAcademicYear();
        var season = CourseService.CurrentSeason();
        if (me.Role != UserRole.Instructor || me.DepartmentId is null) throw AppException.Forbidden();
        try
        {
            var d = await db.Departments.FirstAsync(x => x.Id == me.DepartmentId);
            var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
            var term = (q ?? "").Trim();
            var list = (await bologna.CoursesAsync(await Program(d))).DistinctBy(c => c.Code)
                .Where(c => term.Length == 0 || c.Code.Contains(term, StringComparison.OrdinalIgnoreCase) || tr.CompareInfo.IndexOf(c.Name, term, System.Globalization.CompareOptions.IgnoreCase) >= 0)
                .OrderBy(c => c.Semester).ThenBy(c => c.Code).Take(30)
                .Select(c => new CourseCatalogItemDto(c.Code, c.Name, c.Semester, c.Elective, c.Ects)).ToList();
            return new CourseCatalogDto(year, season, true, list);
        }
        catch (Exception ex) when (ex is AppException or HttpRequestException or TaskCanceledException)
        {
            return new CourseCatalogDto(year, season, false, []);
        }
    }

    record Fetched(BolognaCourse Course, BolognaCourseDetail Detail);

    async Task<List<Fetched>> FetchAsync(string programId, IReadOnlySet<string>? only = null)
    {
        var courses = (await bologna.CoursesAsync(programId)).Where(c => only is null || only.Contains(c.Code)).DistinctBy(c => c.Code).ToList();
        if (courses.Count == 0 && only is null) throw new AppException(StatusCodes.Status502BadGateway, "Bologna'da bu programın ders listesi okunamadı.");
        using var gate = new SemaphoreSlim(8); // siteye aynı anda en çok 8 istek
        return (await Task.WhenAll(courses.Select(async c =>
        {
            await gate.WaitAsync();
            try { return new Fetched(c, await bologna.DetailAsync(programId, c.DetailId)); }
            finally { gate.Release(); }
        }))).ToList();
    }

    static string Year(string? year)
    {
        var m = System.Text.RegularExpressions.Regex.Match((year ?? "").Trim(), @"^(\d{4})-(\d{4})$");
        if (!m.Success || int.Parse(m.Groups[2].Value) != int.Parse(m.Groups[1].Value) + 1) throw AppException.BadRequest("Akademik yıl 2026-2027 biçiminde olmalı.");
        return m.Value;
    }

    /// <summary>Ayrıntı sayfası hiçbir şey vermediyse sayfa düzeni değişmiş ya da sayfa yarım gelmiş olabilir; mevcut ders bununla ezilmez.</summary>
    static bool Unreadable(Fetched f) => f.Detail is { Ects: 0, TheoryHours: 0, PracticeHours: 0, Outcomes.Count: 0 } && f.Course.Ects > 0;

    /// <summary>
    /// Aynı bölümün aktarımları, kaç API kopyası çalışırsa çalışsın, sırayla yürür (aynı ders iki kez açılmasın).
    /// PostgreSQL'de işlem kapsamlı danışma kilidi (commit/rollback'te kendiliğinden bırakılır); başka sağlayıcıda (testler) kilit yok.
    /// </summary>
    async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> LockDepartmentAsync(int departmentId)
    {
        if (!db.Database.IsNpgsql()) return null;
        var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // Bekleme en çok 15 sn: sürüyen başka aktarım varsa istek asılı kalmaz, 409 ile kullanıcıya bildirilir.
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '15s'");
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({0x5D5B0106L << 16 | (long)departmentId})");
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = 0");
            return tx;
        }
        catch (Exception e) when (e.GetBaseException() is Npgsql.PostgresException { SqlState: "55P03" })
        {
            await tx.DisposeAsync();
            throw AppException.Conflict("Bu bölümün başka bir Bologna aktarımı sürüyor; bitince tekrar deneyin.");
        }
    }

    /// <summary>Bologna'daki bilgilerle dersteki farklar (boşsa aynı).</summary>
    static List<string> Changes(Course c, Fetched f)
    {
        var changes = new List<string>();
        if (c.Name != f.Course.Name) changes.Add($"Ad: {c.Name} → {f.Course.Name}");
        if (c.Semester != f.Course.Semester) changes.Add($"Yarıyıl: {c.Semester?.ToString() ?? "—"} → {f.Course.Semester}");
        if (c.TheoryHours != f.Detail.TheoryHours || c.PracticeHours != f.Detail.PracticeHours)
            changes.Add($"T/U: {c.TheoryHours?.ToString() ?? "—"}/{c.PracticeHours?.ToString() ?? "—"} → {f.Detail.TheoryHours}/{f.Detail.PracticeHours}");
        if (c.Ects != Ects(f)) changes.Add($"AKTS: {c.Ects?.ToString() ?? "—"} → {Ects(f)}");
        if (c.Elective != f.Course.Elective) changes.Add(f.Course.Elective ? "Seçmeli oldu" : "Zorunlu oldu");
        if (!c.Outcomes.OrderBy(o => o.OrderNo).Select(o => o.Description).SequenceEqual(f.Detail.Outcomes)) changes.Add("Öğrenme çıktıları");
        else if (c.Outcomes.Any(o => o.ProgramLinks != LinksFor(f, o.OrderNo))) changes.Add("Program çıktısı ilişkileri");
        return changes;
    }

    /// <summary>Bologna'daki D.Ö.Ç. sırasının katkı verdiği PÇ numaraları ("1,4").</summary>
    static string LinksFor(Fetched f, int outcomeNo) =>
        string.Join(",", (f.Detail.ProgramLinks?.GetValueOrDefault(outcomeNo) ?? []).Order());

    /// <summary>Bologna ile aynı metinli ÖÇ'lerin PÇ ilişkilerini yazar (metni elle değişmiş ÖÇ'ye dokunmaz).</summary>
    static void ApplyLinks(Course c, Fetched f)
    {
        foreach (var o in c.Outcomes.Where(o => o.OrderNo >= 1 && o.OrderNo <= f.Detail.Outcomes.Count && f.Detail.Outcomes[o.OrderNo - 1] == o.Description))
            o.ProgramLinks = LinksFor(f, o.OrderNo);
    }

    /// <summary>Bölümün PÇ listesini Bologna'dakiyle eşitler (yeni ekler, metni değişeni günceller; silmez).</summary>
    async Task SyncProgramOutcomesAsync(Department d, IEnumerable<Fetched> fetched)
    {
        var found = fetched.SelectMany(f => f.Detail.ProgramOutcomes ?? []).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var mine = await db.ProgramOutcomes.Where(p => p.DepartmentId == d.Id).ToListAsync();
        foreach (var (no, text) in found)
            if (mine.FirstOrDefault(p => p.No == no) is { } p) p.Description = text;
            else db.ProgramOutcomes.Add(new ProgramOutcome { DepartmentId = d.Id, No = no, Description = text });
    }

    static int Ects(Fetched f) => f.Detail.Ects > 0 ? f.Detail.Ects : f.Course.Ects;

    async Task<List<Course>> ExistingAsync(int departmentId, string year) =>
        await db.Courses.Include(c => c.Outcomes).Include(c => c.Exams).Include(c => c.Instructor).Include(c => c.CoInstructor)
            .Where(c => c.DepartmentId == departmentId && c.AcademicYear == year).ToListAsync();

    /// <summary>Geçen yıllardan aynı kodun en son öğretim elemanları (yeni yılın dersine öneri).</summary>
    async Task<Dictionary<string, Course>> PreviousAsync(int departmentId, string year) =>
        (await db.Courses.Include(c => c.Instructor).Include(c => c.CoInstructor)
            .Where(c => c.DepartmentId == departmentId && c.AcademicYear.CompareTo(year) < 0 && c.InstructorId != null && c.Active)
            .ToListAsync())
        .GroupBy(c => c.Code).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.AcademicYear).First());

    static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Ad karşılaştırması için: büyük harf (tr), tek boşluk.</summary>
    static string Norm(string s) => System.Text.RegularExpressions.Regex.Replace(s.ToUpper(Tr), @"\s+", " ").Trim();

    /// <summary>Bologna'daki unvanlı ad ("DR. ÖĞRETİM ÜYESİ SEMA SERVİ") personel sayfasındaki adla ("SEMA SERVİ") biter.</summary>
    static StaffMember? Match(string bolognaName, List<StaffMember> staff)
    {
        var b = Norm(bolognaName);
        // Unvan bazen ada bitişik: "ARŞ.GÖR.DR.MUSA DOĞAN".
        return staff.Where(m => b == Norm(m.Name) || b.EndsWith(" " + Norm(m.Name)) || b.EndsWith("." + Norm(m.Name))).MaxBy(m => m.Name.Length);
    }

    /// <summary>Önizleme: Bologna adlarının personel sayfasındaki karşılığı; eşleşmeyen ad olduğu gibi kalır.</summary>
    static string? BolognaTeachers(Fetched f, List<StaffMember> staff) =>
        f.Detail.Teachers is { Count: > 0 } t ? string.Join(" · ", t.Select(n => Match(n, staff) is { } m ? FullName(m) : n)) : null;

    /// <summary>Unvansız ad: "ÖĞR.GÖR.DR. ABDULKERİM SAKA" → "ABDULKERİM SAKA" (personel aramasına gider).</summary>
    static string PersonName(string bolognaName) => System.Text.RegularExpressions.Regex.Replace(Norm(bolognaName),
        @"^(?:(?:PROF|DOÇ|DR|ÖĞR|ÖĞRETİM|GÖR|GÖREVLİSİ|ARŞ|ÜYESİ|ELEMANI|UZM|OKT|OKUTMAN)(?:\.\s*|\s+))+", "").Trim();

    /// <summary>
    /// Bölümün personel listesinde olmayan Bologna hocaları üniversitenin personel aramasında aranır (başka bölüm, Fen Fakültesi, Yabancı Diller …).
    /// Yalnız tam ad eşleşmesi ve tek kişi kabul edilir: adaşı olan ya da bulunamayan hoca atanmaz.
    /// </summary>
    async Task<List<StaffMember>> OthersAsync(List<Fetched> fetched, List<StaffMember> staff)
    {
        var found = new List<StaffMember>();
        foreach (var person in fetched.SelectMany(f => f.Detail.Teachers ?? []).Where(n => Match(n, staff) is null).Select(PersonName).Where(n => n.Length > 0).Distinct())
        {
            try
            {
                var same = (await bologna.FindStaffAsync(person)).Where(m => Norm(m.Name) == person).ToList();
                if (same.Count == 1 && !staff.Any(m => m.Email == same[0].Email)) found.Add(same[0]);
            }
            catch (Exception e) when (e is AppException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
        }
        return found.DistinctBy(m => m.Email).ToList();
    }

    static bool Same(string x, string y) => string.Compare(x.Trim(), y.Trim(), Tr, System.Globalization.CompareOptions.IgnoreCase) == 0;

    static string FullName(StaffMember m) => $"{m.Title} {Tr.TextInfo.ToTitleCase(m.Name.ToLower(Tr))}".Trim();

    /// <summary>Personel sayfası okunamazsa aktarım durmaz: dersler eşleşmesiz (geçen yılın hocasıyla ya da atanmamış) açılır.</summary>
    async Task<List<StaffMember>> StaffAsync(string programId)
    {
        try { return await bologna.StaffAsync(programId); }
        catch (Exception e) when (e is AppException or HttpRequestException or TaskCanceledException) { return []; }
    }

    /// <summary>
    /// Bölümün akademik personelini hesaplara yansıtır: e-postası kayıtlı olmayan kişiye öğretim elemanı hesabı açılır
    /// (rastgele şifre, e-posta gönderilmez; kişi kurumsal girişle ya da "Şifremi unuttum" ile girer).
    /// Bölümdeki sahte (demo) öğretim elemanı hesaplarının e-postası kaldırılır ve hesap kapanır; hesap, dersleri ve sınavları silinmez.
    /// Başka birimden derse giren hoca (<paramref name="others"/>) birimi sistemde bölüm olarak varsa oraya, yoksa dersi alan bölüme bağlanır:
    /// öğretim elemanı yalnız sorumlu olduğu dersleri gördüğü için bu bağlama ona başka veri açmaz (yalnız bölüm başkanının kullanıcı listesinde görünür).
    /// </summary>
    async Task<Dictionary<string, User>> SyncStaffAsync(Department d, List<StaffMember> staff, List<StaffMember> others, List<string> notes)
    {
        var everyone = staff.Concat(others).DistinctBy(m => m.Email).ToList();
        var emails = everyone.Select(m => m.Email).ToList();
        var users = await db.Users.Where(u => emails.Contains(u.Email)).ToDictionaryAsync(u => u.Email);
        var departments = others.Count > 0 ? await db.Departments.ToListAsync() : [];
        var added = new List<string>();
        foreach (var m in everyone.Where(m => !users.ContainsKey(m.Email)))
        {
            var home = m.Unit is null ? null : departments.FirstOrDefault(x => Same(x.Name, m.Unit));
            var u = new User { Email = m.Email, FullName = FullName(m), Role = UserRole.Instructor, FacultyId = home?.FacultyId ?? d.FacultyId, DepartmentId = home?.Id ?? d.Id, MustChangePassword = true };
            u.PasswordHash = AuthService.Hash(u, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            db.Users.Add(u);
            users[m.Email] = u;
            added.Add($"{u.FullName} <{u.Email}>{(m.Unit is null ? "" : $" ({m.Unit})")}");
        }
        if (added.Count > 0)
        {
            await audit.AddAsync("Akademik personel hesabı açıldı", subject: d.Name, newValue: string.Join(", ", added), reason: "Bologna aktarımı", departmentId: d.Id);
            notes.Add($"{added.Count} öğretim elemanı hesabı açıldı (e-posta gönderilmedi): {string.Join(", ", added)}");
        }
        if (staff.Count > 0)
        {
            var demo = Seeder.DemoInstructorEmails;
            foreach (var u in await db.Users.Where(u => u.DepartmentId == d.Id && u.Role == UserRole.Instructor && demo.Contains(u.Email)).ToListAsync())
            {
                await audit.AddAsync("Sahte hoca e-postası kaldırıldı", subject: u.FullName, oldValue: u.Email, reason: "Bologna aktarımı: gerçek personel listesi geldi", departmentId: d.Id);
                u.Email = $"kaldirildi-{u.Id}@demo.invalid";
                u.IsActive = false;
                u.RotateSecurityStamp();
            }
        }
        await db.SaveChangesAsync(); // yeni hesapların kimlikleri derslere yazılacak
        return users;
    }

    /// <summary>
    /// Dersin Bologna'daki öğretim elemanları → hesaplar, hangi bölümde olursa olsun (en çok 2: sorumlu + ikinci).
    /// Bologna dersin hocası olarak araştırma görevlisini yazıyorsa o da sorumlu olur.
    /// </summary>
    static List<User> Assignees(Fetched f, List<StaffMember> staff, Dictionary<string, User> users) =>
        (f.Detail.Teachers ?? []).Select(n => Match(n, staff)).OfType<StaffMember>()
            .Select(m => users.GetValueOrDefault(m.Email)).OfType<User>()
            .Where(u => u.IsActive)
            .DistinctBy(u => u.Email).Take(2).ToList();

    /// <summary>Bologna'daki hocanın derse neden atanmadığı.</summary>
    static string WhyNot(string name, List<StaffMember> staff) => Match(name, staff) is null
        ? $"{name} üniversitenin personel listesinde bulunamadı (ya da adaşı var)"
        : $"{name} hesabı kapalı";

    static bool Ra(User? u) => u is not null && u.FullName.StartsWith(User.ResearchAssistantTitle);

    public async Task<BolognaPreviewDto> PreviewAsync(string year)
    {
        var (me, d) = await HeadAsync();
        year = Year(year);
        await ThrottleAsync(me);
        var program = await Program(d);
        var fetched = await FetchAsync(program);
        var staff = await StaffAsync(program);
        var existing = await ExistingAsync(d.Id, year);
        var previous = await PreviousAsync(d.Id, year);
        var rows = fetched.OrderBy(f => f.Course.Semester).ThenBy(f => f.Course.Elective).ThenBy(f => f.Course.Code).Select(f =>
        {
            var mine = existing.Where(c => c.Code == f.Course.Code).ToList();
            List<string> changes = mine.Count == 0 ? [] : Changes(mine[0], f);
            if (mine.Count > 0 && Unreadable(f)) changes = [];
            var status = mine.Count == 0 ? "Yeni" : changes.Count == 0 ? "Aynı" : "Güncellenecek";
            var teacher = BolognaTeachers(f, staff) ?? (mine.Count > 0 ? Teachers(mine[0]) : previous.TryGetValue(f.Course.Code, out var p) ? Teachers(p) : null);
            return new BolognaPreviewRowDto(f.Course.Code, f.Course.Name, f.Course.Semester, f.Detail.TheoryHours, f.Detail.PracticeHours,
                Ects(f), f.Course.Elective, f.Detail.Outcomes, status, changes, teacher);
        }).ToList();
        return new BolognaPreviewDto(d.BolognaProgram!, d.BolognaProgramName ?? "", year, rows);
    }

    static string? Teachers(Course c) => c.Instructor is null ? null : CourseService.Teachers(c);

    public async Task<BolognaImportResultDto> ImportAsync(BolognaImportRequest req)
    {
        var (me, d) = await HeadAsync();
        var year = Year(req.AcademicYear);
        if (req.Codes is not { Count: > 0 }) throw AppException.BadRequest("Aktarılacak ders seçilmedi.");
        if (req.Codes.Count > 500) throw AppException.BadRequest("Tek seferde en çok 500 ders aktarılabilir.");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw AppException.BadRequest("Aktarım için gerekçe yazmalısınız.");
        await ThrottleAsync(me);
        return await ImportLockedAsync(req, d, year);
    }

    /// <summary>
    /// Dekan (ya da admin, fakülte seçerek): fakültenin Bologna'daki bütün lisans programlarının derslerini ve bölümlerin akademik personelini çeker.
    /// Veritabanında olmayan bölüm program adıyla açılır; bölüm kodu ders kodlarının 3-4. hanesidir (3301151 → 01). Her bölüm, bölüm başkanının
    /// aktarımıyla aynı kurallarla işlenir (sınav, optik ve notlar silinmez; hocalar Bologna'ya göre atanır).
    /// </summary>
    public async Task<BolognaImportResultDto> ImportFacultyAsync(BolognaFacultyImportRequest req)
    {
        var me = await access.MeAsync();
        var facultyId = me.Role switch
        {
            UserRole.Dean => me.FacultyId,
            UserRole.Admin => req.FacultyId,
            _ => null,
        } ?? throw AppException.Forbidden("Fakültenin Bologna aktarımını dekan yapar.");
        var year = Year(req.AcademicYear);
        if (string.IsNullOrWhiteSpace(req.Reason)) throw AppException.BadRequest("Aktarım için gerekçe yazmalısınız.");
        await ThrottleAsync(me);
        var faculty = await db.Faculties.FindAsync(facultyId) ?? throw AppException.NotFound("Fakülte bulunamadı.");
        var programs = (await bologna.ProgramsAsync()).Where(p => Same(p.Faculty, faculty.Name) && Same(p.Level, "Lisans")).ToList();
        if (programs.Count == 0)
            throw AppException.Conflict($"Bologna'da \"{faculty.Name}\" adlı fakültenin lisans programı bulunamadı; fakülte adını Bologna'dakiyle aynı yazın.");

        var departments = await db.Departments.Where(x => x.FacultyId == faculty.Id).ToListAsync();
        int created = 0, updated = 0, same = 0;
        var notes = new List<string>();
        foreach (var p in programs)
        {
            var codes = (await bologna.CoursesAsync(p.Id)).Select(c => c.Code).Distinct().ToList();
            if (codes.Count == 0) { notes.Add($"{p.Name}: Bologna'da ders listesi okunamadı."); continue; }
            var d = departments.FirstOrDefault(x => x.BolognaProgram == p.Id) ?? departments.FirstOrDefault(x => x.BolognaProgram is null && Same(x.Name, p.Name));
            if (req.DepartmentId is { } only && d?.Id != only) continue; // yalnız seçilen bölüm yeniden çekilir
            if (d is null)
            {
                // Ders kodu: 2 hane fakülte + 2 hane bölüm + ders; en sık geçen bölüm kodu alınır.
                var code = codes.Where(c => c.Length >= 4).GroupBy(c => c.Substring(2, 2)).MaxBy(g => g.Count())?.Key ?? "";
                if (code.Length == 0 || departments.Any(x => x.Code == code))
                {
                    notes.Add($"{p.Name}: bölüm kodu ({(code.Length == 0 ? "?" : code)}) belirlenemedi ya da başka bölümde kullanılıyor; Fakülte Yönetimi'nden bölümü açıp tekrar deneyin.");
                    continue;
                }
                d = new Department { FacultyId = faculty.Id, Code = code, Name = p.Name };
                db.Departments.Add(d);
                departments.Add(d);
                await audit.AddAsync("Bölüm Bologna'dan açıldı", subject: $"{p.Name} ({code})", reason: req.Reason, facultyId: faculty.Id);
                await db.SaveChangesAsync();
            }
            if (d.BolognaProgram is null) await Link(d, p);
            var r = await ImportLockedAsync(new BolognaImportRequest(year, codes, req.Reason), d, year);
            (created, updated, same) = (created + r.Created, updated + r.Updated, same + r.Unchanged);
            notes.AddRange(r.Notes.Select(n => $"{d.Name}: {n}"));
        }
        return new BolognaImportResultDto(created, updated, same, notes);
    }

    async Task<BolognaImportResultDto> ImportLockedAsync(BolognaImportRequest req, Department d, string year)
    {
        // Güven sınırı: istemcinin gönderdiği ders bilgisi kullanılmaz, seçilen kodlar Bologna'dan yeniden okunur.
        var program = await Program(d);
        var fetched = await FetchAsync(program, req.Codes.ToHashSet());
        var staff = await StaffAsync(program);
        var others = await OthersAsync(fetched, staff);
        // Ağ okuması bitti; yazma süresince bölüm kilidi tutulur (sürüm commit'te bırakır).
        await using var tx = await LockDepartmentAsync(d.Id);
        var existing = await ExistingAsync(d.Id, year);
        var previous = await PreviousAsync(d.Id, year);
        int created = 0, updated = 0, same = 0;
        var notes = new List<string>();
        if (staff.Count == 0) notes.Add("Bölümün akademik personel listesi okunamadı; öğretim elemanları Bologna'dan eşlenemedi.");
        var users = await SyncStaffAsync(d, staff, others, notes);
        var everyone = staff.Concat(others).ToList();
        var termMap = await access.TermsAsync();
        // Gerekçeyle kapalı dönemin dersleri de aktarılır; arşivlenen dönem her durumda kilitli.
        bool Locked(int? semester)
        {
            var s = termMap.StatusOf(year, semester % 2 == 0 ? TermSeason.Spring : TermSeason.Fall, d.Id);
            return s == TermStatus.Archived;
        }
        foreach (var f in fetched)
        {
            // Kapalı/arşiv dönemin dersi Bologna'dan da değişmez (ne açılır ne güncellenir).
            var mine = existing.Where(c => c.Code == f.Course.Code).ToList();
            if (Locked(f.Course.Semester))
            {
                // Ders verisi değişmez; yalnız ÖÇ→PÇ ilişkisi (MÜDEK) yazılır, sınav sonuçlarına dokunmaz.
                var linked = !Unreadable(f) && mine.Count > 0;
                if (linked) foreach (var c in mine) ApplyLinks(c, f);
                notes.Add($"{f.Course.Code} {f.Course.Name}: {year} dönemi kapalı, aktarılmadı{(linked ? " (yalnız program çıktısı ilişkileri güncellendi)" : "")}.");
                continue;
            }
            if (Unreadable(f))
            {
                notes.Add($"{f.Course.Code} {f.Course.Name}: ders ayrıntısı Bologna'dan okunamadı, aktarılmadı.");
                continue;
            }
            var assignees = Assignees(f, everyone, users);
            if (assignees.Count == 0 && f.Detail.Teachers is { Count: > 0 } names)
                notes.Add($"{f.Course.Code} {f.Course.Name}: öğretim elemanı Bologna'dan atanmadı — {string.Join("; ", names.Select(n => WhyNot(n, everyone)))}.");
            if (mine.Count == 0)
            {
                previous.TryGetValue(f.Course.Code, out var last);
                if (Ra(last?.Instructor) || Ra(last?.CoInstructor)) last = null; // elle seçilmiş araştırma görevlisi yeni yıla otomatik geçmez
                // Öğretim elemanı Bologna'dan; eşleşmezse geçen yılın hocası, o da yoksa bölüm başkanı sonra atar.
                var c = new Course
                {
                    Code = f.Course.Code, AcademicYear = year, DepartmentId = d.Id,
                    InstructorId = assignees.Count > 0 ? assignees[0].Id : last?.InstructorId,
                    CoInstructorId = assignees.Count > 1 ? assignees[1].Id : assignees.Count == 0 ? last?.CoInstructorId : null,
                };
                Apply(c, f);
                c.Outcomes = f.Detail.Outcomes.Select((o, i) => new LearningOutcome { OrderNo = i + 1, Description = o, ProgramLinks = LinksFor(f, i + 1) }).ToList();
                db.Courses.Add(c);
                created++;
                continue;
            }
            // Bologna'da eşleşen öğretim elemanı varsa mevcut ders(ler) ona geçer; sınavlar derste kalır.
            var reassigned = assignees.Count > 0 && await ReassignAsync(mine, assignees);
            var diff = Changes(mine[0], f);
            if (diff.Count == 0) { if (reassigned) updated++; else same++; continue; }
            // Tek fark ÖÇ ise ve sınav girilmişse hiçbir şey yazılmaz: "güncellendi" değil "aynı" sayılır.
            if (diff is ["Öğrenme çıktıları"] && mine.Any(c => c.Exams.Count > 0))
            {
                notes.Add($"{mine[0].Code} {mine[0].Name}: sınav girilmiş, öğrenme çıktıları soru eşleşmeleri bozulmasın diye değiştirilmedi.");
                if (reassigned) updated++; else same++;
                continue;
            }
            foreach (var c in mine)
            {
                Apply(c, f);
                var outcomes = c.Outcomes.OrderBy(o => o.OrderNo).Select(o => o.Description);
                if (outcomes.SequenceEqual(f.Detail.Outcomes)) { ApplyLinks(c, f); continue; }
                if (c.Exams.Count > 0)
                {
                    notes.Add($"{c.Code} {c.Name}: sınav girilmiş, öğrenme çıktıları soru eşleşmeleri bozulmasın diye değiştirilmedi.");
                    continue;
                }
                db.LearningOutcomes.RemoveRange(c.Outcomes);
                c.Outcomes = f.Detail.Outcomes.Select((o, i) => new LearningOutcome { OrderNo = i + 1, Description = o, ProgramLinks = LinksFor(f, i + 1) }).ToList();
            }
            updated++;
        }
        await SyncProgramOutcomesAsync(d, fetched);
        var missing = req.Codes.Except(fetched.Select(f => f.Course.Code)).ToList();
        if (missing.Count > 0) notes.Add($"Bologna'da bulunamadı: {string.Join(", ", missing)}");
        await audit.AddAsync("Bologna'dan ders aktarımı", subject: $"{d.Name} · {year}", newValue: $"{created} yeni, {updated} güncellendi, {same} aynı", reason: req.Reason, departmentId: d.Id);
        await db.SaveChangesAsync();
        if (tx is not null) await tx.CommitAsync();
        return new BolognaImportResultDto(created, updated, same, notes);
    }

    /// <summary>Dersin öğretim elemanlarını Bologna'dakilerle eşitler (değiştiyse true); işlem kaydına eski/yeni yazılır.</summary>
    async Task<bool> ReassignAsync(List<Course> mine, List<User> assignees)
    {
        var changed = false;
        var co = assignees.Count > 1 ? assignees[1].Id : (int?)null;
        foreach (var c in mine.Where(c => c.InstructorId != assignees[0].Id || c.CoInstructorId != co))
        {
            await audit.AddAsync("Öğretim elemanı Bologna'dan atandı", c, oldValue: c.Instructor is null ? "Atanmamış" : CourseService.Teachers(c),
                newValue: string.Join(" · ", assignees.Select(u => u.FullName)));
            c.InstructorId = assignees[0].Id;
            c.CoInstructorId = co;
            c.Assistants.RemoveAll(a => assignees.Any(u => u.Id == a.UserId)); // sorumlu olan artık yardımcı değil
            changed = true;
        }
        return changed;
    }

    static void Apply(Course c, Fetched f)
    {
        c.Name = f.Course.Name;
        c.Semester = f.Course.Semester;
        if (c.Semester is int s) c.Season = s % 2 == 0 ? TermSeason.Spring : TermSeason.Fall;
        c.TheoryHours = f.Detail.TheoryHours;
        c.PracticeHours = f.Detail.PracticeHours;
        c.Ects = Ects(f);
        c.Elective = f.Course.Elective;
    }
}
