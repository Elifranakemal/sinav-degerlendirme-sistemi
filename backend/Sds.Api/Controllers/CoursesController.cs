using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/courses")]
public class CoursesController(CourseService courses, AdminService admin) : ControllerBase
{
    [HttpGet]
    public Task<List<CourseDto>> List([FromQuery] string? year, [FromQuery] int? departmentId) => courses.ListAsync(year, departmentId);

    [HttpGet("years")]
    public Task<List<string>> Years() => courses.YearsAsync();

    [HttpPost]
    public Task<CourseDto> Create(CreateCourseRequest req) => courses.CreateAsync(req);

    [Authorize(Roles = "Admin,DepartmentHead")]
    [HttpGet("instructors")]
    public Task<List<InstructorDto>> Instructors([FromQuery] int? departmentId) => courses.InstructorsAsync(departmentId);

    /// <summary>Bölüm başkanı kendi bölümüne öğretim elemanı ekler; geçici şifre e-postayla gider.</summary>
    [Authorize(Roles = "DepartmentHead")]
    [HttpPost("instructors")]
    public Task<UserDto> CreateInstructor(CreateUserRequest req) => admin.CreateUserAsync(req);

    /// <summary>Dersi aktif/pasif yapar (bölüm başkanı, admin ya da dersin öğretim elemanı); gerekçe zorunlu.</summary>
    [HttpPut("{id:int}/active")]
    public async Task<IActionResult> SetActive(int id, SetCourseActiveRequest req)
    {
        await courses.SetActiveAsync(id, req);
        return NoContent();
    }

    [HttpGet("{id:int}/assistants")]
    public Task<List<AssistantDto>> Assistants(int id) => courses.AssistantsAsync(id);

    [HttpGet("{id:int}/assistant-candidates")]
    public Task<List<InstructorDto>> AssistantCandidates(int id) => courses.AssistantCandidatesAsync(id);

    /// <summary>Dersin sorumlu öğretim elemanı yardımcıyı onaysız atar; işlem kaydına yazılır.</summary>
    [HttpPost("{id:int}/assistants")]
    public Task<List<AssistantDto>> AddAssistant(int id, AddAssistantRequest req) => courses.AddAssistantAsync(id, req);

    [Authorize(Roles = "DepartmentHead,Admin")]
    [HttpGet("assistant-board")]
    public Task<List<AssistantRequestDto>> AssistantBoard() => courses.AssistantBoardAsync();

    [HttpDelete("{id:int}/assistants/{userId:int}")]
    public Task<List<AssistantDto>> RemoveAssistant(int id, int userId, [FromBody] DecisionRequest? req) => courses.RemoveAssistantAsync(id, userId, req?.Note);

    /// <summary>Admin/bölüm başkanı; dersin öğretim elemanı da araştırma görevlisini ikinci sorumlu yapar (yetki serviste).</summary>
    [HttpPut("{id:int}/co-instructor")]
    public async Task<IActionResult> AssignCoInstructor(int id, AssignCoInstructorRequest req)
    {
        await courses.AssignCoInstructorAsync(id, req);
        return NoContent();
    }

    [Authorize(Roles = "Admin,DepartmentHead")]
    [HttpPut("{id:int}/instructor")]
    public async Task<IActionResult> AssignInstructor(int id, AssignInstructorRequest req)
    {
        await courses.AssignInstructorAsync(id, req);
        return NoContent();
    }

    [HttpPut("{id:int}/midterm-shares")]
    public async Task<IActionResult> SetMidtermShares(int id, SetMidtermSharesRequest req)
    {
        await courses.SetMidtermSharesAsync(id, req);
        return NoContent();
    }

    [HttpGet("{id:int}")]
    public Task<CourseDetailDto> Get(int id) => courses.GetAsync(id);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await courses.DeleteAsync(id);
        return NoContent();
    }

    [HttpGet("{id:int}/students")]
    public Task<List<CourseStudentDto>> Students(int id) => courses.StudentsAsync(id);

    [HttpPost("{id:int}/outcomes")]
    public Task<OutcomeDto> AddOutcome(int id, CreateOutcomeRequest req) => courses.AddOutcomeAsync(id, req);

    [HttpDelete("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<IActionResult> DeleteOutcome(int id, int outcomeId)
    {
        await courses.DeleteOutcomeAsync(id, outcomeId);
        return NoContent();
    }

    [HttpPost("{id:int}/exams")]
    public Task<ExamSummaryDto> CreateExam(int id, CreateExamRequest req) => courses.CreateExamAsync(id, req);

    [HttpGet("{id:int}/history")]
    public Task<List<CourseHistoryRowDto>> History(int id) => courses.HistoryAsync(id);

    /// <summary>Soru bankası: aynı ders kodunun görebildiğiniz yıllardaki sorularının başarısı.</summary>
    [HttpGet("{id:int}/question-bank")]
    public Task<List<BankQuestionDto>> QuestionBank(int id) => courses.QuestionBankAsync(id);

    /// <summary>Yapay zekâ ÖÇ önerisi ile öğretim elemanı kararının uyumu.</summary>
    [HttpGet("{id:int}/ai-agreement")]
    public Task<AiAgreementDto> AiAgreement(int id) => courses.AiAgreementAsync(id);

    /// <summary>Yıllar arası ÖÇ başarısı karşılaştırması; değişen ÖÇ tanımları ayrıca belirtilir.</summary>
    [HttpGet("{id:int}/outcome-comparison")]
    public Task<OutcomeComparisonDto> OutcomeComparison(int id) => courses.OutcomeComparisonAsync(id);

    [HttpGet("{id:int}/term-evaluation")]
    public Task<TermEvaluationDto> TermEvaluation(int id) => courses.TermEvaluationAsync(id);
}
