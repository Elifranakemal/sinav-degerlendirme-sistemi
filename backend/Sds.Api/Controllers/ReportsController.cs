using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>
/// Rapor indirme: her rapor PDF, Excel ve Word olarak aynı içerikten üretilir (<see cref="ReportDoc"/>); {format} = pdf | xlsx | docx.
/// Erişim ve kapsam, ilgili servislerin ekrandaki verisiyle aynıdır (servis çağrısı yetkiyi denetler).
/// </summary>
[ApiController]
[Authorize]
[Route("api/reports")]
public class ReportsController(ExamService exams, CourseService courses, MeasureService measures, OverviewService overview, MudekService mudek) : ControllerBase
{
    IActionResult Send(ReportDoc doc, string format, string name)
    {
        var (data, type) = doc.Render(format);
        return File(data, type, $"{name}.{format}");
    }

    /// <param name="anonymous">Toplu paylaşım için ad soyadı baş harflere indirir (numara kalır).</param>
    [HttpGet("exams/{id:int}/exam.{format}")]
    public async Task<IActionResult> Exam(int id, string format, [FromQuery] bool anonymous = false)
    {
        var r = await exams.ReportAsync(id);
        return Send(ReportDocs.Exam(anonymous ? ReportBuilder.Anonymize(r) : r), format, $"{r.CourseCode}-{ExcelExport.ExamTypeName(r.Type)}-rapor");
    }

    [HttpGet("exams/{id:int}/students/{studentId:int}.{format}")]
    public async Task<IActionResult> Student(int id, int studentId, string format, [FromQuery] bool anonymous = false)
    {
        var r = await exams.ReportAsync(id);
        var s = r.Students.FirstOrDefault(x => x.StudentId == studentId) ?? throw AppException.NotFound("Öğrenci bulunamadı.");
        return Send(ReportDocs.Student(r, s, anonymous), format, $"{r.CourseCode}-{s.StudentNo}-performans");
    }

    /// <summary>Öğrenci Performans İncelemesi'nde süzülmüş listeyi dışa aktarır: ekrandaki sırayla öğrenci kimlikleri ve süzgeç açıklaması gelir.</summary>
    [HttpPost("exams/{id:int}/student-list.{format}")]
    public async Task<IActionResult> StudentList(int id, string format, [FromBody] StudentListRequest req)
    {
        if (req.StudentIds.Count > 5000) throw AppException.BadRequest("En çok 5000 öğrenci aktarılabilir.");
        var r = await exams.ReportAsync(id);
        return Send(ReportDocs.StudentList(r, req.StudentIds, req.Filters ?? []), format, $"{r.CourseCode}-{ExcelExport.ExamTypeName(r.Type)}-ogrenci-listesi");
    }

    [HttpGet("exams/{id:int}/improvement.{format}")]
    public async Task<IActionResult> Improvement(int id, string format)
    {
        var r = await exams.ReportAsync(id);
        var note = (await exams.GetAsync(id)).ImprovementNote;
        return Send(ReportDocs.Improvement(r, note, await measures.ListAsync(id), await exams.PreviousEvaluationsAsync(id)), format, $"{r.CourseCode}-iyilestirme");
    }

    [HttpGet("courses/{id:int}/term.{format}")]
    public async Task<IActionResult> Term(int id, string format, [FromQuery] bool anonymous = false)
    {
        var t = await courses.TermEvaluationAsync(id);
        return Send(ReportDocs.Term(t, await courses.ReportInfoAsync(id), anonymous), format, $"{t.CourseCode}-donem-degerlendirme");
    }

    [HttpGet("courses/{id:int}/outcomes.{format}")]
    public async Task<IActionResult> CourseOutcomes(int id, string format)
    {
        var t = await courses.TermEvaluationAsync(id);
        return Send(ReportDocs.CourseOutcomes(t, await courses.ReportInfoAsync(id), await courses.OutcomeComparisonAsync(id)), format, $"{t.CourseCode}-ogrenme-ciktilari");
    }

    /// <summary>Bölüm ya da fakülte raporu; kapsam oturumdaki role göre (bölüm başkanı bölümü, dekan fakülteyi) belirlenir.</summary>
    [Authorize(Roles = "Admin,Dean,DepartmentHead")]
    [HttpGet("overview.{format}")]
    public async Task<IActionResult> Overview(string format, [FromQuery] string? year, [FromQuery] int? departmentId)
    {
        var o = await overview.GetAsync(year, departmentId);
        return Send(ReportDocs.Overview(o), format, $"rapor-{o.AcademicYear}");
    }

    [Authorize(Roles = "Admin,Dean,DepartmentHead")]
    [HttpGet("mudek.{format}")]
    public async Task<IActionResult> Mudek(string format, [FromQuery] string? year, [FromQuery] int? departmentId)
    {
        var m = await mudek.GetAsync(year, departmentId);
        return Send(ReportDocs.Mudek(m), format, $"mudek-{m.AcademicYear}");
    }
}

/// <summary>StudentIds: ekrandaki sıra; Filters: kullanıcıya gösterilecek süzgeç açıklamaları.</summary>
public record StudentListRequest(List<int> StudentIds, List<string>? Filters = null);
