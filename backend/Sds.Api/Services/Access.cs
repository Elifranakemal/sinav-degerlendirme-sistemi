using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;

namespace Sds.Api.Services;

/// <summary>Servis katmanının iş kuralı ihlalleri; ara katman bunları HTTP durum koduna ve {message} gövdesine çevirir.</summary>
public class AppException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;

    public static AppException NotFound(string message = "Kayıt bulunamadı.") => new(StatusCodes.Status404NotFound, message);
    public static AppException Forbidden(string message = "Bu işlem için yetkiniz yok.") => new(StatusCodes.Status403Forbidden, message);
    public static AppException BadRequest(string message) => new(StatusCodes.Status400BadRequest, message);
    public static AppException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}

/// <summary>
/// Rol + kapsam tabanlı erişim. Okuma: admin her şey, dekan fakültesi, bölüm başkanı bölümü, öğretim elemanı sorumlu ya da yardımcı olduğu dersler.
/// Yazma (sınav verisi): dersin sorumlu öğretim elemanı ve yardımcıları. Ders silme, öğrenme çıktıları ve yardımcı atama: yalnız sorumlu.
/// </summary>
public class AccessService(AppDbContext db, IHttpContextAccessor http)
{
    public const string StampClaim = "sst";
    public const string ImpersonatorClaim = "imp_by";
    public const string ImpersonationReasonClaim = "imp_reason";

    User? me;

    /// <summary>İstemcinin IP'si (ters vekil arkasında ForwardedHeaders ile gerçek IP).</summary>
    public string? ClientIp => http.HttpContext?.Connection.RemoteIpAddress?.ToString();

    /// <summary>Admin bu hesaba gerekçeyle geçtiyse o admin (MeAsync sonrası); işlem kayıtları onun adına yazılır.</summary>
    public User? Impersonator { get; private set; }
    public string? ImpersonationReason { get; private set; }

    /// <summary>Yerine geçilen hesapta şifre ve kişisel bilgi işlemleri kapalı.</summary>
    public async Task EnsureNotImpersonatingAsync()
    {
        await MeAsync(allowPendingPasswordChange: true);
        if (Impersonator is not null) throw AppException.Forbidden("Yönetici olarak geçtiğiniz hesapta şifre ve kişisel bilgi işlemleri yapılamaz.");
    }

