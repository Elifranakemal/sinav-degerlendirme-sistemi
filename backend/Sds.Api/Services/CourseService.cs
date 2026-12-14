using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>Dersler, öğrenme çıktıları, dersin öğrencileri ve dönem değerlendirmesi.</summary>
public class CourseService(AppDbContext db, AccessService access, AuditService audit, TermService terms)
{
    /// <summary>Dönemi kapalı dersin yazma bayrakları düşer (arayüz düzenleme düğmelerini gizler; sunucu yine de reddeder).</summary>
    public static CourseDto ToDto(Course c, User me, TermStatus term = TermStatus.Open) => new(
        c.Id, c.Code, c.Name, c.AcademicYear, c.DepartmentId, c.Department?.Name ?? "", c.InstructorId, c.Instructor?.FullName ?? "",
        AccessService.CanEdit(me, c) && term == TermStatus.Open, c.Active, AccessService.IsResponsible(me, c) && term == TermStatus.Open,
        c.CoInstructorId, c.CoInstructor?.FullName ?? "", c.Semester, c.TheoryHours, c.PracticeHours, c.Ects, c.Elective, c.Season, term,
        [c.MidtermShareOf(ExamType.Midterm), c.MidtermShareOf(ExamType.Midterm2), c.MidtermShareOf(ExamType.Midterm3)]);

    /// <summary>Dersin öğretim elemanları ("A" ya da "A · İkinci öğretim elemanı: B"); atanmamışsa "Atanmamış". Arayüzdeki teachers() ile aynı.</summary>
    public static string Teachers(Course c) =>
        c.Instructor is null ? "Atanmamış"
        : c.CoInstructor is null ? c.Instructor.FullName
        : $"{c.Instructor.FullName} · İkinci öğretim elemanı: {c.CoInstructor.FullName}";

    public static string CurrentAcademicYear()
    {
        var now = DateTime.Now;
        return now.Month >= 9 ? $"{now.Year}-{now.Year + 1}" : $"{now.Year - 1}-{now.Year}";
    }

    /// <summary>Aktif dönem: eylül-ocak güz, şubat-ağustos bahar.</summary>
    public static TermSeason CurrentSeason() => DateTime.Now.Month is >= 9 or 1 ? TermSeason.Fall : TermSeason.Spring;

