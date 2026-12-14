using Microsoft.EntityFrameworkCore;
using Sds.Api.Domain;
using Sds.Api.Services;

namespace Sds.Api.Data;

/// <summary>
/// Boş veritabanına sistem ayarlarını, örnek fakülte/bölümü ve yönetim hesaplarını ekler. Öğretim elemanı ve ders üretmez:
/// dersler, hocaları ve e-postaları bölüm başkanının "Bologna'dan Dersleri Getir" aktarımıyla gelir.
/// </summary>
public static class Seeder
{
    public const string DemoPassword = "Demo123*";

    /// <summary>Demo kurulumda yalnız yönetim hesapları (sunum/geliştirme); hocalar Bologna'dan gelir.</summary>
    public static readonly (string Email, string Name, UserRole Role)[] DemoUsers =
    {
        ("admin@selcuk.edu.tr", "Sistem Yöneticisi", UserRole.Admin),
        ("dekan@selcuk.edu.tr", "Prof. Dr. Ali Öztürk", UserRole.Dean),
        ("bolumbaskani@selcuk.edu.tr", "Prof. Dr. Fatma Koç", UserRole.DepartmentHead),
    };

    /// <summary>
    /// Önceki sürümlerin uydurma öğretim elemanı/araştırma görevlisi hesapları. Artık açılmaz; Bologna aktarımı gerçek personel
    /// listesini getirince bölümdeki bu hesapların e-postası kaldırılır ve hesap kapanır (dersleri ve sınavları silinmez).
    /// </summary>
    public static readonly string[] DemoInstructorEmails =
    [
        "ogretim@selcuk.edu.tr", "ogretim2@selcuk.edu.tr", "ogretim3@selcuk.edu.tr", "ogretim4@selcuk.edu.tr", "ogretim5@selcuk.edu.tr", "ogretim6@selcuk.edu.tr",
        "arastirma@selcuk.edu.tr", "arastirma2@selcuk.edu.tr", "arastirma3@selcuk.edu.tr", "arastirma4@selcuk.edu.tr",
    ];

    /// <summary>Önceki sürümün çok rollü demo hesabı (yalnız demo şifresinin geçersiz kılınması için).</summary>
    public const string MultiRoleEmail = "bolumbaskani2@selcuk.edu.tr";

    static User NewDemoUser(string email, string name, UserRole role, int? facultyId, int? departmentId)
    {
        var u = new User { Email = email, FullName = name, Role = role, FacultyId = facultyId, DepartmentId = departmentId };
        u.PasswordHash = AuthService.Hash(u, DemoPassword);
        return u;
    }

    public const string LegacyOpticName = "Eski örnek düzen (örnek.txt)";
    public const string SelcukOpticName = "Selçuk optik okuyucu";

    /// <summary>
    /// İki hazır şablon: eski örnek.txt düzeni ve hocanın verdiği gerçek okuyucu çıktısı (ornek_optik_cikti.txt):
    /// numara 0-8, sınav türü 18, kitapçık 20, ad 21-41, cevaplar 42+; anahtar satırları 000000000 numaralı, kitapçık başına bir satır.
    /// </summary>
    public static async Task SeedOpticTemplatesAsync(AppDbContext db)
    {
        var templates = await db.OpticFormSettings.ToListAsync();
        foreach (var t in templates.Where(t => t.Name == "")) t.Name = LegacyOpticName; // ad sütunundan önceki tek düzen
        if (!templates.Any(t => t.Name is "" or LegacyOpticName)) db.OpticFormSettings.Add(new OpticFormSettings { Name = LegacyOpticName, BookletStart = 23, BookletEnd = 23 });
        if (!templates.Any(t => t.Name == SelcukOpticName))
            db.OpticFormSettings.Add(new OpticFormSettings
            {
                Name = SelcukOpticName,
                StudentNoStart = 0, StudentNoEnd = 8, ExamTypeStart = 18, ExamTypeEnd = 18, BookletStart = 20, BookletEnd = 20,
                NameStart = 21, NameEnd = 41, AnswersStart = 42, AnswersEnd = 141, FirstLineIsAnswerKey = false, AnswerKeyStudentNo = "000000000",
            });
    }

