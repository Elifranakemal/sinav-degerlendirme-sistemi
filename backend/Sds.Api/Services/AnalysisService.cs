using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Analiz gönderme akışı: öğretim elemanı sınav analizini (değerlendirme + iyileştirme planı) bitirince bölüm başkanına gönderir;
/// bölüm başkanı gelenleri görür, eksik bir dersin analizini talep edebilir. Talep, o dersin analizi gönderilince kapanır.
/// </summary>
public class AnalysisService(AppDbContext db, AccessService access, AuditService audit)
{
    /// <summary>Analizi bölüm başkanına gönderir (yeniden göndermek eski gönderimin yerine geçer; geçmişi işlem kayıtlarındadır).</summary>
    public async Task SendAsync(int examId, string? note)
    {
        var e = await db.Exams.Include(x => x.Course).ThenInclude(c => c.Assistants).FirstOrDefaultAsync(x => x.Id == examId) ?? throw AppException.NotFound("Sınav bulunamadı.");
        if (!await (await access.ReadableCoursesAsync()).AnyAsync(c => c.Id == e.CourseId)) throw AppException.NotFound("Sınav bulunamadı.");
        await access.EnsureCanEditAsync(e.Course);
        if (!e.IsCompleted) throw AppException.BadRequest("Analiz, sonuçlar kesinleştikten sonra gönderilir.");
        if (string.IsNullOrWhiteSpace(e.ImprovementNote)) throw AppException.BadRequest("Önce sınav değerlendirmesini ve iyileştirme planını yazın.");
        var again = e.AnalysisSentAt is not null;
        var now = DateTime.UtcNow;
        e.AnalysisSentAt = now;
        e.AnalysisSentNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var open = await db.AnalysisRequests.Where(r => r.CourseId == e.CourseId && r.FulfilledAt == null && (r.Type == null || r.Type == e.Type)).ToListAsync();
        foreach (var r in open) r.FulfilledAt = now;
        await audit.AddAsync(again ? "Analiz yeniden gönderildi" : "Analiz gönderildi", e.Course, e, newValue: e.AnalysisSentNote,
            reason: open.Count > 0 ? $"{open.Count} analiz talebi karşılandı" : null);
        await db.SaveChangesAsync();
    }

    static AnalysisInboxRowDto Row(Course c, List<AnalysisRequest> requests) => new(
        c.Id, c.Code, c.Name, c.AcademicYear, CourseService.Teachers(c),
        c.Exams.OrderBy(e => e.Type).ThenBy(e => e.CreatedAt)
            .Select(e => new AnalysisExamDto(e.Id, e.Type, e.IsCompleted, !string.IsNullOrWhiteSpace(e.ImprovementNote), e.AnalysisSentAt, e.AnalysisSentNote)).ToList(),
        requests.Where(r => r.CourseId == c.Id && r.FulfilledAt == null).OrderBy(r => r.RequestedAt)
            .Select(r => new AnalysisRequestDto(r.Id, r.Type, r.RequestedByName, r.RequestedAt, r.Note)).ToList());

    /// <summary>Bölüm başkanı / dekan / admin: kapsamdaki onaylı derslerin analiz durumu (varsayılan yıl: bu akademik yıl).</summary>
    public async Task<List<AnalysisInboxRowDto>> InboxAsync(string? year)
    {
        if ((await access.MeAsync()).Role == UserRole.Instructor) throw AppException.Forbidden();
        year = string.IsNullOrWhiteSpace(year) ? CourseService.CurrentAcademicYear() : year;
        var courses = await (await access.ReadableCoursesAsync()).Where(c => c.AcademicYear == year && c.Active)
            .Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Exams).OrderBy(c => c.Code).ToListAsync();
        var ids = courses.Select(c => c.Id).ToList();
        var requests = await db.AnalysisRequests.Where(r => ids.Contains(r.CourseId) && r.FulfilledAt == null).ToListAsync();
        return courses.Select(c => Row(c, requests)).ToList();
    }

    /// <summary>Bir dersin analiz durumu ve açık talepleri (ders sayfası: öğretim elemanı, yardımcı, başkan, dekan).</summary>
    public async Task<AnalysisInboxRowDto> ForCourseAsync(int courseId)
    {
        var c = await (await access.ReadableCoursesAsync()).Include(x => x.Instructor).Include(x => x.CoInstructor).Include(x => x.Exams)
            .FirstOrDefaultAsync(x => x.Id == courseId) ?? throw AppException.NotFound("Ders bulunamadı.");
        return Row(c, await db.AnalysisRequests.Where(r => r.CourseId == courseId && r.FulfilledAt == null).ToListAsync());
    }

    /// <summary>Bölüm başkanı: bölümündeki bir dersin analizini ister (sınav türü verilmezse herhangi biri).</summary>
    public async Task RequestAsync(CreateAnalysisRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.DepartmentHead) throw AppException.Forbidden("Analiz talebini yalnız bölüm başkanı yapabilir.");
        var c = await (await access.ReadableCoursesAsync()).FirstOrDefaultAsync(x => x.Id == req.CourseId) ?? throw AppException.NotFound("Ders bulunamadı.");
        if (await db.AnalysisRequests.AnyAsync(r => r.CourseId == c.Id && r.FulfilledAt == null && r.Type == req.Type))
            throw AppException.Conflict("Bu ders için zaten açık bir analiz talebi var.");
        db.AnalysisRequests.Add(new AnalysisRequest
        {
            CourseId = c.Id, Type = req.Type, RequestedById = me.Id, RequestedByName = me.FullName,
            Note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim(),
        });
        await audit.AddAsync("Analiz talep edildi", c, subject: req.Type is { } t ? ExcelExport.ExamTypeName(t) : "Tüm sınavlar", newValue: req.Note?.Trim());
        await db.SaveChangesAsync();
    }

    /// <summary>Bölüm başkanı açık talebini geri çeker.</summary>
    public async Task CancelRequestAsync(int id)
    {
        var me = await access.MeAsync();
        var r = await db.AnalysisRequests.Include(x => x.Course).FirstOrDefaultAsync(x => x.Id == id && x.FulfilledAt == null) ?? throw AppException.NotFound("Talep bulunamadı.");
        if (me.Role != UserRole.DepartmentHead || !await (await access.ReadableCoursesAsync()).AnyAsync(c => c.Id == r.CourseId)) throw AppException.Forbidden();
        db.AnalysisRequests.Remove(r);
        await audit.AddAsync("Analiz talebi geri çekildi", r.Course);
        await db.SaveChangesAsync();
    }
}
