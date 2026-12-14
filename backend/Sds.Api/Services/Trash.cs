using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Çöp kutusu: silinen ders ve sınav <see cref="KeepDays"/> gün saklanır; silebilen kişi (ders: sorumlu öğretim elemanı,
/// sınav: dersi düzenleyebilen) geri alır. Süresi dolan kayıt <see cref="PurgeAsync"/> ile kalıcı silinir.
/// </summary>
public class Trash(AppDbContext db, AccessService access, AuditService audit)
{
    public const int KeepDays = 30;

    public async Task<List<TrashItemDto>> ListAsync()
    {
        var me = await access.MeAsync();
        var all = db.Courses.IgnoreQueryFilters();
        var courses = await AccessService.Readable(all, me).Where(c => c.DeletedAt != null)
            .Include(c => c.Assistants).ToListAsync();
        var exams = await db.Exams.IgnoreQueryFilters()
            .Where(e => e.DeletedAt != null && e.Course.DeletedAt == null && AccessService.Readable(all, me).Any(c => c.Id == e.CourseId))
            .Include(e => e.Course).ThenInclude(c => c.Assistants).ToListAsync();
        return courses.Where(c => AccessService.IsResponsible(me, c))
            .Select(c => Item("Course", c.Id, c.Id, $"{c.Code} {c.Name}", $"{c.AcademicYear} · ders ve tüm sınavları", c.DeletedAt!.Value))
            .Concat(exams.Where(e => AccessService.CanEdit(me, e.Course))
                .Select(e => Item("Exam", e.Id, e.CourseId, $"{e.Course.Code} {e.Course.Name}", $"{e.Course.AcademicYear} · {ExcelExport.ExamTypeName(e.Type)}", e.DeletedAt!.Value)))
            .OrderByDescending(i => i.DeletedAt).ToList();
    }

    static TrashItemDto Item(string kind, int id, int courseId, string title, string detail, DateTime deletedAt) =>
        new(kind, id, courseId, title, detail, deletedAt, deletedAt.AddDays(KeepDays));

    public async Task RestoreCourseAsync(int id)
    {
        var c = await AccessService.Readable(db.Courses.IgnoreQueryFilters(), await access.MeAsync())
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt != null) ?? throw AppException.NotFound("Çöp kutusunda böyle bir ders yok.");
        await access.EnsureResponsibleAsync(c);
        if (await db.Courses.AnyAsync(x => x.Code == c.Code && x.AcademicYear == c.AcademicYear && x.InstructorId == c.InstructorId))
            throw AppException.Conflict("Bu ders bu yıl için yeniden açılmış; geri almak için önce yenisini silin.");
        c.DeletedAt = null;
        await audit.AddAsync("Ders geri alındı", c);
        await db.SaveChangesAsync();
    }

    public async Task RestoreExamAsync(int id)
    {
        var courses = AccessService.Readable(db.Courses, await access.MeAsync());
        var e = await db.Exams.IgnoreQueryFilters().Include(x => x.Course)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt != null && courses.Any(c => c.Id == x.CourseId))
            ?? throw AppException.NotFound("Çöp kutusunda böyle bir sınav yok.");
        await access.EnsureCanEditAsync(e.Course);
        e.DeletedAt = null;
        await audit.AddAsync("Sınav geri alındı", e.Course, e);
        await db.SaveChangesAsync();
    }

    /// <summary>Süresi dolan çöpü kalıcı siler (uygulama açılışında). Soru-çıktı bağı ve ek not puanı NoAction: önce onlar.</summary>
    public static async Task<int> PurgeAsync(AppDbContext db, DateTime now)
    {
        var limit = now.AddDays(-KeepDays);
        var courses = await db.Courses.IgnoreQueryFilters().Where(c => c.DeletedAt != null && c.DeletedAt < limit).Select(c => c.Id).ToListAsync();
        var exams = await db.Exams.IgnoreQueryFilters()
            .Where(e => (e.DeletedAt != null && e.DeletedAt < limit) || courses.Contains(e.CourseId)).Select(e => e.Id).ToListAsync();
        await db.QuestionOutcomes.Where(q => exams.Contains(q.ExamId)).ExecuteDeleteAsync();
        await db.ComponentScores.Where(s => exams.Contains(s.ExamComponent.ExamId)).ExecuteDeleteAsync();
        await db.Exams.IgnoreQueryFilters().Where(e => exams.Contains(e.Id)).ExecuteDeleteAsync();
        await db.Courses.IgnoreQueryFilters().Where(c => courses.Contains(c.Id)).ExecuteDeleteAsync();
        return exams.Count + courses.Count;
    }
}
