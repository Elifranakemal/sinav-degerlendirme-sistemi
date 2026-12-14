using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>Dekan ve bölüm başkanı için salt okunur kapsam özeti: bölümler, dersler, öğretim elemanları, öğrenci sayıları, sınav sonuçları.</summary>
public class OverviewService(AppDbContext db, AccessService access, TermService terms)
{
    public async Task<OverviewDto> GetAsync(string? year, int? departmentId)
    {
        var me = await access.MeAsync();
        if (me.Role == UserRole.Instructor) throw AppException.Forbidden();
        year ??= CourseService.CurrentAcademicYear();

        var courses = await (await access.ReadableCoursesAsync())
            .Where(c => c.AcademicYear == year && c.Active && (departmentId == null || c.DepartmentId == departmentId))
            .Include(c => c.Instructor).Include(c => c.CoInstructor).Include(c => c.Department)
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery()
            .OrderBy(c => c.Department.Name).ThenBy(c => c.Code)
            .ToListAsync();
        // Güz kapalı, bahar açık olabilir: her ders kendi döneminin geçme eşiğiyle.
        var thresholds = new Dictionary<int, int>();
        foreach (var c in courses) thresholds[c.Id] = (await terms.GradingForAsync(c)).PassThreshold;

        // Bölüm başkanı yalnız kendisine gönderilmiş sınavların analizini görür.
        foreach (var c in courses) c.Exams = c.Exams.Where(e => AccessService.CanSeeAnalysis(me, e)).ToList();

        static HashSet<string> StudentsOf(Course c) =>
            c.Exams.SelectMany(e => e.Students).Where(s => s.InClassList || s.Attended).Select(s => s.StudentNo).ToHashSet();

        var courseDtos = courses.Select(c => new OverviewCourseDto(
            c.Id, c.Code, c.Name, c.Department.Name, CourseService.Teachers(c), StudentsOf(c).Count,
            c.Exams.OrderBy(e => e.Type).ThenBy(e => e.CreatedAt).Select(e => ReportBuilder.Summary(e, thresholds[c.Id])).ToList())).ToList();

        var departments = (me.Role switch
            {
                UserRole.Admin => db.Departments,
                UserRole.Dean => db.Departments.Where(d => d.FacultyId == me.FacultyId),
                _ => db.Departments.Where(d => d.Id == me.DepartmentId),
            })
            .OrderBy(d => d.Name).ToList();

        var deptDtos = departments.Select(d =>
        {
            var dc = courses.Where(c => c.DepartmentId == d.Id).ToList();
            var results = dc.SelectMany(c => c.Exams.Where(e => e.IsCompleted)
                .SelectMany(e => e.Students.Where(s => s.Attended).Select(s => (Score: e.MaxScore > 0 ? s.FinalScore / e.MaxScore * 100 : 0, Pass: thresholds[c.Id])))).ToList();
            return new OverviewDepartmentDto(
                d.Id, d.Name, dc.Count, dc.SelectMany(c => new[] { c.InstructorId, c.CoInstructorId }).OfType<int>().Distinct().Count(),
                dc.SelectMany(StudentsOf).Distinct().Count(),
                results.Count > 0 ? Statistics.R(results.Average(x => x.Score)) : null,
                results.Count > 0 ? Statistics.Percent(results.Count(x => x.Score >= x.Pass), results.Count) : null);
        }).ToList();

        var scope = me.Role switch
        {
            UserRole.Dean => me.Faculty?.Name ?? "Fakülte",
            UserRole.DepartmentHead => me.Department?.Name ?? "Bölüm",
            _ => "Tüm Üniversite",
        };
        return new OverviewDto(scope, year, deptDtos, courseDtos);
    }
}
