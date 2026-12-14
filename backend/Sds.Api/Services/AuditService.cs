using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Denetim kaydı: not değişiklikleri ve kritik işlemler — kim, ne zaman, eski/yeni değer, gerekçe.
/// Kayıt çağıranın SaveChanges'iyle birlikte yazılır (işlem başarısızsa kayıt da düşer).
/// </summary>
public class AuditService(AppDbContext db, AccessService access)
{
    readonly Dictionary<int, int> facultyOfDepartment = new();

    public async Task AddAsync(string action, Course? course = null, Exam? exam = null, string? subject = null,
        string? oldValue = null, string? newValue = null, string? reason = null, int? departmentId = null, int? facultyId = null)
    {
        var me = await access.MeAsync(allowPendingPasswordChange: true);
        departmentId ??= course?.DepartmentId;
        if (facultyId is null && departmentId is { } d)
        {
            if (!facultyOfDepartment.TryGetValue(d, out var f))
                facultyOfDepartment[d] = f = await db.Departments.Where(x => x.Id == d).Select(x => x.FacultyId).FirstAsync();
            facultyId = f;
        }
        // Admin yerine geçtiyse kayıt adminin adına, geçiş gerekçesiyle birlikte düşer.
        var imp = access.Impersonator;
        if (imp is not null)
            reason = string.Join(" · ", new[] { reason?.Trim(), $"Yönetici müdahalesi: {access.ImpersonationReason}" }.Where(x => !string.IsNullOrEmpty(x)));
        db.AuditLogs.Add(new AuditLog
        {
            UserId = imp?.Id ?? me.Id, UserName = imp is null ? me.FullName : $"{imp.FullName} ({me.FullName} adına)", Action = action,
            FacultyId = facultyId, DepartmentId = departmentId,
            CourseId = course?.Id, CourseLabel = course is null ? null : $"{course.Code} {course.Name} ({course.AcademicYear})",
            ExamId = exam?.Id, ExamLabel = exam is null ? null : ExcelExport.ExamTypeName(exam.Type),
            Subject = subject, OldValue = oldValue, NewValue = newValue,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        });
    }

    /// <summary>
    /// Ders verilirse o dersin kaydı (dersi okuyabilen herkes görür). Verilmezse kapsam: admin hepsi, dekan fakültesi ve
    /// üniversite geneli (optik şablon, yönetmelik), bölüm başkanı bölümü.
    /// </summary>
    /// <summary>Öğrenci düzeyindeki işlemler (ad, numara, puan içerir): dekan ve bölüm başkanı görmez, yalnız dersin öğretim elemanları ve yardımcıları görür.</summary>
    public static readonly string[] StudentLevelActions =
    [
        "Optik kaydı eşleştirildi", "Öğrenci bilgisi düzeltildi", "Kaldı işareti", "Kaldı işareti kaldırıldı", "Elle cevap girişi",
        "Sınava girmeme nedeni", "Puan düzeltme", "Bonus", "Soru puanı",
    ];

    async Task<IQueryable<AuditLog>> ScopeAsync(int? courseId)
    {
        var me = await access.MeAsync();
        var q = db.AuditLogs.AsQueryable();
        if (AccessService.Supervises(me)) q = q.Where(a => !StudentLevelActions.Contains(a.Action));
        if (courseId is not null)
        {
            if (!await (await access.ReadableCoursesAsync()).AnyAsync(c => c.Id == courseId)) throw AppException.NotFound("Ders bulunamadı.");
            return q.Where(a => a.CourseId == courseId);
        }
        return me.Role switch
        {
            UserRole.Admin => q,
            UserRole.Dean => q.Where(a => a.FacultyId == me.FacultyId || a.FacultyId == null),
            UserRole.DepartmentHead => q.Where(a => a.DepartmentId == me.DepartmentId),
            _ => throw AppException.Forbidden(),
        };
    }

    /// <summary>
    /// Kayıtlar, en yeni önce. Süzgeçler sunucuda uygulanır (geçmişin tamamında arar): metin (kişi, işlem, ders, sınav, konu,
    /// eski/yeni değer, gerekçe), kişi, işlem, tarih aralığı, dersin akademik yılı ve dönemi.
    /// </summary>
    public async Task<List<AuditLogDto>> ListAsync(int? courseId, AuditFilter? f = null, int limit = 500)
    {
        var q = await ScopeAsync(courseId);
        if (f is not null)
        {
            if (!string.IsNullOrWhiteSpace(f.Search))
            {
                var s = f.Search.Trim().ToLower();
                q = q.Where(a => a.UserName.ToLower().Contains(s) || a.Action.ToLower().Contains(s)
                    || (a.CourseLabel ?? "").ToLower().Contains(s) || (a.ExamLabel ?? "").ToLower().Contains(s) || (a.Subject ?? "").ToLower().Contains(s)
                    || (a.OldValue ?? "").ToLower().Contains(s) || (a.NewValue ?? "").ToLower().Contains(s) || (a.Reason ?? "").ToLower().Contains(s));
            }
            if (!string.IsNullOrWhiteSpace(f.User)) q = q.Where(a => a.UserName == f.User);
            if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(a => a.Action == f.Action);
            if (f.From is { } from) q = q.Where(a => a.At >= from.ToUniversalTime());
            if (f.To is { } to) q = q.Where(a => a.At < to.ToUniversalTime());
            if (!string.IsNullOrWhiteSpace(f.AcademicYear) || f.Season is not null)
            {
                var courses = db.Courses.IgnoreQueryFilters() // çöpteki dersin kaydı da dönemine göre bulunur
                    .Where(c => (string.IsNullOrWhiteSpace(f.AcademicYear) || c.AcademicYear == f.AcademicYear) && (f.Season == null || c.Season == f.Season));
                q = q.Where(a => a.CourseId != null && courses.Any(c => c.Id == a.CourseId));
            }
        }
        // shortcut: süzgece uyan en yeni 500 kayıt; daha eskisi süzgeç daraltılarak bulunur.
        return await q.OrderByDescending(a => a.Id).Take(limit)
            .Select(a => new AuditLogDto(a.Id, a.At, a.UserName, a.Action, a.CourseLabel, a.ExamLabel, a.Subject, a.OldValue, a.NewValue, a.Reason))
            .ToListAsync();
    }

    /// <summary>Ekrandaki süzgece uyan kayıtların tamamı (en çok 50 bin) Excel dosyası olarak.</summary>
    public async Task<byte[]> ExportAsync(int? courseId, AuditFilter? f) => ExcelExport.Audit(await ListAsync(courseId, f, 50_000));

    /// <summary>Süzgeç seçenekleri: kapsamdaki kayıtların kişileri, işlemleri ve derslerinin akademik yılları.</summary>
    public async Task<AuditFacetsDto> FacetsAsync(int? courseId)
    {
        var q = await ScopeAsync(courseId);
        var years = db.Courses.IgnoreQueryFilters().Where(c => q.Any(a => a.CourseId == c.Id)).Select(c => c.AcademicYear);
        return new AuditFacetsDto(
            await q.Select(a => a.UserName).Distinct().OrderBy(x => x).ToListAsync(),
            await q.Select(a => a.Action).Distinct().OrderBy(x => x).ToListAsync(),
            await years.Distinct().OrderByDescending(x => x).ToListAsync());
    }
}