    /// <summary>Kurulum ayarları: Seed:Demo, Admin:Email, Admin:Password.</summary>
    /// <param name="Demo">Demo yönetim hesapları (şifre <see cref="DemoPassword"/>). Yalnız geliştirme/sunum içindir; varsayılan kapalı.</param>
    /// <param name="AdminPassword">Boşsa ilk admin için rastgele şifre üretilir ve bir kez günlüğe yazılır.</param>
    public record Settings(bool Demo, string AdminEmail = "admin@selcuk.edu.tr", string? AdminPassword = null);

    /// <summary>Kurulumun sonucu: üretilen admin şifresi (bir kez gösterilir) ve şifresi geçersiz kılınan demo hesaplar.</summary>
    public record Result(string? GeneratedAdminPassword, List<string> RetiredDemoAccounts);

    /// <summary>
    /// Boş veritabanını kurar. Demo kapalıyken tahmin edilebilir şifreli hesap açılmaz: yalnız bir admin, ilk girişte şifresini
    /// değiştirmek zorunda. Daha önce demo olarak kurulmuş bir veritabanında demo hesaplar hâlâ <see cref="DemoPassword"/> ile
    /// açılıyorsa şifreleri rastgeleleştirilir (kullanıcı "Şifremi unuttum" ile yeni şifre alır).
    /// </summary>
    public static async Task<Result> SeedAsync(AppDbContext db, Settings settings)
    {
        if (!await db.GradingSettings.AnyAsync()) db.GradingSettings.Add(new GradingSettings());
        await SeedOpticTemplatesAsync(db);
        await db.SaveChangesAsync();
        var retired = new List<string>();
        if (!settings.Demo) retired = await RetireDemoPasswordsAsync(db);
        if (await db.Users.AnyAsync()) return new Result(null, retired);

        // Admin ayarları hiçbir şey yazılmadan doğrulanır: hata düzeltilip yeniden açılınca kurulum yarım kalmış olmasın.
        var email = settings.AdminEmail.Trim().ToLowerInvariant();
        var generated = !settings.Demo && string.IsNullOrEmpty(settings.AdminPassword) ? AuthService.TemporaryPassword() : null;
        var password = generated ?? settings.AdminPassword ?? "";
        if (!settings.Demo)
        {
            if (!email.Contains('@')) throw new InvalidOperationException($"Admin:Email geçerli bir e-posta değil: \"{settings.AdminEmail}\".");
            if (password == DemoPassword) throw new InvalidOperationException("Admin:Password demo şifresi olamaz.");
            try { AuthService.EnsureStrong(password); }
            catch (AppException ex) { throw new InvalidOperationException("Admin:Password zayıf: " + ex.Message); }
        }

        // Fakülte kodu 33 (ders kodlarının ilk iki hanesi); adlar örnektir, admin panelinden düzenlenir.
        var faculty = new Faculty { Code = "33", Name = "Teknoloji Fakültesi" };
        var cs = new Department { Code = "01", Name = "Bilgisayar Mühendisliği", Faculty = faculty };
        var ee = new Department { Code = "02", Name = "Elektrik-Elektronik Mühendisliği", Faculty = faculty };
        db.AddRange(faculty, cs, ee);
        await db.SaveChangesAsync();

        if (settings.Demo)
        {
            db.Users.AddRange(DemoUsers.Select(d => NewDemoUser(d.Email, d.Name, d.Role,
                d.Role == UserRole.Admin ? null : faculty.Id,
                d.Role is UserRole.DepartmentHead or UserRole.Instructor ? cs.Id : null)));
            await db.SaveChangesAsync();
            return new Result(null, retired);
        }

        var admin = new User { Email = email, FullName = "Sistem Yöneticisi", Role = UserRole.Admin, MustChangePassword = true };
        admin.PasswordHash = AuthService.Hash(admin, password);
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        return new Result(generated, retired);
    }

    /// <summary>Demo kapalıyken: demo e-postalı hesaplardan şifresi hâlâ demo şifresi olanların şifresini rastgeleleştirir.</summary>
    static async Task<List<string>> RetireDemoPasswordsAsync(AppDbContext db)
    {
        var emails = DemoUsers.Select(d => d.Email).Append(MultiRoleEmail).Concat(DemoInstructorEmails).ToList();
        var retired = new List<string>();
        foreach (var u in await db.Users.Where(u => emails.Contains(u.Email)).ToListAsync())
        {
            if (!AuthService.Verify(u, DemoPassword)) continue;
            u.PasswordHash = AuthService.Hash(u, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            retired.Add(u.Email);
        }
        if (retired.Count > 0) await db.SaveChangesAsync();
        return retired;
    }
}