    async Task<Course> ReadableAsync(int id, Func<IQueryable<Course>, IQueryable<Course>>? include = null)
    {
        var q = await access.ReadableCoursesAsync();
        q = q.Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Department);
        if (include is not null) q = include(q);
        return await q.FirstOrDefaultAsync(c => c.Id == id) ?? throw AppException.NotFound("Ders bulunamadı.");
    }

    /// <summary>Bölüm başkanı öğretim elemanlarının ders sayfalarını görmez; yalnız gönderilen analizleri ve genel bakışı görür.</summary>
    async Task<Course> PageAsync(int id, Func<IQueryable<Course>, IQueryable<Course>>? include = null)
    {
        if ((await access.MeAsync()).Role == UserRole.DepartmentHead) throw AppException.Forbidden("Bölüm başkanı ders sayfalarını görüntüleyemez; analizler 'Analiz Durumu' sayfasındadır.");
        return await ReadableAsync(id, include);
    }

    async Task<Course> EditableAsync(int id, Func<IQueryable<Course>, IQueryable<Course>>? include = null)
    {
        var c = await ReadableAsync(id, include);
        await access.EnsureCanEditAsync(c);
        return c;
    }

    async Task<Course> ResponsibleAsync(int id, Func<IQueryable<Course>, IQueryable<Course>>? include = null)
    {
        var c = await ReadableAsync(id, include);
        await access.EnsureResponsibleAsync(c);
        return c;
    }

    /// <param name="departmentId">Kapsam içinde bölüm süzgeci (admin/dekan bölüm ekranında).</param>
    public async Task<List<CourseDto>> ListAsync(string? year, int? departmentId = null)
    {
        var me = await access.MeAsync();
        var courses = await (await access.ReadableCoursesAsync())
            .Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Department)
            .Where(c => (year == null || c.AcademicYear == year) && (departmentId == null || c.DepartmentId == departmentId))
            .OrderBy(c => c.Code).ToListAsync();
        var termMap = await access.TermsAsync();
        return courses.Select(c => ToDto(c, me, termMap.StatusOf(c.AcademicYear, c.Season, c.DepartmentId))).ToList();
    }

    public async Task<List<string>> YearsAsync()
    {
        var years = await (await access.ReadableCoursesAsync()).Select(c => c.AcademicYear).Distinct().ToListAsync();
        var current = CurrentAcademicYear();
        if (!years.Contains(current)) years.Add(current);
        return years.OrderByDescending(y => y).ToList();
    }

    /// <summary>Öğretim elemanı dersi okulun ders koduyla kendi bölümüne kaydeder.</summary>
    public async Task<CourseDto> CreateAsync(CreateCourseRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.Instructor || me.DepartmentId is null)
            throw AppException.Forbidden("Ders kaydını yalnız bir bölüme bağlı öğretim elemanı yapabilir.");
        if (me.FullName.StartsWith(Sds.Api.Domain.User.ResearchAssistantTitle)) throw AppException.Forbidden("Araştırma görevlisi ders açamaz; derse yardımcı olarak atanır.");
        var code = req.Code.Trim();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(req.Name)) throw AppException.BadRequest("Ders kodu ve adı zorunludur.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(req.AcademicYear.Trim(), @"^\d{4}-\d{4}$"))
            throw AppException.BadRequest("Akademik yıl 2026-2027 biçiminde olmalıdır.");
        await access.EnsureTermOpenAsync(req.AcademicYear.Trim(), req.Season, me.DepartmentId.Value);
        if (await db.Courses.AnyAsync(c => c.Code == code && c.AcademicYear == req.AcademicYear.Trim() && c.InstructorId == me.Id))
            throw AppException.Conflict("Bu ders bu akademik yıl için zaten kayıtlı.");

        var course = new Course
        {
            Code = code.ToUpperInvariant(),
            Name = req.Name.Trim(),
            AcademicYear = req.AcademicYear.Trim(),
            Season = req.Season,
            DepartmentId = me.DepartmentId.Value,
            InstructorId = me.Id,
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();
        // Onay yok: ders hemen aktiftir, açılış işlem kaydına yazılır.
        await audit.AddAsync("Ders açıldı", course, reason: Note(req.Note));
        await db.SaveChangesAsync();
        return ToDto(await ReadableAsync(course.Id), me);
    }

    // ---------- Aktif / pasif ve atama ----------

    /// <summary>
    /// Bölüm başkanı (bölümünün dersi), admin ya da dersin öğretim elemanı dersi aktif/pasif yapar; gerekçe zorunludur ve işlem kaydına yazılır.
    /// Pasif derse sınav girilmez; genel bakış, analiz ve geçmiş yıllara girmez.
    /// </summary>
    public async Task SetActiveAsync(int id, SetCourseActiveRequest req)
    {
        var me = await access.MeAsync();
        var c = await ReadableAsync(id);
        if (me.Role is not (UserRole.DepartmentHead or UserRole.Admin) && !AccessService.IsResponsible(me, c))
            throw AppException.Forbidden("Dersi yalnız bölüm başkanı ya da dersin öğretim elemanı aktif/pasif yapabilir.");
        var reason = Note(req.Reason) ?? throw AppException.BadRequest("Gerekçe yazmalısınız.");
        await access.EnsureTermOpenAsync(c);
        if (c.Active == req.Active) return;
        c.Active = req.Active;
        await audit.AddAsync(req.Active ? "Ders aktife alındı" : "Ders pasife alındı", c, oldValue: req.Active ? "Pasif" : "Aktif", newValue: req.Active ? "Aktif" : "Pasif", reason: reason);
        await db.SaveChangesAsync();
    }

    static string? Note(string? n) => string.IsNullOrWhiteSpace(n) ? null : n.Trim()[..Math.Min(n.Trim().Length, 500)];

    /// <summary>Atanabilecek hocalar: admin için hepsi, bölüm başkanı için kendi bölümü.</summary>
    public async Task<List<InstructorDto>> InstructorsAsync(int? departmentId = null)
    {
        var me = await access.MeAsync();
        var dept = me.Role == UserRole.Admin ? departmentId : me.DepartmentId; // admin bölüm seçer; null hepsi
        return await db.Users.Where(User.Leads)
            .Where(u => u.IsActive && (dept == null || u.DepartmentId == dept))
            .OrderBy(u => u.FullName).Select(u => new InstructorDto(u.Id, u.FullName)).ToListAsync();
    }

    /// <summary>Dersi aynı bölümden başka bir öğretim elemanına verir (admin ya da o bölümün başkanı).</summary>
    public async Task AssignInstructorAsync(int id, AssignInstructorRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role is not (UserRole.Admin or UserRole.DepartmentHead)) throw AppException.Forbidden();
        var course = await ReadableAsync(id);
        await access.EnsureTermOpenAsync(course);
        var instructor = await db.Users.Where(User.Leads).FirstOrDefaultAsync(u => u.Id == req.InstructorId && u.IsActive)
                         ?? throw AppException.BadRequest("Seçilen kullanıcı aktif bir öğretim elemanı değil.");
        if (instructor.DepartmentId != course.DepartmentId) throw AppException.BadRequest("Ders yalnız kendi bölümündeki bir öğretim elemanına atanabilir.");
        await audit.AddAsync("Ders başka öğretim elemanına verildi", course, oldValue: course.Instructor?.FullName, newValue: instructor.FullName);
        course.InstructorId = instructor.Id;
        if (course.CoInstructorId == instructor.Id) course.CoInstructorId = null; // ikinci öğretim elemanı sorumlu oldu
        course.Assistants.RemoveAll(a => a.UserId == instructor.Id); // sorumlu olan artık yardımcı değil
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// İsteğe bağlı ikinci öğretim elemanı; sorumluyla aynı yetkidedir. null kaldırır. Admin ya da bölüm başkanı herkesi seçer;
    /// dersin öğretim elemanı yalnız bölümünden bir araştırma görevlisini sorumlu yapar ve geri alır (onaysız, işlem kaydına yazılır).
    /// </summary>
    public async Task AssignCoInstructorAsync(int id, AssignCoInstructorRequest req)
    {
        var me = await access.MeAsync();
        var course = await ReadableAsync(id);
        var owner = me.Role == UserRole.Instructor && course.InstructorId == me.Id;
        if (me.Role is not (UserRole.Admin or UserRole.DepartmentHead) && !owner) throw AppException.Forbidden();
        await access.EnsureTermOpenAsync(course);
        if (req.InstructorId is null)
        {
            if (course.CoInstructor is null) return;
            if (owner && !course.CoInstructor.FullName.StartsWith(Sds.Api.Domain.User.ResearchAssistantTitle))
                throw AppException.Forbidden("İkinci öğretim elemanını bölüm başkanı kaldırır; siz yalnız sorumlu yaptığınız araştırma görevlisini geri alabilirsiniz.");
            await audit.AddAsync("İkinci öğretim elemanı kaldırıldı", course, oldValue: course.CoInstructor.FullName);
            course.CoInstructorId = null;
            await db.SaveChangesAsync();
            return;
        }
        if (course.InstructorId is null) throw AppException.BadRequest("Önce dersin öğretim elemanını atayın.");
        if (req.InstructorId == course.InstructorId) throw AppException.BadRequest("İkinci öğretim elemanı, dersin öğretim elemanından farklı olmalı.");
        var instructor = await db.Users.Where(User.Leads).FirstOrDefaultAsync(u => u.Id == req.InstructorId && u.IsActive)
                         ?? throw AppException.BadRequest("Seçilen kullanıcı aktif bir öğretim elemanı değil.");
        if (instructor.DepartmentId != course.DepartmentId) throw AppException.BadRequest("Ders yalnız kendi bölümündeki bir öğretim elemanına atanabilir.");
        if (owner && !instructor.FullName.StartsWith(Sds.Api.Domain.User.ResearchAssistantTitle))
            throw AppException.Forbidden("Dersin öğretim elemanı ikinci sorumlu olarak yalnız araştırma görevlisi seçebilir; diğer atamaları bölüm başkanı yapar.");
        await audit.AddAsync("İkinci öğretim elemanı atandı", course, oldValue: course.CoInstructor?.FullName, newValue: instructor.FullName);
        course.CoInstructorId = instructor.Id;
        course.Assistants.RemoveAll(a => a.UserId == instructor.Id);
        await db.SaveChangesAsync();
    }

    /// <summary>Vizelerin vize payı içindeki ağırlıkları (Vize 1, 2, 3; toplam 100).</summary>
    public async Task SetMidtermSharesAsync(int id, SetMidtermSharesRequest req)
    {
        var c = await EditableAsync(id);
        await access.EnsureTermOpenAsync(c);
        if (req.Shares is not { Count: 3 } || req.Shares.Any(x => x < 0) || req.Shares.Sum() != 100)
            throw AppException.BadRequest("Vize payları üç değer olmalı, her biri 0 ya da üstü ve toplamı 100 olmalıdır.");
        var before = c.MidtermShares ?? "eşit";
        c.MidtermShares = string.Join(',', req.Shares);
        await audit.AddAsync("Vize payları değişti", c, oldValue: before, newValue: c.MidtermShares, reason: req.Reason);
        await db.SaveChangesAsync();
    }

    public async Task<CourseDetailDto> GetAsync(int id)
    {
        var me = await access.MeAsync();
        var c = await PageAsync(id, q => q.Include(x => x.Outcomes)
            .Include(x => x.Exams).ThenInclude(e => e.Questions)
            .Include(x => x.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery());
        var threshold = (await terms.GradingForAsync(c)).PassThreshold;
        return new CourseDetailDto(
            ToDto(c, me, await access.TermStatusAsync(c)),
            c.Exams.Where(e => AccessService.CanSeeAnalysis(me, e)).OrderBy(e => e.CreatedAt).Select(e => ReportBuilder.Summary(e, threshold)).ToList(),
            c.Outcomes.OrderBy(o => o.OrderNo).Select(o => new OutcomeDto(o.Id, o.OrderNo, o.Description)).ToList(),
            BolognaCatalog.NotYetAdded(c.Code, c.Outcomes.Select(o => o.Description)));
    }

    public async Task DeleteAsync(int id)
    {
        // Ders bölüm düzeyinde bir kayıttır: öğretim elemanı silemez, bölüm başkanı/admin çöp kutusuna taşır (fiziksel silme yok).
        if ((await access.MeAsync()).Role is not (UserRole.DepartmentHead or UserRole.Admin)) throw AppException.Forbidden("Dersi yalnız bölüm başkanı kaldırabilir.");
        var c = await ReadableAsync(id);
        await access.EnsureTermOpenAsync(c);
        await audit.AddAsync("Ders silindi", c, reason: $"Çöp kutusunda {Trash.KeepDays} gün geri alınabilir");
        c.DeletedAt = DateTime.UtcNow; // kalıcı silme: Trash.PurgeAsync
        await db.SaveChangesAsync();
    }

    public async Task<OutcomeDto> AddOutcomeAsync(int id, CreateOutcomeRequest req)
    {
        var c = await ResponsibleAsync(id, q => q.Include(x => x.Outcomes));
        if (string.IsNullOrWhiteSpace(req.Description)) throw AppException.BadRequest("Çıktı açıklaması boş olamaz.");
        // Aynı çıktı (ör. Bologna listesinden ikinci kez seçilen) yeniden eklenmez (Kaan).
        var same = c.Outcomes.FirstOrDefault(x => BolognaCatalog.Key(x.Description) == BolognaCatalog.Key(req.Description));
        if (same is not null) return new OutcomeDto(same.Id, same.OrderNo, same.Description);
        var o = new LearningOutcome { OrderNo = c.Outcomes.Count == 0 ? 1 : c.Outcomes.Max(x => x.OrderNo) + 1, Description = req.Description.Trim() };
        c.Outcomes.Add(o);
        await audit.AddAsync("Öğrenme çıktısı eklendi", c, subject: $"ÖÇ{o.OrderNo}", newValue: o.Description);
        await db.SaveChangesAsync();
        return new OutcomeDto(o.Id, o.OrderNo, o.Description);
    }

    public async Task DeleteOutcomeAsync(int id, int outcomeId)
    {
        var c = await ResponsibleAsync(id, q => q.Include(x => x.Outcomes));
        var old = c.Outcomes.FirstOrDefault(o => o.Id == outcomeId);
        await db.QuestionOutcomes.Where(q => q.LearningOutcomeId == outcomeId && q.Exam.CourseId == id).ExecuteDeleteAsync();
        await db.LearningOutcomes.Where(o => o.Id == outcomeId && o.CourseId == id).ExecuteDeleteAsync();
        if (old is null) return;
        await audit.AddAsync("Öğrenme çıktısı silindi", c, subject: $"ÖÇ{old.OrderNo}", oldValue: old.Description);
        await db.SaveChangesAsync();
    }

    // ---------- Yardımcı öğretim elemanları ----------

    public async Task<List<AssistantDto>> AssistantsAsync(int id) =>
        (await ReadableAsync(id, q => q.Include(x => x.Assistants).ThenInclude(a => a.User))).Assistants
            .OrderBy(a => a.User.FullName).Select(a => new AssistantDto(a.UserId, a.User.FullName, a.User.Email, a.AssignedAt)).ToList();

    /// <summary>Atanabilecekler: dersin bölümündeki, henüz atanmamış aktif öğretim elemanları (sorumlu hariç).</summary>
    public async Task<List<InstructorDto>> AssistantCandidatesAsync(int id)
    {
        var c = await ResponsibleAsync(id);
        var taken = c.Assistants.Select(a => (int?)a.UserId).Append(c.InstructorId).Append(c.CoInstructorId).ToList();
        return await db.Users.Where(User.Teaches).Where(User.IsResearchAssistant)
            .Where(u => u.IsActive && u.DepartmentId == c.DepartmentId && !taken.Contains(u.Id))
            .OrderBy(u => u.FullName).Select(u => new InstructorDto(u.Id, u.FullName)).ToListAsync();
    }

    public async Task<List<AssistantDto>> AddAssistantAsync(int id, AddAssistantRequest req)
    {
        var c = await ResponsibleAsync(id);
        if (!(await AssistantCandidatesAsync(id)).Any(x => x.Id == req.UserId))
            throw AppException.BadRequest("Yardımcı olarak yalnız dersin bölümündeki, henüz atanmamış aktif bir araştırma görevlisi (Arş. Gör.) seçilebilir.");
        if (Note(req.Note) is null) throw AppException.BadRequest("Yardımcı atamak için gerekçe yazmalısınız.");
        // Onay yok: hoca doğrudan atar, işlem kaydına yazılır.
        c.Assistants.Add(new CourseAssistant { UserId = req.UserId });
        await audit.AddAsync("Yardımcı atandı", c, subject: (await db.Users.FindAsync(req.UserId))!.FullName, reason: Note(req.Note));
        await db.SaveChangesAsync();
        return await AssistantsAsync(id);
    }

    /// <summary>Bölüm başkanı: bölümündeki derslerin görevli yardımcıları.</summary>
    public async Task<List<AssistantRequestDto>> AssistantBoardAsync()
    {
        if ((await access.MeAsync()).Role is not (UserRole.DepartmentHead or UserRole.Admin)) throw AppException.Forbidden();
        var cs = await (await access.ReadableCoursesAsync()).Where(c => c.Assistants.Any())
            .Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Assistants).ThenInclude(a => a.User).OrderBy(c => c.Code).ToListAsync();
        return cs.SelectMany(c => c.Assistants.OrderBy(a => a.User.FullName).Select(a =>
            new AssistantRequestDto(c.Id, c.Code, c.Name, c.AcademicYear, Teachers(c), a.UserId, a.User.FullName, a.AssignedAt))).ToList();
    }

    /// <summary>Sorumlu öğretim elemanı, bölüm başkanı ya da admin yardımcıyı doğrudan kaldırır; isteğe bağlı gerekçe işlem kaydına yazılır.</summary>
    public async Task<List<AssistantDto>> RemoveAssistantAsync(int id, int userId, string? note = null)
    {
        var me = await access.MeAsync();
        var head = me.Role is UserRole.DepartmentHead or UserRole.Admin;
        var c = head ? await ReadableAsync(id, q => q.Include(x => x.Assistants).ThenInclude(a => a.User)) : await ResponsibleAsync(id);
        if (head) await access.EnsureTermOpenAsync(c);
        var a = c.Assistants.FirstOrDefault(x => x.UserId == userId) ?? throw AppException.NotFound("Bu kişi derste yardımcı değil.");
        c.Assistants.Remove(a);
        await audit.AddAsync("Yardımcı kaldırıldı", c, subject: (await db.Users.FindAsync(userId))?.FullName, reason: Note(note));
        await db.SaveChangesAsync();
        return await AssistantsAsync(id);
    }

    public async Task<ExamSummaryDto> CreateExamAsync(int id, CreateExamRequest req)
    {
        var c = await EditableAsync(id);
        if (!c.Active)
            throw AppException.BadRequest("Ders pasif; sınav girmek için önce dersi aktife alın.");
        // Aynı türden ikinci giriş ancak gerekçeyle (tekrar sınavı); yoksa eskisi çöp kutusuna taşınmalı. Analizler en son tamamlananı kullanır.
        var prior = await db.Exams.CountAsync(e => e.CourseId == id && e.Type == req.Type);
        var reason = req.Reason?.Trim();
        if (prior > 0 && string.IsNullOrEmpty(reason))
            throw AppException.Conflict($"Bu derste zaten bir {ExcelExport.ExamTypeName(req.Type)} girişi var. Eskisini silin ya da gerekçe yazıp tekrar sınavı olarak ekleyin.");
        var exam = new Exam { CourseId = id, Type = req.Type, Format = req.Format };
        db.Exams.Add(exam);
        await db.SaveChangesAsync();
        if (prior > 0)
        {
            await audit.AddAsync("Tekrar sınavı açıldı", c, exam, subject: $"{ExcelExport.ExamTypeName(req.Type)} {prior + 1}", reason: reason);
            await db.SaveChangesAsync();
        }
        return ReportBuilder.Summary(exam, 50);
    }

    /// <summary>Dersin öğrencileri: tamamlanmış sınavların sınıf listeleri, her sınav türünde en güncel puan.</summary>
    public async Task<List<CourseStudentDto>> StudentsAsync(int id)
    {
        var c = await ReadableAsync(id, q => q.Include(x => x.Outcomes)
            .Include(x => x.Exams).ThenInclude(e => e.Questions)
            .Include(x => x.Exams).ThenInclude(e => e.AnswerKeys)
            .Include(x => x.Exams).ThenInclude(e => e.QuestionOutcomes)
            .Include(x => x.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores).AsSplitQuery());
        if (AccessService.Supervises(await access.MeAsync())) return [];
        var exams = c.Exams.Where(e => e.IsCompleted).OrderBy(e => e.CreatedAt).ToList();
        // Harf notu dönem sonu notundandır (vize + final/bütünleme ağırlıklı); final ya da bütünleme girilmeden verilmez.
        var term = TermEvaluationBuilder.Build(c, await terms.GradingForAsync(c)).Rows.Where(r => r.Average.HasValue).ToDictionary(r => r.StudentNo, r => r.Letter);
        var rows = new SortedDictionary<string, CourseStudentDto>(StringComparer.Ordinal);
        foreach (var e in exams)
            foreach (var s in e.Students.Where(s => s.InClassList || s.Attended))
            {
                if (!rows.TryGetValue(s.StudentNo, out var row))
                    rows[s.StudentNo] = row = new CourseStudentDto(s.StudentNo, s.FullName, new Dictionary<ExamType, decimal?>(), term.GetValueOrDefault(s.StudentNo));
                row.Scores[e.Type] = s.Attended ? s.FinalScore : null;
            }
        return rows.Values.ToList();
    }

    /// <summary>
    /// Aynı ders kodunun kullanıcının görebildiği tüm yıllardaki sonuçları (eskiden yeniye).
    /// Öğretim elemanı yalnız kendi verdiği yılları, bölüm başkanı/dekan kapsamındaki tüm yılları görür.
    /// </summary>
    public async Task<List<CourseHistoryRowDto>> HistoryAsync(int id)
    {
        var course = await PageAsync(id);
        var years = await (await access.ReadableCoursesAsync())
            .Where(c => c.Code == course.Code && c.Active)
            .Include(c => c.Instructor).Include(c => c.CoInstructor)
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery()
            .ToListAsync();
        var me = await access.MeAsync();
        foreach (var c in years) c.Exams = c.Exams.Where(e => AccessService.CanSeeAnalysis(me, e)).ToList();
        var grading = new Dictionary<int, GradingSettings>();
        foreach (var c in years) grading[c.Id] = await terms.GradingForAsync(c); // her yıl kendi döneminin kuralıyla

        return years.OrderBy(c => c.AcademicYear).ThenBy(Teachers).Select(c =>
        {
            var settings = grading[c.Id];
            var latest = c.Exams.Where(e => e.IsCompleted).GroupBy(e => e.Type).OrderBy(g => g.Key)
                .Select(g => g.OrderByDescending(e => e.CreatedAt).First()).ToList();
            // Dönem sonucu final ya da bütünleme tamamlanınca anlamlıdır.
            var term = latest.Any(e => !e.Type.IsMidterm()) ? TermEvaluationBuilder.Build(c, settings).Rows : [];
            var graded = term.Where(r => r.Average.HasValue).ToList();
            return new CourseHistoryRowDto(
                c.Id, c.AcademicYear, Teachers(c),
                latest.Select(e => ReportBuilder.Summary(e, settings.PassThreshold)).ToList(),
                term.Count,
                graded.Count > 0 ? Statistics.R(graded.Average(r => r.Average!.Value)) : null,
                term.Count > 0 ? Statistics.Percent(term.Count(r => r.Passed), term.Count) : null);
        }).ToList();
    }

    /// <summary>
    /// Soru bankası: aynı ders kodunun kullanıcının görebildiği yıllardaki tamamlanmış sınavlarının soruları ve başarıları (yeniden eskiye).
    /// Erişim geçmiş yıllarla aynı: öğretim elemanı yalnız kendi yıllarını, başkan/dekan kapsamındakileri görür.
    /// Soru kimliği öğretim elemanının verdiği koddur (soru metni saklanmaz): aynı kodlu sorular yıllar arası aynı soru sayılır.
    /// </summary>
    public async Task<List<BankQuestionDto>> QuestionBankAsync(int id)
    {
        var course = await PageAsync(id);
        var years = await (await access.ReadableCoursesAsync())
            .Where(c => c.Code == course.Code && c.Active)
            .Include(c => c.Outcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.AnswerKeys)
            .Include(c => c.Exams).ThenInclude(e => e.QuestionOutcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Components)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.ComponentScores)
            .AsSplitQuery()
            .ToListAsync();
        var me = await access.MeAsync();
        var rows = new List<BankQuestionDto>();
        foreach (var c in years.OrderByDescending(c => c.AcademicYear))
        {
            var g = await terms.GradingForAsync(c);
            var canEdit = AccessService.CanEdit(me, c) && await access.TermStatusAsync(c) == TermStatus.Open;
            foreach (var e in c.Exams.Where(e => e.IsCompleted && AccessService.CanSeeAnalysis(me, e)).OrderBy(e => e.Type).ThenBy(e => e.CreatedAt))
            {
                var r = ReportBuilder.Build(e, g.PassThreshold, g.OutcomeTarget);
                string? Code(QuestionStatDto q) => e.Questions.FirstOrDefault(x => x.Booklet == q.Booklet && x.No == q.No)?.BankCode;
                // Kitapçıklardaki aynı soru (aynı kod) tek satır: başarı ve ayırt edicilik kitapçıkların öğrenci sayısıyla ağırlıklı.
                foreach (var grp in r.Questions.GroupBy(q => Code(q) ?? $" {q.Booklet}{q.No}"))
                {
                    var qs = grp.OrderBy(q => q.Booklet).ToList();
                    var q = qs[0];
                    var n = qs.Sum(x => x.StudentCount);
                    decimal Avg(Func<QuestionStatDto, decimal> f) => n == 0 ? f(q) : Math.Round(qs.Sum(x => f(x) * x.StudentCount) / n, 2);
                    var disc = qs.All(x => x.Discrimination is not null) ? Avg(x => x.Discrimination!.Value) : q.Discrimination;
                    var outcomes = qs.SelectMany(x => r.Outcomes.Where(o => o.QuestionNos.GetValueOrDefault(x.Booklet)?.Contains(x.No) == true))
                        .DistinctBy(o => o.OrderNo).OrderBy(o => o.OrderNo).Select(o => $"ÖÇ{o.OrderNo}");
                    rows.Add(new BankQuestionDto(e.Id, c.AcademicYear, e.Type, q.Booklet, q.No, Code(q), q.Points, Avg(x => x.SuccessRate), disc,
                        string.Join(", ", outcomes), canEdit, string.Join(" · ", qs.Select(x => $"{x.Booklet}-{x.No}"))));
                }
            }
        }
        return rows;
    }

    /// <summary>
    /// Yapay zekâ ÖÇ önerisinin isabeti: dersin tamamlanmış sınavlarında saklanan son öneri ile öğretim elemanının kaydettiği eşleşme.
    /// Hocanın hiç bağlamadığı soru da karşılaştırmaya girer (öneri tutmamış sayılır).
    /// </summary>
    public async Task<AiAgreementDto> AiAgreementAsync(int id)
    {
        var c = await PageAsync(id, q => q.Include(x => x.Outcomes));
        var outcomeIds = c.Outcomes.Select(o => o.Id).ToList();
        var me = await access.MeAsync();
        var exams = (await db.Exams.Where(e => e.CourseId == c.Id && e.IsCompleted).Include(e => e.QuestionOutcomes).OrderBy(e => e.CreatedAt).ToListAsync())
            .Where(e => AccessService.CanSeeAnalysis(me, e)).ToList();
        var examIds = exams.Select(e => e.Id).ToList();
        var suggestions = await db.AiQuestionSuggestions.Where(s => examIds.Contains(s.ExamId)).ToListAsync();

        // Soru başına: önerilen ÖÇ kümesi ve hocanın ÖÇ kümesi.
        var items = suggestions.Select(s =>
        {
            var ai = new HashSet<int> { s.PrimaryOutcomeId };
            if (s.SecondaryOutcomeId is { } sec) ai.Add(sec);
            var human = exams.First(e => e.Id == s.ExamId).QuestionOutcomes
                .Where(q => q.Booklet == s.Booklet && q.QuestionNo == s.QuestionNo).Select(q => q.LearningOutcomeId).ToHashSet();
            return (s.ExamId, Ai: ai, Human: human, Primary: s.PrimaryOutcomeId);
        }).ToList();

        AiAgreementRowDto Row(int? examId, ExamType? type, IReadOnlyCollection<(int ExamId, HashSet<int> Ai, HashSet<int> Human, int Primary)> xs) => new(
            examId, type, xs.Count,
            xs.Count(x => x.Human.Contains(x.Primary)),
            xs.Count(x => x.Ai.SetEquals(x.Human)),
            Statistics.CohenKappa(xs.SelectMany(x => outcomeIds.Select(o => (x.Ai.Contains(o), x.Human.Contains(o)))).ToList()) is { } k
                ? Statistics.R((decimal)k) : null);

        return new AiAgreementDto(
            Row(null, null, items),
            exams.Where(e => items.Any(x => x.ExamId == e.Id)).Select(e => Row(e.Id, e.Type, items.Where(x => x.ExamId == e.Id).ToList())).ToList(),
            suggestions.Select(s => s.Model).Distinct().Order().ToList());
    }

    /// <summary>
    /// Aynı dersin (kod + bölüm) erişilebilen yıllarındaki dönem sonu ÖÇ başarısı, tanım metnine göre eşleştirilmiş.
    /// Aynı sıra numarasında tanımı değişen ÖÇ'ler ve program çıktısı ilişkisi değişenler "Changes" olarak bildirilir.
    /// </summary>
    public async Task<OutcomeComparisonDto> OutcomeComparisonAsync(int id)
    {
        var course = await PageAsync(id);
        var years = await (await access.ReadableCoursesAsync())
            .Where(c => c.Code == course.Code && c.DepartmentId == course.DepartmentId && c.Active)
            .Include(c => c.Outcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.AnswerKeys)
            .Include(c => c.Exams).ThenInclude(e => e.QuestionOutcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Components)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.ComponentScores)
            .AsSplitQuery().ToListAsync();
        var me = await access.MeAsync();
        var rows = new List<(string Year, int No, string Text, string Key, decimal? Rate, bool? Met, string Links)>();
        foreach (var c in years.OrderBy(c => c.AcademicYear))
        {
            // Dönem sonucu final/bütünleme tamamlanınca anlamlıdır; görülemeyen analizi olan yıl atlanır (ders sayfası kuralı).
            if (c.Exams.Any(e => e.IsCompleted && !AccessService.CanSeeAnalysis(me, e))) continue;
            var measured = c.Exams.Any(e => e.IsCompleted && !e.Type.IsMidterm())
                ? TermEvaluationBuilder.Build(c, await terms.GradingForAsync(c)).Outcomes.ToDictionary(o => o.Id) : [];
            foreach (var o in c.Outcomes.OrderBy(o => o.OrderNo))
            {
                measured.TryGetValue(o.Id, out var t);
                rows.Add((c.AcademicYear, o.OrderNo, o.Description, BolognaCatalog.Key(o.Description), t?.AchievedRate, t?.TargetMet, o.ProgramLinks));
            }
        }
        var yearList = rows.Select(r => r.Year).Distinct().OrderBy(y => y).ToList();
        var trends = rows.GroupBy(r => r.Key).Select(g => new OutcomeTrendDto(g.Last().Text,
            g.Select(r => new OutcomeYearDto(r.Year, r.No, r.Text, r.Rate, r.Met, r.Links)).ToList()))
            .OrderBy(t => t.Years[^1].OrderNo).ToList();

        var changes = new List<string>();
        for (var i = 1; i < yearList.Count; i++)
        {
            var (prev, cur) = (yearList[i - 1], yearList[i]);
            foreach (var n in rows.Where(r => r.Year == cur))
            {
                var before = rows.FirstOrDefault(r => r.Year == prev && r.No == n.No);
                if (before.Year is null) { if (!rows.Any(r => r.Year == prev && r.Key == n.Key)) changes.Add($"{cur}: ÖÇ{n.No} yeni ({prev} yılında yok)"); continue; }
                if (before.Key != n.Key) changes.Add($"{cur}: ÖÇ{n.No} tanımı {prev} yılına göre değişti — başarılar doğrudan karşılaştırılamaz");
                else if (before.Links != n.Links) changes.Add($"{cur}: ÖÇ{n.No} program çıktısı ilişkisi değişti ({(before.Links == "" ? "yok" : before.Links)} → {(n.Links == "" ? "yok" : n.Links)})");
            }
            foreach (var b in rows.Where(r => r.Year == prev && !rows.Any(x => x.Year == cur && x.Key == r.Key) && !rows.Any(x => x.Year == cur && x.No == r.No)))
                changes.Add($"{cur}: ÖÇ{b.No} kaldırıldı ({prev} yılında vardı)");
        }
        return new OutcomeComparisonDto(yearList, trends, changes.Distinct().ToList());
    }

    /// <summary>Ders raporlarının ortak üst bilgisi (sınav raporundakiyle aynı alanlar ve değerler).</summary>
    public async Task<List<string[]>> ReportInfoAsync(int id)
    {
        var c = await PageAsync(id, q => q.Include(x => x.Department).ThenInclude(d => d.Faculty));
        return ReportDoc.ReportInfo(c.AcademicYear, AccessService.SeasonName(c.Season), c.Department.Faculty.Name, c.Department.Name, $"{c.Code} - {c.Name}", Teachers(c));
    }

    public async Task<TermEvaluationDto> TermEvaluationAsync(int id)
    {
        var c = await PageAsync(id, q => q.Include(x => x.Outcomes)
            .Include(x => x.Exams).ThenInclude(e => e.Questions)
            .Include(x => x.Exams).ThenInclude(e => e.AnswerKeys)
            .Include(x => x.Exams).ThenInclude(e => e.QuestionOutcomes)
            .Include(x => x.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores).AsSplitQuery());
        if (c.Exams.Count(e => e.IsCompleted) < 2)
            throw AppException.BadRequest("Dönem değerlendirmesi için en az iki sınavın tamamlanmış olması gerekir.");
        var me = await access.MeAsync();
        if (c.Exams.Any(e => e.IsCompleted && !AccessService.CanSeeAnalysis(me, e)))
            throw AppException.BadRequest("Dönem değerlendirmesi, sınav analizlerinin hepsi bölüm başkanına gönderildikten sonra görülür.");
        return TermEvaluationBuilder.Build(c, await terms.GradingForAsync(c));
    }
}
