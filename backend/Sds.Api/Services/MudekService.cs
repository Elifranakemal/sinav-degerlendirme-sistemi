using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// MÜDEK program çıktısı raporu: ders ÖÇ sonuçları (dönem değerlendirmesi), Bologna'daki ÖÇ×PÇ ilişkisi üzerinden PÇ'ye taşınır.
/// PÇ başarısı = ona katkı veren ve ölçülen ÖÇ'lerin "hedefi sağlayan öğrenci oranı" ortalaması. Öğrenci kimliği içermez.
/// </summary>
public class MudekService(AppDbContext db, AccessService access, TermService terms)
{
    public async Task<MudekReportDto> GetAsync(string? year, int? departmentId)
    {
        var me = await access.MeAsync();
        if (me.Role == UserRole.Instructor) throw AppException.Forbidden();
        year ??= CourseService.CurrentAcademicYear();
        var id = me.Role == UserRole.DepartmentHead ? me.DepartmentId : departmentId;
        var scope = me.Role switch
        {
            UserRole.Admin => db.Departments,
            UserRole.Dean => db.Departments.Where(d => d.FacultyId == me.FacultyId),
            _ => db.Departments.Where(d => d.Id == me.DepartmentId),
        };
        var dept = id is null ? throw AppException.BadRequest("Bölüm seçin.")
            : await scope.FirstOrDefaultAsync(d => d.Id == id) ?? throw AppException.NotFound("Bölüm bulunamadı.");

        var courses = await (await access.ReadableCoursesAsync())
            .Where(c => c.AcademicYear == year && c.Active && c.DepartmentId == dept.Id)
            .Include(c => c.Outcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.AnswerKeys)
            .Include(c => c.Exams).ThenInclude(e => e.QuestionOutcomes)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery().OrderBy(c => c.Code).ToListAsync();
        // Bölüm başkanı yalnız kendisine gönderilmiş sınavların analizini görür.
        foreach (var c in courses) c.Exams = c.Exams.Where(e => AccessService.CanSeeAnalysis(me, e)).ToList();

        var programs = await db.ProgramOutcomes.Where(p => p.DepartmentId == dept.Id).OrderBy(p => p.No).ToListAsync();
        var warnings = new List<string>();
        if (programs.Count == 0)
            warnings.Add("Bu bölüm için program çıktısı yok: bölüm başkanı \"Bologna'dan Dersleri Getir\" ile dersleri yeniden aktarmalıdır.");

        // PÇ no -> katkılar (ders ÖÇ'sü başına bir satır).
        var byProgram = programs.ToDictionary(p => p.No, _ => new List<MudekContributionDto>());
        int? target = null;
        var evaluated = 0;
        foreach (var c in courses.Where(c => c.Outcomes.Any(o => o.ProgramLinks != "")))
        {
            var settings = await terms.GradingForAsync(c);
            target ??= settings.OutcomeTarget;
            // Dönem sonucu final ya da bütünleme tamamlanınca anlamlıdır (CourseService.HistoryAsync ile aynı kural).
            if (!c.Exams.Any(e => e.IsCompleted && !e.Type.IsMidterm()))
            {
                warnings.Add($"{c.Code} {c.Name}: final/bütünleme sonucu yok, hesaba girmedi.");
                continue;
            }
            var outcomes = TermEvaluationBuilder.Build(c, settings).Outcomes;
            evaluated++;
            foreach (var o in c.Outcomes.Where(o => o.ProgramLinks != ""))
            {
                var r = outcomes.FirstOrDefault(x => x.Id == o.Id);
                foreach (var no in o.ProgramLinks.Split(',').Select(int.Parse).Where(byProgram.ContainsKey))
                    byProgram[no].Add(new MudekContributionDto(c.Id, c.Code, c.Name, o.OrderNo, o.Description, r?.AchievedRate, r?.MeasuredCount ?? 0));
            }
        }

        // ÖÇ→PÇ ilişkisi hiç girilmemiş dersler sessizce dışarıda kalmasın (PÇ yoksa zaten yukarıda uyarıldı).
        var unlinked = courses.Where(c => c.Outcomes.All(o => o.ProgramLinks == "")).Select(c => c.Code).ToList();
        if (programs.Count > 0 && unlinked.Count > 0)
            warnings.Add($"PÇ ilişkisi olmadığı için hesaba girmedi ({unlinked.Count} ders): {string.Join(", ", unlinked)}.");

        var goal = target ?? 70;
        var rows = programs.Select(p =>
        {
            var list = byProgram[p.No];
            var measured = list.Where(x => x.AchievedRate.HasValue).ToList();
            decimal? rate = measured.Count > 0 ? Statistics.R(measured.Average(x => x.AchievedRate!.Value)) : null;
            return new MudekProgramOutcomeDto(p.No, p.Description, rate, rate is { } r ? r >= goal : null, measured.Count, list);
        }).ToList();
        return new MudekReportDto(dept.Name, year, goal, courses.Count, evaluated, rows, warnings);
    }
}
