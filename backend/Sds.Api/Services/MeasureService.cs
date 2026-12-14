using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Kararlaştırılan iyileştirme önlemleri (MÜDEK): sınav başına liste; önlemin etkisi, hedeflediği öğrenme çıktısının başarısının
/// önlemin alındığı yıl ile aynı dersin sonraki ilk ölçülen yılı arasındaki fark olarak hesaplanır (erişilebilen yıllar kapsamında).
/// </summary>
public class MeasureService(AppDbContext db, AccessService access, AuditService audit, TermService terms)
{
    async Task<Exam> LoadAsync(int examId, bool forEdit)
    {
        var courses = await access.ReadableCoursesAsync();
        var e = await db.Exams.Include(x => x.Course).FirstOrDefaultAsync(x => x.Id == examId && courses.Any(c => c.Id == x.CourseId))
                ?? throw AppException.NotFound("Sınav bulunamadı.");
        if (!AccessService.CanSeeAnalysis(await access.MeAsync(), e)) throw AppException.NotFound("Sınav bulunamadı.");
        if (forEdit) await access.EnsureCanEditAsync(e.Course);
        return e;
    }

    static string Clean(string? text) =>
        string.IsNullOrWhiteSpace(text) ? throw AppException.BadRequest("Önlem metni boş olamaz.") : text.Trim()[..Math.Min(text.Trim().Length, 600)];

    async Task<int?> CheckOutcomeAsync(Exam e, int? outcomeId) =>
        outcomeId is null || await db.LearningOutcomes.AnyAsync(o => o.Id == outcomeId && o.CourseId == e.CourseId)
            ? outcomeId : throw AppException.BadRequest("Seçilen öğrenme çıktısı bu dersin değil.");

    /// <summary>Dersin dönem sonucundan ÖÇ başarıları (ÖÇ tanımına göre); final/bütünleme yoksa boş.</summary>
    async Task<Dictionary<string, decimal>> RatesAsync(Course c)
    {
        if (!c.Exams.Any(x => x.IsCompleted && !x.Type.IsMidterm())) return [];
        var settings = await terms.GradingForAsync(c);
        return TermEvaluationBuilder.Build(c, settings).Outcomes.Where(o => o.AchievedRate.HasValue)
            .GroupBy(o => BolognaCatalog.Key(o.Description)).ToDictionary(g => g.Key, g => g.First().AchievedRate!.Value);
    }

    public async Task<List<MeasureDto>> ListAsync(int examId)
    {
        var e = await LoadAsync(examId, forEdit: false);
        var measures = await db.ImprovementMeasures.Where(m => m.ExamId == examId).OrderBy(m => m.CreatedAt).ToListAsync();
        if (measures.Count == 0) return [];
        var outcomes = await db.LearningOutcomes.Where(o => o.CourseId == e.CourseId).ToListAsync();

        // Aynı dersin (kod + bölüm) bu yıl ve sonraki, erişilebilen yılları; yalnız ÖÇ'ye bağlı önlemlerin etkisi için gerekir.
        Dictionary<string, decimal> before = [];
        List<(string Year, Dictionary<string, decimal> Rates)> later = [];
        if (measures.Any(m => m.LearningOutcomeId is not null))
        {
            var years = await (await access.ReadableCoursesAsync())
                .Where(c => c.Code == e.Course.Code && c.DepartmentId == e.Course.DepartmentId && c.Active && c.AcademicYear.CompareTo(e.Course.AcademicYear) >= 0)
                .Include(c => c.Outcomes)
                .Include(c => c.Exams).ThenInclude(x => x.Questions)
                .Include(c => c.Exams).ThenInclude(x => x.AnswerKeys)
                .Include(c => c.Exams).ThenInclude(x => x.QuestionOutcomes)
                .Include(c => c.Exams).ThenInclude(x => x.Students).ThenInclude(s => s.QuestionScores)
                .AsSplitQuery().ToListAsync();
            foreach (var c in years.OrderBy(c => c.AcademicYear))
            {
                var rates = await RatesAsync(c);
                if (c.Id == e.CourseId) before = rates; else later.Add((c.AcademicYear, rates));
            }
        }
        return measures.Select(m =>
        {
            var o = outcomes.FirstOrDefault(x => x.Id == m.LearningOutcomeId);
            var key = o is null ? null : BolognaCatalog.Key(o.Description);
            decimal? b = key is not null && before.TryGetValue(key, out var bv) ? bv : null;
            var next = key is null ? default : later.FirstOrDefault(l => l.Rates.ContainsKey(key));
            return new MeasureDto(m.Id, m.Text, m.LearningOutcomeId, o?.OrderNo, o?.Description, m.Status, m.CreatedAt, m.CreatedBy,
                b, next.Rates is null ? null : next.Rates[key!], next.Year);
        }).ToList();
    }

    public async Task<List<MeasureDto>> AddAsync(int examId, SaveMeasureRequest req)
    {
        var e = await LoadAsync(examId, forEdit: true);
        var m = new ImprovementMeasure { ExamId = examId, Text = Clean(req.Text), LearningOutcomeId = await CheckOutcomeAsync(e, req.OutcomeId), Status = req.Status, CreatedBy = (await access.MeAsync()).FullName };
        db.ImprovementMeasures.Add(m);
        await audit.AddAsync("İyileştirme önlemi eklendi", e.Course, e, newValue: m.Text);
        await db.SaveChangesAsync();
        return await ListAsync(examId);
    }

    public async Task<List<MeasureDto>> UpdateAsync(int examId, int id, SaveMeasureRequest req)
    {
        var e = await LoadAsync(examId, forEdit: true);
        var m = await db.ImprovementMeasures.FirstOrDefaultAsync(x => x.Id == id && x.ExamId == examId) ?? throw AppException.NotFound("Önlem bulunamadı.");
        var old = $"{m.Text} [{(m.Status == MeasureStatus.Applied ? "uygulandı" : "planlandı")}]";
        m.Text = Clean(req.Text);
        m.LearningOutcomeId = await CheckOutcomeAsync(e, req.OutcomeId);
        m.Status = req.Status;
        await audit.AddAsync("İyileştirme önlemi güncellendi", e.Course, e, oldValue: old, newValue: $"{m.Text} [{(m.Status == MeasureStatus.Applied ? "uygulandı" : "planlandı")}]");
        await db.SaveChangesAsync();
        return await ListAsync(examId);
    }

    public async Task<List<MeasureDto>> DeleteAsync(int examId, int id)
    {
        var e = await LoadAsync(examId, forEdit: true);
        var m = await db.ImprovementMeasures.FirstOrDefaultAsync(x => x.Id == id && x.ExamId == examId) ?? throw AppException.NotFound("Önlem bulunamadı.");
        await audit.AddAsync("İyileştirme önlemi silindi", e.Course, e, oldValue: m.Text);
        db.ImprovementMeasures.Remove(m);
        await db.SaveChangesAsync();
        return await ListAsync(examId);
    }
}
