using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>Admin paneli: fakülte/bölüm, kullanıcı ve rol ataması, ders-eğitmen ataması, notlandırma ve optik ayarları.</summary>
public class AdminService(AppDbContext db, AccessService access, MailService mail, AuditService audit)
{
    // ---------- Fakülte / bölüm ----------

    /// <summary>
    /// Yönerge: dekanlık bölümleri tanımlar ve bölüm başkanı atar. Dekan yalnız kendi fakültesinde çalışır; fakülte tanımı ve
    /// admin/dekan hesapları admindedir. Admin değilse ve fakülte dışıysa 403.
    /// </summary>
    async Task<User> FacultyManagerAsync(int? facultyId = null)
    {
        var me = await access.MeAsync();
        if (me.Role == UserRole.Admin) return me;
        if (me.Role != UserRole.Dean || (facultyId is not null && facultyId != me.FacultyId))
            throw AppException.Forbidden("Bu işlemi yalnız admin ya da fakültenin dekanı yapabilir.");
        return me;
    }

    async Task<int?> FacultyOfDepartmentAsync(int? departmentId) =>
        departmentId is null ? null : await db.Departments.Where(d => d.Id == departmentId).Select(d => (int?)d.FacultyId).FirstOrDefaultAsync();

    public async Task<List<FacultyDto>> FacultiesAsync()
    {
        var me = await FacultyManagerAsync();
        var only = me.Role == UserRole.Dean ? me.FacultyId : null; // dekan yalnız kendi fakültesini görür
        return (await db.Faculties.Include(f => f.Departments).Where(f => only == null || f.Id == only).OrderBy(f => f.Code).ToListAsync())
        .Select(f => new FacultyDto(f.Id, f.Code, f.Name,
            f.Departments.OrderBy(d => d.Code).Select(d => new DepartmentDto(d.Id, d.FacultyId, d.Code, d.Name, d.BolognaProgramName)).ToList()))
        .ToList();
    }

