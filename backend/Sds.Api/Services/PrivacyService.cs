using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;

namespace Sds.Api.Services;

public record StudentRecordDto(string Course, string AcademicYear, string Exam, string StudentNo, string FullName, bool Attended, decimal ExamScore, decimal FinalScore, string? AbsenceReason);

/// <summary>KVKK md. 11: öğrencinin kayıtlı verisini dışa aktarma ve anonimleştirme (yalnız admin; işlem kaydına yazılır).</summary>
public class PrivacyService(AppDbContext db, AccessService access, AuditService audit)
{
    async Task RequireAdminAsync()
    {
        if ((await access.MeAsync()).Role != Domain.UserRole.Admin) throw AppException.Forbidden();
    }

    static string Mask(string no) => no.Length <= 3 ? "***" : new string('*', no.Length - 3) + no[^3..];

    public async Task<List<StudentRecordDto>> ExportAsync(string studentNo)
    {
        await RequireAdminAsync();
        var rows = await db.ExamStudents.IgnoreQueryFilters().Where(s => s.StudentNo == studentNo.Trim())
            .Include(s => s.Exam).ThenInclude(e => e.Components).Include(s => s.Exam).ThenInclude(e => e.Course)
            .Include(s => s.ComponentScores).Include(s => s.QuestionScores).ToListAsync();
        await audit.AddAsync("Öğrenci verisi dışa aktarıldı", subject: Mask(studentNo.Trim()), newValue: $"{rows.Count} kayıt");
        await db.SaveChangesAsync();
        return rows.Select(s => new StudentRecordDto(s.Exam.Course.Code + " " + s.Exam.Course.Name, s.Exam.Course.AcademicYear,
            ExcelExport.ExamTypeName(s.Exam.Type), s.StudentNo, s.FullName, s.Attended, s.ExamScore, s.FinalScore, s.AbsenceReason)).ToList();
    }

    /// <summary>Ad, numara ve optik kimlik alanları silinir; puanlar istatistik bütünlüğü için kalır. Denetim kayıtları değiştirilemez, öğrenci orada yalnız maskeli numarayla geçer.</summary>
    public async Task<int> AnonymizeAsync(string studentNo, string? reason)
    {
        await RequireAdminAsync();
        if (string.IsNullOrWhiteSpace(reason)) throw AppException.BadRequest("Anonimleştirme için gerekçe yazın (ör. KVKK başvuru no).");
        var no = studentNo.Trim();
        var tag = "ANON-" + Guid.NewGuid().ToString("N")[..10];
        var n = await db.ExamStudents.IgnoreQueryFilters().Where(s => s.StudentNo == no)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.StudentNo, tag).SetProperty(x => x.FullName, "Anonim")
                .SetProperty(x => x.OpticName, (string?)null).SetProperty(x => x.OpticExtra, (string?)null));
        if (n == 0) throw AppException.NotFound("Bu numarayla öğrenci kaydı bulunamadı.");
        await audit.AddAsync("Öğrenci verisi anonimleştirildi", subject: Mask(no), newValue: $"{n} kayıt", reason: reason);
        await db.SaveChangesAsync();
        return n;
    }
}