    /// <summary>Oturumdaki kullanıcı. Geçici şifreli hesap, şifresini değiştirene kadar yalnız kendi bilgisini ve şifre değiştirmeyi kullanabilir.</summary>
    public async Task<User> MeAsync(bool allowPendingPasswordChange = false)
    {
        if (me is not null) return Checked(me, allowPendingPasswordChange || Impersonator is not null);
        var idClaim = http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(idClaim, out var id)) throw new AppException(StatusCodes.Status401Unauthorized, "Oturum bulunamadı.");
        me = await db.Users.Include(u => u.Department).Include(u => u.Faculty).FirstOrDefaultAsync(u => u.Id == id)
             ?? throw new AppException(StatusCodes.Status401Unauthorized, "Oturum bulunamadı.");
        if (!me.IsActive) throw new AppException(StatusCodes.Status401Unauthorized, "Hesabınız pasif durumda.");
        // Şifre değiştiyse/sıfırlandıysa eski belirteçler düşer (damga yenilenir).
        if (http.HttpContext?.User.FindFirstValue(StampClaim) is { } stamp && stamp != me.SecurityStamp)
            throw new AppException(StatusCodes.Status401Unauthorized, "Oturumunuz sona erdi; yeniden giriş yapın.");
        if (int.TryParse(http.HttpContext?.User.FindFirstValue(ImpersonatorClaim), out var adminId))
        {
            // Belirteç sürerken yetkisi alınan ya da pasifleşen admin hemen düşer.
            Impersonator = await db.Users.FirstOrDefaultAsync(u => u.Id == adminId && u.IsActive && u.Role == UserRole.Admin)
                           ?? throw new AppException(StatusCodes.Status401Unauthorized, "Yönetici oturumu geçersiz; yeniden giriş yapın.");
            ImpersonationReason = http.HttpContext?.User.FindFirstValue(ImpersonationReasonClaim);
            allowPendingPasswordChange = true; // geçici şifreli hesaba da girilebilir; şifreyi yönetici değiştiremez
        }
        // Aktif panel belirteçteki rol: tüm yetki kontrolleri (me.Role) o panele göre çalışır. Hesapta olmayan rol reddedilir.
        MyRoles = me.Roles();
        if (Enum.TryParse<UserRole>(http.HttpContext?.User.FindFirstValue(ClaimTypes.Role), out var active) && active != me.Role)
        {
            if (!MyRoles.Contains(active)) throw new AppException(StatusCodes.Status401Unauthorized, "Rolünüz değişti; yeniden giriş yapın.");
            ActAs(db, me, active);
        }
        return Checked(me, allowPendingPasswordChange);
    }

    /// <summary>Kullanıcıyı yalnız bu istek için başka panelin rolüyle gösterir; değişiklik izlenmez, veritabanındaki ana rol yazılmaz.</summary>
    public static void ActAs(AppDbContext db, User u, UserRole role)
    {
        var p = db.Entry(u).Property(x => x.Role);
        p.CurrentValue = role;
        p.OriginalValue = role;
        p.IsModified = false;
    }

    /// <summary>Oturumdaki hesabın girebildiği paneller (MeAsync sonrası).</summary>
    public IReadOnlyList<UserRole> MyRoles { get; private set; } = [];

    static User Checked(User u, bool allowPendingPasswordChange) =>
        u.MustChangePassword && !allowPendingPasswordChange ? throw AppException.Forbidden("Devam etmek için önce geçici şifrenizi değiştirin.") : u;

    public static IQueryable<Course> Readable(IQueryable<Course> courses, User u) => u.Role switch
    {
        UserRole.Admin => courses,
        UserRole.Dean => courses.Where(c => c.Department.FacultyId == u.FacultyId),
        UserRole.DepartmentHead => courses.Where(c => c.DepartmentId == u.DepartmentId),
        _ => courses.Where(c => c.InstructorId == u.Id || c.CoInstructorId == u.Id || c.Assistants.Any(a => a.UserId == u.Id)),
    };

    /// <summary>Dekan ve bölüm başkanı öğrenci düzeyindeki veriyi (ad, numara, puan) görmez; yalnız toplu analizleri görür.</summary>
    public static bool Supervises(User u) => u.Role is UserRole.Dean or UserRole.DepartmentHead;

    /// <summary>Bölüm başkanı bir sınavın analizini yalnız öğretim elemanı kendisine gönderdikten sonra görür.</summary>
    public static bool CanSeeAnalysis(User u, Exam e) => u.Role != UserRole.DepartmentHead || e.AnalysisSentAt is not null;

    /// <summary>Sorumlu: dersin öğretim elemanı ya da ikinci öğretim elemanı (eşit yetki).</summary>
    public static bool IsResponsible(User u, Course c) => u.Role == UserRole.Instructor && (c.InstructorId == u.Id || c.CoInstructorId == u.Id);

    public static bool CanEdit(User u, Course c) => IsResponsible(u, c) || (u.Role == UserRole.Instructor && c.Assistants.Any(a => a.UserId == u.Id));

    public async Task<IQueryable<Course>> ReadableCoursesAsync() => Readable(db.Courses, await MeAsync());

    public async Task EnsureCanEditAsync(Course c)
    {
        if (!CanEdit(await MeAsync(), c))
            throw AppException.Forbidden("Bu dersi yalnız dersin öğretim elemanı ve yardımcıları değiştirebilir; görüntüleme yetkiniz salt okunurdur.");
        await EnsureTermOpenAsync(c);
    }

    public async Task EnsureResponsibleAsync(Course c)
    {
        if (!IsResponsible(await MeAsync(), c))
            throw AppException.Forbidden("Bu işlemi yalnız dersin sorumlu öğretim elemanı yapabilir.");
        await EnsureTermOpenAsync(c);
    }

    // ---------- Dönem ----------

    TermLookup? terms;

    /// <summary>Kaydı olan dönemler ve bölüm→fakülte eşlemesi (istek başına bir kez okunur); kaydı olmayan dönem açıktır.</summary>
    public async Task<TermLookup> TermsAsync() => terms ??= new TermLookup(
        await db.AcademicTerms.AsNoTracking().ToListAsync(), await db.Departments.ToDictionaryAsync(d => d.Id, d => d.FacultyId));

    public void ForgetTerms() => terms = null;

    public async Task<TermStatus> TermStatusAsync(Course c) => (await TermsAsync()).StatusOf(c.AcademicYear, c.Season, c.DepartmentId);

    /// <summary>Kapalı ya da arşivlenmiş dönemin dersi kimse tarafından değiştirilemez (sınav, not, ÖÇ, atama).</summary>
    public async Task EnsureTermOpenAsync(Course c) => await EnsureTermOpenAsync(c.AcademicYear, c.Season, c.DepartmentId);

    public async Task EnsureTermOpenAsync(string year, TermSeason season, int departmentId)
    {
        var status = (await TermsAsync()).StatusOf(year, season, departmentId);
        if (status != TermStatus.Open)
            throw AppException.Forbidden($"{year} {SeasonName(season)} dönemi {(status == TermStatus.Archived ? "arşivlendi" : "kapatıldı")}; dersleri salt okunurdur.");
    }

    public static string SeasonName(TermSeason s) => s == TermSeason.Spring ? "Bahar" : "Güz";
}

/// <summary>
/// Dönem kaydı arama: önce dersin fakültesine ait kayıt (dekanın kapattığı), yoksa tüm fakülteler için olan kayıt (FacultyId null).
/// </summary>
public sealed record TermLookup(List<AcademicTerm> All, Dictionary<int, int> FacultyOf)
{
    public AcademicTerm? Find(string year, TermSeason season, int departmentId)
    {
        var f = FacultyOf.GetValueOrDefault(departmentId);
        return All.FirstOrDefault(t => t.AcademicYear == year && t.Season == season && t.FacultyId == f)
               ?? All.FirstOrDefault(t => t.AcademicYear == year && t.Season == season && t.FacultyId == null);
    }

    public TermStatus StatusOf(string year, TermSeason season, int departmentId) => Find(year, season, departmentId)?.Status ?? TermStatus.Open;
}