    public async Task SaveFacultyAsync(int? id, SaveFacultyRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name)) throw AppException.BadRequest("Fakülte kodu ve adı zorunludur.");
        var code = req.Code.Trim();
        if (await db.Faculties.AnyAsync(f => f.Code == code && f.Id != id)) throw AppException.Conflict("Bu kodla kayıtlı fakülte var.");
        var f = id is null ? db.Faculties.Add(new Faculty()).Entity : await db.Faculties.FindAsync(id) ?? throw AppException.NotFound();
        f.Code = code;
        f.Name = req.Name.Trim();
        await db.SaveChangesAsync();
    }

    public async Task SaveDepartmentAsync(int? id, SaveDepartmentRequest req)
    {
        await FacultyManagerAsync(req.FacultyId);
        if (id is not null) await FacultyManagerAsync(await FacultyOfDepartmentAsync(id) ?? throw AppException.NotFound());
        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name)) throw AppException.BadRequest("Bölüm kodu ve adı zorunludur.");
        if (!await db.Faculties.AnyAsync(f => f.Id == req.FacultyId)) throw AppException.BadRequest("Fakülte bulunamadı.");
        var code = req.Code.Trim();
        if (await db.Departments.AnyAsync(d => d.FacultyId == req.FacultyId && d.Code == code && d.Id != id))
            throw AppException.Conflict("Bu fakültede aynı kodla bölüm var.");
        var d = id is null ? db.Departments.Add(new Department()).Entity : await db.Departments.FindAsync(id) ?? throw AppException.NotFound();
        if (id is not null && d.FacultyId != req.FacultyId && await db.Courses.AnyAsync(c => c.DepartmentId == id))
            throw AppException.BadRequest("Dersleri olan bölüm başka fakülteye taşınamaz.");
        d.FacultyId = req.FacultyId;
        d.Code = code;
        d.Name = req.Name.Trim();
        await db.SaveChangesAsync();
    }

    public async Task DeleteDepartmentAsync(int id)
    {
        await FacultyManagerAsync(await FacultyOfDepartmentAsync(id) ?? throw AppException.NotFound());
        if (await db.Courses.AnyAsync(c => c.DepartmentId == id) || await db.Users.AnyAsync(u => u.DepartmentId == id))
            throw AppException.BadRequest("Bölüme bağlı ders ya da kullanıcı varken silinemez.");
        await db.Departments.Where(d => d.Id == id).ExecuteDeleteAsync();
    }

    public async Task DeleteFacultyAsync(int id)
    {
        if (await db.Departments.AnyAsync(d => d.FacultyId == id) || await db.Users.AnyAsync(u => u.FacultyId == id))
            throw AppException.BadRequest("Bölümü ya da kullanıcısı olan fakülte silinemez.");
        await db.Faculties.Where(f => f.Id == id).ExecuteDeleteAsync();
    }

    // ---------- Kullanıcılar ve roller ----------

    IQueryable<User> UsersWithScope => db.Users.Include(u => u.Department).ThenInclude(d => d!.Faculty).Include(u => u.Faculty);

    /// <summary>Admin herkesi, dekan kendi fakültesinin bölüm başkanı ve öğretim elemanlarını görür.</summary>
    public async Task<List<UserDto>> UsersAsync()
    {
        var me = await FacultyManagerAsync();
        return (await UsersWithScope
                .Where(u => me.Role == UserRole.Admin || (u.Role != UserRole.Admin && u.Role != UserRole.Dean && u.Department!.FacultyId == me.FacultyId))
                .OrderBy(u => u.Role).ThenBy(u => u.FullName).ToListAsync())
            .Select(u => AuthService.ToDto(u)).ToList();
    }

    /// <summary>Dekan yalnız kendi fakültesindeki bölüm başkanı/öğretim elemanı hesaplarını açar, değiştirir, siler.</summary>
    async Task EnsureDeanMayManageAsync(User me, UserRole role, int? departmentId, User? target = null)
    {
        if (me.Role != UserRole.Dean) return;
        if (role is not (UserRole.DepartmentHead or UserRole.Instructor)
            || (target is not null && (target.Role is not (UserRole.DepartmentHead or UserRole.Instructor) || await FacultyOfDepartmentAsync(target.DepartmentId) != me.FacultyId))
            || await FacultyOfDepartmentAsync(departmentId) != me.FacultyId)
            throw AppException.Forbidden("Dekan yalnız kendi fakültesinin bölüm başkanı ve öğretim elemanı hesaplarını yönetir.");
    }

    /// <summary>
    /// Rol kapsamını doğrular ve normalleştirir: dekan → fakülte; bölüm başkanı ve öğretim elemanı → bölüm (fakültesi bölümden);
    /// admin → kapsamsız. Bir bölümde tek aktif bölüm başkanı, bir fakültede tek aktif dekan olabilir.
    /// </summary>
    async Task<(int? FacultyId, int? DepartmentId)> ScopeAsync(UserRole role, int? facultyId, int? departmentId, int? userId, bool active, bool alsoInstructor = false)
    {
        if (alsoInstructor && role is not (UserRole.Dean or UserRole.DepartmentHead))
            throw AppException.BadRequest("\"Ayrıca ders veriyor\" yalnız bölüm başkanı ve dekan için seçilir.");
        switch (role)
        {
            case UserRole.Admin:
                return (null, null);
            case UserRole.Dean:
                if (facultyId is null || !await db.Faculties.AnyAsync(f => f.Id == facultyId)) throw AppException.BadRequest("Dekan için fakülte seçin.");
                if (active && await db.Users.AnyAsync(u => u.Role == UserRole.Dean && u.FacultyId == facultyId && u.IsActive && u.Id != userId))
                    throw AppException.Conflict("Bu fakültenin aktif bir dekanı zaten var; önce onu pasifleştirin.");
                if (!alsoInstructor) return (facultyId, null);
                // Ders veren dekan dersleri bir bölümde verir: bölüm, dekanın fakültesinden olmalı.
                if (departmentId is null || !await db.Departments.AnyAsync(d => d.Id == departmentId && d.FacultyId == facultyId))
                    throw AppException.BadRequest("Ders veren dekan için fakültesinden, dersleri verdiği bölümü seçin.");
                return (facultyId, departmentId);
            default:
                var dept = await db.Departments.FirstOrDefaultAsync(d => d.Id == departmentId)
                           ?? throw AppException.BadRequest("Bölüm başkanı ve öğretim elemanı için bölüm seçin.");
                if (role == UserRole.DepartmentHead && active &&
                    await db.Users.AnyAsync(u => u.Role == UserRole.DepartmentHead && u.DepartmentId == dept.Id && u.IsActive && u.Id != userId))
                    throw AppException.Conflict("Bu bölümün aktif bir bölüm başkanı zaten var; önce onu pasifleştirin.");
                return (dept.FacultyId, dept.Id);
        }
    }

    /// <summary>
    /// Hesap şifresiz açılır: sistem geçici şifre üretip kurumsal e-postaya gönderir, kullanıcı ilk girişte kendi şifresini belirler.
    /// Admin her rolü açar; bölüm başkanı yalnız kendi bölümüne öğretim elemanı açar.
    /// </summary>
    public async Task<UserDto> CreateUserAsync(CreateUserRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role == UserRole.DepartmentHead) req = req with { Role = UserRole.Instructor, FacultyId = null, DepartmentId = me.DepartmentId, AlsoInstructor = false };
        else if (me.Role == UserRole.Dean) await EnsureDeanMayManageAsync(me, req.Role, req.DepartmentId);
        else if (me.Role != UserRole.Admin) throw AppException.Forbidden();
        var email = req.Email.Trim().ToLower();
        if (!email.Contains('@')) throw AppException.BadRequest("Geçerli bir e-posta girin.");
        if (string.IsNullOrWhiteSpace(req.FullName)) throw AppException.BadRequest("Ad soyad zorunludur.");
        if (await db.Users.AnyAsync(u => u.Email == email)) throw AppException.Conflict("Bu e-posta ile kayıtlı kullanıcı var.");
        var (facultyId, departmentId) = await ScopeAsync(req.Role, req.FacultyId, req.DepartmentId, null, active: true, req.AlsoInstructor);
        var user = new User
        {
            Email = email, FullName = req.FullName.Trim(),
            Role = req.Role, FacultyId = facultyId, DepartmentId = departmentId, MustChangePassword = true, AlsoInstructor = req.AlsoInstructor,
        };
        var temp = AuthService.TemporaryPassword();
        user.PasswordHash = AuthService.Hash(user, temp);
        // Önce e-posta: gönderilemezse kullanıcı şifresini hiç öğrenemeyeceği için hesap kaydedilmez.
        try
        {
            await mail.SendAsync(email, "Sınav Değerlendirme Sistemi — hesabınız açıldı",
                $"Merhaba {user.FullName},\n\nSınav Değerlendirme Sistemi'nde hesabınız açıldı.\nGiriş: {mail.AppUrl}/giris\nE-posta: {email}\nGeçici şifre: {temp}\n\n" +
                "İlk girişte kendi şifrenizi belirlemeniz istenecek.");
        }
        catch (Exception ex) when (ex is System.Net.Mail.SmtpException or IOException)
        {
            throw new AppException(StatusCodes.Status502BadGateway, "Hesap bilgileri e-postayla gönderilemedi; hesap açılmadı. E-posta ayarlarını kontrol edin.");
        }
        db.Users.Add(user);
        await audit.AddAsync("Kullanıcı açıldı", subject: $"{user.FullName} <{email}>", newValue: user.Role.ToString(), departmentId: departmentId, facultyId: facultyId);
        await db.SaveChangesAsync();
        return AuthService.ToDto(await UsersWithScope.FirstAsync(u => u.Id == user.Id));
    }

    public async Task<UserDto> UpdateUserAsync(int id, UpdateUserRequest req)
    {
        var me = await FacultyManagerAsync();
        var user = await db.Users.FindAsync(id) ?? throw AppException.NotFound();
        await EnsureDeanMayManageAsync(me, req.Role, req.DepartmentId, user);
        if (id == me.Id && (req.Role != UserRole.Admin || !req.IsActive))
            throw AppException.BadRequest("Kendi admin rolünüzü kaldıramaz ya da hesabınızı pasifleştiremezsiniz.");
        var (facultyId, departmentId) = await ScopeAsync(req.Role, req.FacultyId, req.DepartmentId, id, req.IsActive, req.AlsoInstructor);
        // Öğretim elemanı bölüm başkanı/dekan olunca "ayrıca ders veriyor" ile derslerini korur; ders vermeyi bırakan ya da
        // bölümü değişen hocanın dersleri önce başkasına atanmalı.
        var teachesAfter = req.Role == UserRole.Instructor || (req.AlsoInstructor && (req.Role is UserRole.Dean or UserRole.DepartmentHead));
        if (user.Roles().Contains(UserRole.Instructor) && (!teachesAfter || departmentId != user.DepartmentId)
            && await db.Courses.AnyAsync(c => c.InstructorId == id || c.CoInstructorId == id))
            throw AppException.BadRequest(teachesAfter
                ? "Dersleri olan öğretim elemanının bölümü değiştirilemez."
                : "Dersleri olan öğretim elemanı ders vermeyi bırakamaz; önce dersleri başka bir öğretim elemanına atayın ya da \"Ayrıca ders veriyor\"u işaretleyin.");
        string State(UserRole r, int? f, int? d, bool active, bool teaches) =>
            $"{r}{(teaches && r != UserRole.Instructor ? " + öğretim elemanı" : "")}, fakülte {f?.ToString() ?? "-"}, bölüm {d?.ToString() ?? "-"}, {(active ? "aktif" : "pasif")}";
        var before = State(user.Role, user.FacultyId, user.DepartmentId, user.IsActive, user.AlsoInstructor);
        var after = State(req.Role, facultyId, departmentId, req.IsActive, req.AlsoInstructor);
        if (before != after)
            await audit.AddAsync("Kullanıcı rolü/kapsamı değişti", subject: $"{user.FullName} <{user.Email}>", oldValue: before, newValue: after,
                departmentId: departmentId ?? user.DepartmentId, facultyId: facultyId ?? user.FacultyId);
        user.FullName = req.FullName.Trim();
        user.Role = req.Role;
        user.FacultyId = facultyId;
        user.DepartmentId = departmentId;
        user.IsActive = req.IsActive;
        user.AlsoInstructor = req.AlsoInstructor && (req.Role is UserRole.Dean or UserRole.DepartmentHead);
        await db.SaveChangesAsync();
        return AuthService.ToDto(await UsersWithScope.FirstAsync(u => u.Id == id));
    }

    public async Task DeleteUserAsync(int id)
    {
        var me = await FacultyManagerAsync();
        if (id == me.Id) throw AppException.BadRequest("Kendi hesabınızı silemezsiniz.");
        if (me.Role == UserRole.Dean && await db.Users.FindAsync(id) is { } t) await EnsureDeanMayManageAsync(me, t.Role, t.DepartmentId, t);
        if (await db.Courses.AnyAsync(c => c.InstructorId == id || c.CoInstructorId == id))
            throw AppException.BadRequest("Bu kullanıcıya atanmış dersler var; önce dersleri başka bir öğretim elemanına atayın ya da hesabı pasifleştirin.");
        var target = await db.Users.FindAsync(id) ?? throw AppException.NotFound();
        await audit.AddAsync("Kullanıcı silindi", subject: $"{target.FullName} <{target.Email}>", oldValue: target.Role.ToString(),
            departmentId: target.DepartmentId, facultyId: target.FacultyId);
        await db.SaveChangesAsync();
        await db.PasswordResetRequests.Where(r => r.ResolvedById == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.ResolvedById, (int?)null));
        await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
    }

    // ---------- Dersler ----------

    public async Task<List<CourseDto>> CoursesAsync()
    {
        var me = await access.MeAsync();
        return (await db.Courses.Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Department)
                .OrderByDescending(c => c.AcademicYear).ThenBy(c => c.Code).ToListAsync())
            .Select(c => CourseService.ToDto(c, me)).ToList();
    }

    // ---------- Notlandırma yönetmeliği ----------

    /// <summary>Dekan kendi fakültesinin kuralını görür; admin <paramref name="facultyId"/> ile seçer (null genel kural).</summary>
    public async Task<GradingSettingsDto> GradingAsync(int? facultyId = null, string? year = null, TermSeason? season = null)
    {
        var me = await access.MeAsync();
        var fid = me.Role == UserRole.Dean ? me.FacultyId : facultyId;
        // Gösterilen: istenen (yoksa şu anki) dönemde geçerli sürüm (ileri tarihli sürümler dönem gelince devreye girer).
        var rules = await db.GradingSettings.AsNoTracking().ToListAsync();
        var g = TermService.Pick(rules, fid, year ?? CourseService.CurrentAcademicYear(), season ?? CourseService.CurrentSeason());
        return GradingDto(g, fid);
    }

    static GradingSettingsDto GradingDto(GradingSettings g, int? fid) =>
        new(g.MidtermWeight, g.FinalWeight, g.PassThreshold, LetterGrades.ParseScale(g.LetterScale), g.OutcomeTarget,
            fid, Inherited: fid is not null && g.FacultyId is null, g.EffectiveYear, g.EffectiveSeason);

    /// <summary>Fakültenin ve genel kuralın bütün sürümleri, en yeni yürürlük önce.</summary>
    public async Task<List<GradingSettingsDto>> GradingVersionsAsync(int? facultyId = null)
    {
        var me = await access.MeAsync();
        var fid = me.Role == UserRole.Dean ? me.FacultyId : facultyId;
        return (await db.GradingSettings.AsNoTracking().Where(g => g.FacultyId == fid || g.FacultyId == null).ToListAsync())
            .OrderByDescending(g => g.EffectiveYear ?? "").ThenByDescending(g => g.EffectiveSeason ?? 0).ThenByDescending(g => g.Id)
            .Select(g => GradingDto(g, fid) with { Inherited = g.FacultyId is null }).ToList();
    }

    /// <summary>
    /// Admin ya da dekan yeni sürüm kaydeder: yürürlük dönemi (varsayılan şu anki dönem) ve sonrasına uygulanır, önceki dönemler değişmez;
    /// aynı fakülte + yürürlük dönemi için yeniden kaydedilirse o sürüm güncellenir. Denetim kaydına yazılır.
    /// </summary>
    public async Task<GradingSettingsDto> SaveGradingAsync(GradingSettingsDto req)
    {
        var me = await access.MeAsync();
        if (me.Role is not (UserRole.Admin or UserRole.Dean))
            throw AppException.Forbidden("Notlandırma yönetmeliğini yalnız admin ya da dekan değiştirebilir.");
        // Dekan yalnız kendi fakültesinin kuralını yazar (istekteki fakülte yok sayılır); admin genel ya da seçtiği fakülteyi.
        var fid = me.Role == UserRole.Dean ? me.FacultyId : req.FacultyId;
        if (fid is not null && !await db.Faculties.AnyAsync(f => f.Id == fid)) throw AppException.BadRequest("Fakülte bulunamadı.");
        if (req.MidtermWeight + req.FinalWeight != 100) throw AppException.BadRequest("Vize ve final ağırlıklarının toplamı 100 olmalıdır.");
        if (req.Scale.Count < 2 || req.Scale.Any(b => b.Min < 0 || b.Min > 100 || string.IsNullOrWhiteSpace(b.Letter)))
            throw AppException.BadRequest("Harf notu ölçeği geçersiz.");
        if (req.Scale.Min(b => b.Min) != 0) throw AppException.BadRequest("En düşük harf notunun alt sınırı 0 olmalıdır.");
        if (req.Scale.Select(b => b.Min).Distinct().Count() != req.Scale.Count) throw AppException.BadRequest("Harf notu alt sınırları birbirinden farklı olmalıdır.");
        if (req.PassThreshold is < 0 or > 100) throw AppException.BadRequest("Geçme eşiği 0-100 arasında olmalıdır.");
        if (req.OutcomeTarget is < 1 or > 100) throw AppException.BadRequest("ÖÇ hedefi 1-100 arasında olmalıdır.");
        var year = string.IsNullOrWhiteSpace(req.EffectiveYear) ? CourseService.CurrentAcademicYear() : req.EffectiveYear.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(year, @"^\d{4}-\d{4}$")) throw AppException.BadRequest("Yürürlük yılı 2026-2027 biçiminde olmalıdır.");
        var season = req.EffectiveSeason ?? (req.EffectiveYear is null ? CourseService.CurrentSeason() : TermSeason.Fall);
        var all = await db.GradingSettings.ToListAsync();
        var g = all.FirstOrDefault(x => x.FacultyId == fid && x.EffectiveYear == year && x.EffectiveSeason == season);
        // Karşılaştırma ve yeni sürümün başlangıcı: o dönemde şimdiye dek geçerli olan sürüm.
        var prev = g ?? TermService.Pick(all, fid, year, season);
        if (g is null)
        {
            g = db.GradingSettings.Add(new GradingSettings
            {
                FacultyId = fid, EffectiveYear = year, EffectiveSeason = season, MidtermWeight = prev.MidtermWeight, FinalWeight = prev.FinalWeight,
                PassThreshold = prev.PassThreshold, OutcomeTarget = prev.OutcomeTarget, LetterScale = prev.LetterScale,
            }).Entity;
        }
        var term = $"{year} {AccessService.SeasonName(season)}";
        await audit.AddAsync("Notlandırma yönetmeliği değişti", subject: $"{(fid is null ? "Genel" : (await db.Faculties.FindAsync(fid))!.Name)} · yürürlük {term}", facultyId: fid,
            oldValue: $"vize %{prev.MidtermWeight}, final %{prev.FinalWeight}, geçme {prev.PassThreshold}, ÖÇ hedefi %{prev.OutcomeTarget}, {prev.LetterScale}",
            newValue: $"vize %{req.MidtermWeight}, final %{req.FinalWeight}, geçme {req.PassThreshold}, ÖÇ hedefi %{req.OutcomeTarget}, {LetterGrades.FormatScale(req.Scale)}",
            reason: $"Yeni sürüm {DateTime.Now:dd.MM.yyyy HH:mm} tarihinde kaydedildi; {term} ve sonraki dönemlere uygulanır. Önceki dönemler ile kapatılmış ya da arşivlenmiş dönemlerin dondurulan kuralı değişmez.");
        g.MidtermWeight = req.MidtermWeight;
        g.FinalWeight = req.FinalWeight;
        g.PassThreshold = req.PassThreshold;
        g.OutcomeTarget = req.OutcomeTarget;
        g.LetterScale = LetterGrades.FormatScale(req.Scale);
        await db.SaveChangesAsync();
        return await GradingAsync(fid);
    }

    // ---------- Optik form şablonları ----------

    static OpticSettingsDto ToDto(OpticFormSettings o) => new(o.Name, o.StudentNoStart, o.StudentNoEnd, o.ExamTypeStart, o.ExamTypeEnd,
        o.NameStart, o.NameEnd, o.BookletStart, o.BookletEnd, o.AnswersStart, o.FirstLineIsAnswerKey, o.AnswerKeyStudentNo, o.AnswersEnd,
        o.ExtraStart, o.ExtraEnd, o.ExtraLabel, o.IsActive, o.ExtraKind);

    /// <summary>Admin hepsini, dekan ortak şablonlarla kendi fakültesininkileri görür.</summary>
    public async Task<List<OpticTemplateDto>> OpticTemplatesAsync()
    {
        var me = await access.MeAsync();
        var pending = await db.OpticChangeRequests.Where(r => r.Status == ResetStatus.Pending).Select(r => r.TemplateId).ToListAsync();
        var faculties = await db.Faculties.ToDictionaryAsync(f => f.Id, f => f.Name);
        // Dekan için "aktif" fakültesinin seçimidir (seçim yoksa şablonun kendi işareti); admin şablonların işaretini görür.
        var chosen = me.Role == UserRole.Dean ? await db.Faculties.Where(f => f.Id == me.FacultyId).Select(f => f.ActiveOpticTemplateId).FirstOrDefaultAsync() : null;
        return (await db.OpticFormSettings.Where(t => me.Role == UserRole.Admin || t.FacultyId == null || t.FacultyId == me.FacultyId)
                .OrderBy(t => t.FacultyId != null).ThenBy(t => t.Id).ToListAsync())
            .Select(t => new OpticTemplateDto(t.Id, ToDto(t) with { IsActive = chosen is { } c ? t.Id == c : t.IsActive }, pending.Contains(t.Id), t.FacultyId,
                t.FacultyId is { } f ? faculties.GetValueOrDefault(f) : null, CanEditTemplate(me, t))).ToList();
    }

    /// <summary>Dekan kendi fakültesinin şablonunu değiştirir; ortak şablonu admin önerir, dekan onaylar.</summary>
    static bool CanEditTemplate(User me, OpticFormSettings t) => me.Role == UserRole.Admin || (me.Role == UserRole.Dean && t.FacultyId == me.FacultyId);

    /// <summary>
    /// Şablon değişikliği ve yeni şablon dekanlık onaylıdır: dekan kaydederse hemen uygulanır; admin kaydederse öneri olur ve
    /// aynı şablon için bekleyen eski önerinin yerini alır. <paramref name="templateId"/> null ise yeni şablondur.
    /// </summary>
    public async Task<OpticSaveResult> RequestOpticChangeAsync(int? templateId, OpticSettingsDto req)
    {
        var me = await access.MeAsync();
        if (me.Role is not (UserRole.Admin or UserRole.Dean)) throw AppException.Forbidden();
        req = req with { Name = req.Name.Trim(), AnswerKeyStudentNo = string.IsNullOrWhiteSpace(req.AnswerKeyStudentNo) ? null : req.AnswerKeyStudentNo.Trim() };
        if (req.Name.Length == 0) throw AppException.BadRequest("Şablona bir ad verin.");
        Validate(req);
        var current = templateId is null ? null : await db.OpticFormSettings.FirstOrDefaultAsync(t => t.Id == templateId)
                      ?? throw AppException.NotFound("Şablon bulunamadı.");
        if (current is not null && !CanEditTemplate(me, current))
            throw AppException.Forbidden("Bu şablon ortak ya da başka fakülteye ait; fakülteniz için yeni şablon ekleyin.");
        if (await db.OpticFormSettings.AnyAsync(t => t.Name == req.Name && t.Id != templateId))
            throw AppException.Conflict("Bu adla başka bir şablon var.");
        await db.OpticChangeRequests.Where(r => r.Status == ResetStatus.Pending && r.TemplateId == templateId).ExecuteDeleteAsync();
        if (me.Role == UserRole.Dean)
        {
            var reason = req.Reason?.Trim() ?? "";
            if (reason.Length < 5) throw AppException.BadRequest("Değişikliğin gerekçesini yazın (en az 5 karakter); işlem kaydına yazılır.");
            // Dekanın yeni şablonu kendi fakültesine özeldir. "Aktif" şablonun işareti değil fakültenin seçimidir (aşağıda).
            var o = await ApplyTemplateAsync(templateId, req with { IsActive = false }, " (dekan)", me.FacultyId, reason);
            await db.SaveChangesAsync();
            var faculty = await db.Faculties.FirstAsync(f => f.Id == me.FacultyId);
            if (req.IsActive) faculty.ActiveOpticTemplateId = o.Id;
            else if (faculty.ActiveOpticTemplateId == o.Id) faculty.ActiveOpticTemplateId = null;
            await db.SaveChangesAsync();
            return new OpticSaveResult(true);
        }
        db.OpticChangeRequests.Add(new OpticChangeRequest { TemplateId = templateId, SettingsJson = JsonSerializer.Serialize(req), RequestedById = me.Id });
        await db.SaveChangesAsync();
        return new OpticSaveResult(false);
    }

    async Task<OpticFormSettings> ApplyTemplateAsync(int? templateId, OpticSettingsDto req, string note = "", int? newFacultyId = null, string? reason = null)
    {
        var o = templateId is { } tid ? await db.OpticFormSettings.FirstAsync(t => t.Id == tid) : db.OpticFormSettings.Add(new OpticFormSettings { FacultyId = newFacultyId }).Entity;
        await audit.AddAsync((templateId is null ? "Optik şablonu eklendi" : "Optik şablonu değişti") + note, subject: req.Name,
            oldValue: templateId is null ? null : JsonSerializer.Serialize(ToDto(o)), newValue: JsonSerializer.Serialize(req with { Reason = null }), reason: reason);
        Apply(o, req);
        // Aynı kapsamda (ortak ya da aynı fakülte) tek aktif şablon: yenisi aktifse eskisi bırakılır.
        if (req.IsActive)
            foreach (var other in (await db.OpticFormSettings.Where(t => t.FacultyId == o.FacultyId && t.IsActive).ToListAsync()).Where(t => t != o))
                other.IsActive = false;
        return o;
    }

    /// <summary>
    /// Dekan fakültesinin aktif optik şablonunu değiştirir (ortak şablonlardan da seçebilir; şablona dokunmaz, başka fakülteyi etkilemez).
    /// Onay gerekmez ama gerekçe zorunludur ve işlem kaydına yazılır. <paramref name="templateId"/> null: otomatik (en iyi eşleşen).
    /// </summary>
    public async Task SetActiveTemplateAsync(int? templateId, string? reason)
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.Dean) throw AppException.Forbidden("Fakültenin aktif optik formunu yalnız dekan seçer.");
        reason = reason?.Trim() ?? "";
        if (reason.Length < 5) throw AppException.BadRequest("Değişikliğin gerekçesini yazın (en az 5 karakter); işlem kaydına yazılır.");
        var faculty = await db.Faculties.FirstAsync(f => f.Id == me.FacultyId);
        var all = await db.OpticFormSettings.Where(t => t.FacultyId == null || t.FacultyId == me.FacultyId).ToListAsync();
        var target = templateId is null ? null : all.FirstOrDefault(t => t.Id == templateId) ?? throw AppException.NotFound("Şablon bulunamadı ya da fakülteniz için kullanılamaz.");
        string Name(int? id) => id is null ? "Otomatik (en iyi eşleşen)" : all.FirstOrDefault(t => t.Id == id)?.Name ?? $"#{id}";
        if (faculty.ActiveOpticTemplateId == templateId) return;
        await audit.AddAsync("Aktif optik formu değişti", subject: faculty.Name, oldValue: Name(faculty.ActiveOpticTemplateId), newValue: Name(templateId), reason: reason, facultyId: faculty.Id);
        faculty.ActiveOpticTemplateId = target?.Id;
        await db.SaveChangesAsync();
    }

    /// <summary>Örnek dosyayı verilen (henüz kaydedilmemiş) ayarlarla, sınav yüklemesindeki okuyucuyla okur.</summary>
    public async Task<OpticPreviewDto> OpticPreviewAsync(OpticPreviewRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role is not (UserRole.Admin or UserRole.Dean)) throw AppException.Forbidden();
        Validate(req.Settings);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(req.ContentBase64); }
        catch (FormatException) { throw AppException.BadRequest("Örnek dosya okunamadı."); }
        if (bytes.Length > 2_000_000) throw AppException.BadRequest("Örnek dosya en çok 2 MB olabilir.");
        var text = OpticParser.Decode(bytes);
        var s = new OpticFormSettings();
        Apply(s, req.Settings);
        var parsed = OpticParser.Parse(text, s);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var keyLines = Enumerable.Range(1, lines.Length)
            .Where(n => !string.IsNullOrWhiteSpace(lines[n - 1]) && !parsed.Records.Any(r => r.Line == n)).Take(20).ToList();
        return new OpticPreviewDto(
            lines.Take(20).ToList(),
            parsed.Records.Take(50).Select(r => new OpticPreviewRowDto(r.Line, r.StudentNo, r.FullName, r.ExamType, r.Booklet, r.Answers, r.Extra)).ToList(),
            parsed.Records.Count, parsed.Keys, keyLines);
    }

    /// <summary>Admin önerileri: ortak şablona ya da yeni ortak şablona her dekan, fakülte şablonuna o fakültenin dekanı karar verir.</summary>
    public async Task<List<OpticChangeDto>> PendingOpticChangesAsync()
    {
        var me = await access.MeAsync();
        var current = await db.OpticFormSettings.ToDictionaryAsync(t => t.Id);
        return (await db.OpticChangeRequests.Include(r => r.RequestedBy).Where(r => r.Status == ResetStatus.Pending).ToListAsync())
            .Where(r => me.Role != UserRole.Dean || r.TemplateId is not { } tid || !current.TryGetValue(tid, out var t) || t.FacultyId == null || t.FacultyId == me.FacultyId)
            .Select(r => new OpticChangeDto(r.Id, r.TemplateId, r.TemplateId is { } id && current.TryGetValue(id, out var t) ? ToDto(t) : null,
                JsonSerializer.Deserialize<OpticSettingsDto>(r.SettingsJson)!, r.RequestedBy.FullName, r.RequestedAt))
            .ToList();
    }

    /// <summary>Ortak şablon önerisini herhangi bir dekan, fakülte şablonu önerisini yalnız o fakültenin dekanı sonuçlandırır.</summary>
    public async Task ResolveOpticChangeAsync(int id, bool approve)
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.Dean) throw AppException.Forbidden("Optik form değişikliğini yalnız dekan onaylayabilir.");
        var r = await db.OpticChangeRequests.FirstOrDefaultAsync(x => x.Id == id && x.Status == ResetStatus.Pending)
                ?? throw AppException.NotFound("Bekleyen talep bulunamadı.");
        if (r.TemplateId is { } tid && await db.OpticFormSettings.AnyAsync(t => t.Id == tid && t.FacultyId != null && t.FacultyId != me.FacultyId))
            throw AppException.Forbidden("Bu şablon başka bir fakülteye ait; o fakültenin dekanı karar verir.");
        if (approve)
        {
            var req = JsonSerializer.Deserialize<OpticSettingsDto>(r.SettingsJson)!;
            if (await db.OpticFormSettings.AnyAsync(t => t.Name == req.Name && t.Id != r.TemplateId))
                throw AppException.Conflict("Bu adla başka bir şablon onaylanmış; öneri yeniden yapılmalı.");
            await ApplyTemplateAsync(r.TemplateId, req);
        }
        r.Status = approve ? ResetStatus.Approved : ResetStatus.Rejected;
        r.ResolvedById = me.Id;
        r.ResolvedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    static void Validate(OpticSettingsDto req)
    {
        if (!req.FirstLineIsAnswerKey && string.IsNullOrWhiteSpace(req.AnswerKeyStudentNo))
            throw AppException.BadRequest("Cevap anahtarı nerede? İlk satırı anahtar sayın ya da anahtar satırlarının numarasını girin (ör. 000000000).");
        var ranges = new List<(int Start, int End)> { (req.StudentNoStart, req.StudentNoEnd), (req.ExamTypeStart, req.ExamTypeEnd), (req.NameStart, req.NameEnd) };
        var hasBooklet = req.BookletStart >= 0;
        if (hasBooklet) ranges.Add((req.BookletStart, req.BookletEnd));
        if (req.ExtraStart >= 0) ranges.Add((req.ExtraStart, req.ExtraEnd));
        if (req.ExtraLabel?.Trim().Length > 40) throw AppException.BadRequest("Ek alan adı en çok 40 karakter olabilir.");
        if (!string.IsNullOrEmpty(req.ExtraKind))
        {
            var kind = OpticExtraKinds.Find(req.ExtraKind) ?? throw AppException.BadRequest("Bilinmeyen ek alan türü.");
            var width = req.ExtraEnd - req.ExtraStart + 1;
            if (req.ExtraStart >= 0 && (width < kind.MinLength || width > kind.MaxLength))
                throw AppException.BadRequest($"{kind.Label} alanı {(kind.MinLength == kind.MaxLength ? $"{kind.MinLength}" : $"{kind.MinLength}-{kind.MaxLength}")} sütun olmalı ({kind.Hint}); şimdi {width} sütun.");
        }
        // Cevap bitişi verilirse cevaplar sıradan bir alandır (her yerde olabilir); verilmezse (-1) satır sonuna kadar okunur, en sonda olmalıdır.
        var answersFixed = req.AnswersEnd >= 0;
        if (answersFixed) ranges.Add((req.AnswersStart, req.AnswersEnd));
        if (ranges.Any(r => r.Start < 0 || r.End < r.Start) || req.AnswersStart < 0)
            throw AppException.BadRequest("Başlangıç indisi 0 veya daha büyük, bitiş indisi başlangıçtan küçük olmamalıdır (kitapçık alanı yoksa -1).");
        var overlap = ranges.SelectMany((a, i) => ranges.Skip(i + 1).Select(b => (a, b))).Any(p => p.a.Start <= p.b.End && p.b.Start <= p.a.End)
                      || (!answersFixed && ranges.Any(r => r.End >= req.AnswersStart));
        if (overlap) throw AppException.BadRequest("Alanlar çakışıyor; her alan ayrı sütunlarda olmalı. Cevapların bitişi boşsa cevaplar en sonda olmalıdır.");
    }

    static void Apply(OpticFormSettings o, OpticSettingsDto req)
    {
        var hasBooklet = req.BookletStart >= 0;
        o.Name = req.Name;
        o.StudentNoStart = req.StudentNoStart; o.StudentNoEnd = req.StudentNoEnd;
        o.ExamTypeStart = req.ExamTypeStart; o.ExamTypeEnd = req.ExamTypeEnd;
        o.NameStart = req.NameStart; o.NameEnd = req.NameEnd;
        o.BookletStart = hasBooklet ? req.BookletStart : -1; o.BookletEnd = hasBooklet ? req.BookletEnd : -1;
        o.ExtraStart = req.ExtraStart >= 0 ? req.ExtraStart : -1; o.ExtraEnd = req.ExtraStart >= 0 ? req.ExtraEnd : -1;
        o.ExtraKind = string.IsNullOrEmpty(req.ExtraKind) ? null : req.ExtraKind;
        // Ad verilmediyse türün adı; alan kapalıyken de ad korunur.
        o.ExtraLabel = !string.IsNullOrWhiteSpace(req.ExtraLabel) ? req.ExtraLabel.Trim() : OpticExtraKinds.Find(req.ExtraKind)?.Label;
        o.IsActive = req.IsActive;
        o.AnswersStart = req.AnswersStart;
        o.AnswersEnd = req.AnswersEnd >= 0 ? req.AnswersEnd : -1;
        o.FirstLineIsAnswerKey = req.FirstLineIsAnswerKey;
        o.AnswerKeyStudentNo = req.AnswerKeyStudentNo;
    }
}
