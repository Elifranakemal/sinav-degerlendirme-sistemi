using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Sınav giriş sihirbazının (5 adım) ve sınav raporunun uç noktaları; iş mantığı <see cref="ExamService"/>'tedir.</summary>
[ApiController]
[Authorize]
[Route("api/exams/{id:int}")]
public class ExamsController(ExamService exams) : ControllerBase
{
    [HttpGet]
    public Task<ExamDetailDto> Get(int id) => exams.GetAsync(id);

    [HttpDelete]
    public async Task<IActionResult> Delete(int id, [FromBody] ReasonRequest? req)
    {
        await exams.DeleteAsync(id, req?.Reason);
        return NoContent();
    }

    // ---------- Sınav dokümanı ----------

    [HttpPut("document")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> SaveDocument(int id, IFormFile file, [FromQuery] string? booklet = null)
    {
        await using var s = file.OpenReadStream();
        await exams.SaveDocumentAsync(id, new UploadedFile(file.FileName, s), booklet);
        return NoContent();
    }

    [HttpGet("document")]
    public async Task<IActionResult> Document(int id, [FromQuery] string? booklet = null)
    {
        var d = await exams.DocumentAsync(id, booklet);
        return File(d.Data, d.ContentType, d.FileName);
    }

    [HttpDelete("document")]
    public async Task<IActionResult> DeleteDocument(int id, [FromQuery] string? booklet = null)
    {
        await exams.DeleteDocumentAsync(id, booklet);
        return NoContent();
    }

    // ---------- Adım 1 ----------

    /// <param name="optics">Kitapçık başına bir optik .txt (A, B, ... aynı formatta; her birinin ilk satırı kendi cevap anahtarı).</param>
    /// <param name="opticBooklets">Her optik dosyasının kitapçık harfi; verilmezse yükleme sırasına göre A, B, C...</param>
    [HttpPost("upload")]
    [RequestSizeLimit(20_000_000)]
    public async Task<UploadResultDto> Upload(
        int id, [FromForm] List<IFormFile>? optics, [FromForm] List<string>? opticBooklets, [FromForm] List<IFormFile>? classLists, [FromForm] string? reason)
    {
        optics ??= new();
        opticBooklets ??= new();
        var streams = new List<Stream>();
        try
        {
            Stream Open(IFormFile f) { var s = f.OpenReadStream(); streams.Add(s); return s; }
            return await exams.UploadAsync(id,
                optics.Select((f, i) => new UploadedOptic(f.FileName, Open(f), i < opticBooklets.Count ? opticBooklets[i] : null)).ToList(),
                (classLists ?? new()).Select(f => new UploadedFile(f.FileName, Open(f))).ToList(), reason);
        }
        finally
        {
            foreach (var s in streams) await s.DisposeAsync();
        }
    }

    [HttpGet("optic-rows")]
    public Task<List<OpticRowDto>> OpticRows(int id) => exams.OpticRowsAsync(id);

    // ---------- Adım 2 ----------

    [HttpPut("answer-key")]
    public Task<ExamDetailDto> SaveAnswerKey(int id, SaveAnswerKeyRequest req) => exams.SaveAnswerKeyAsync(id, req);

    /// <summary>Yapay zekâ: soru kağıdından cevap anahtarı okuma (kaydetmez).</summary>
    [HttpPost("answer-key-suggestion")]
    public Task<AnswerKeySuggestionDto> ReadAnswerKey(int id, [FromQuery] string booklet = "A", [FromQuery] int count = 20) =>
        exams.ReadAnswerKeyAsync(id, booklet, count);

    /// <summary>Sorunun soru bankası kodu (kimliği); boş gönderilirse kaldırılır.</summary>
    [HttpPut("questions/{booklet}/{no:int}/code")]
    public async Task<IActionResult> SetQuestionCode(int id, string booklet, int no, SetQuestionCodeRequest req)
    {
        await exams.SetQuestionCodeAsync(id, booklet, no, req.Code);
        return NoContent();
    }

    [HttpPut("questions")]
    public Task<ExamDetailDto> SaveQuestions(int id, SaveQuestionsRequest req) => exams.SaveQuestionsAsync(id, req);

    // ---------- Adım 3 ----------

    [HttpGet("matching")]
    public Task<List<MatchRowDto>> Matching(int id) => exams.MatchingAsync(id);

    [HttpPost("matching/fix")]
    public Task<List<MatchRowDto>> FixMatch(int id, MatchFixRequest req) => exams.FixMatchAsync(id, req);

    [HttpPut("students/{studentId:int}/manual")]
    public Task<List<MatchRowDto>> ManualEntry(int id, int studentId, ManualEntryRequest req) => exams.ManualEntryAsync(id, studentId, req);

    [HttpPut("students/{studentId:int}/info")]
    public Task<List<MatchRowDto>> StudentInfo(int id, int studentId, StudentInfoRequest req) => exams.UpdateStudentInfoAsync(id, studentId, req);

    [HttpPost("matching/confirm")]
    public async Task<IActionResult> ConfirmMatching(int id)
    {
        await exams.AdvanceAsync(id, 4);
        return NoContent();
    }

    // ---------- Adım 4 ----------

    [HttpGet("students")]
    public Task<List<ExamStudentDto>> Students(int id) => exams.StudentsAsync(id);

    [HttpPut("students/scores")]
    public async Task<IActionResult> UpdateScores(int id, List<StudentScoreUpdate> updates)
    {
        await exams.UpdateScoresAsync(id, updates);
        return NoContent();
    }

    [HttpPost("bonus")]
    public async Task<IActionResult> Bonus(int id, BonusRequest req)
    {
        await exams.BonusAsync(id, req);
        return NoContent();
    }

    [HttpPost("components")]
    public Task<ExamComponentDto> AddComponent(int id, SaveComponentRequest req) => exams.SaveComponentAsync(id, null, req);

    [HttpPut("components/{componentId:int}")]
    public Task<ExamComponentDto> UpdateComponent(int id, int componentId, SaveComponentRequest req) => exams.SaveComponentAsync(id, componentId, req);

    [HttpDelete("components/{componentId:int}")]
    public async Task<IActionResult> DeleteComponent(int id, int componentId, [FromBody] ReasonRequest? req)
    {
        await exams.DeleteComponentAsync(id, componentId, req?.Reason);
        return NoContent();
    }

    [HttpPost("components/{componentId:int}/scores")]
    public async Task<ProjectScoresResult> ComponentScores(int id, int componentId, IFormFile file, [FromForm] string? reason)
    {
        await using var s = file.OpenReadStream();
        return await exams.ComponentScoresAsync(id, componentId, s, file.FileName, reason);
    }

    [HttpPost("components/{componentId:int}/fill")]
    public Task<ProjectScoresResult> FillComponent(int id, int componentId, FillComponentRequest req) => exams.FillComponentAsync(id, componentId, req);

    [HttpPut("question-scores")]
    public async Task<IActionResult> QuestionScores(int id, List<QuestionScoresUpdate> updates)
    {
        await exams.QuestionScoresAsync(id, updates);
        return NoContent();
    }

    /// <summary>Klasik soru puanları için doldurulacak Excel şablonu (girilmiş puanlarla).</summary>
    [HttpGet("question-scores/template")]
    public async Task<IActionResult> QuestionScoresTemplate(int id) =>
        File(await exams.QuestionScoresTemplateAsync(id), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"sinav-{id}-puanlar.xlsx");

    [HttpPost("question-scores/excel")]
    public async Task<ProjectScoresResult> QuestionScoresExcel(int id, IFormFile file, [FromForm] string? reason)
    {
        await using var s = file.OpenReadStream();
        return await exams.QuestionScoresExcelAsync(id, s, file.FileName, reason);
    }

    [HttpPost("grades/confirm")]
    public async Task<IActionResult> ConfirmGrades(int id)
    {
        await exams.AdvanceAsync(id, 5);
        return NoContent();
    }

    // ---------- Adım 5 ----------

    /// <summary>Yapay zekâ: soru kağıdından soru–ÖÇ eşleştirme önerisi (kaydetmez).</summary>
    /// <summary>Yapay zekâ: kitapçık kağıtlarını karşılaştırır; aynı sorular ortak soru bankası koduna bağlanır.</summary>
    [HttpPost("booklet-match")]
    public Task<BookletMatchDto> MatchBooklets(int id) => exams.MatchBookletsAsync(id);

    [HttpPost("outcome-suggestions")]
    public Task<OutcomeSuggestionDto> SuggestOutcomes(int id, SuggestOutcomesRequest req) => exams.SuggestOutcomesAsync(id, req.Booklet);

    [HttpPut("question-outcomes")]
    public Task<ExamDetailDto> SaveQuestionOutcomes(int id, SaveQuestionOutcomesRequest req) => exams.SaveQuestionOutcomesAsync(id, req);

    // ---------- Rapor ----------

    /// <summary>Yapay zekâ: başarı verisinden iyileştirme önerileri (kaydetmez).</summary>
    [HttpPost("improvement-suggestions")]
    public Task<ImprovementsDto> SuggestImprovements(int id) => exams.SuggestImprovementsAsync(id);

    /// <summary>Yapay zekâ: notlar + istatistikten sınavın kendisini değerlendiren kısa metin (kaydetmez).</summary>
    [HttpPost("exam-evaluation")]
    public Task<ExamEvaluationDto> EvaluateExam(int id, ExamEvaluationRequest req) => exams.EvaluateExamAsync(id, req.Note);

    [HttpGet("previous-evaluations")]
    public Task<List<PreviousEvaluationDto>> PreviousEvaluations(int id) => exams.PreviousEvaluationsAsync(id);

    [HttpPut("improvement-note")]
    public Task<ExamDetailDto> SaveImprovementNote(int id, SaveImprovementNoteRequest req) => exams.SaveImprovementNoteAsync(id, req);

    [HttpGet("report")]
    public Task<ExamReportDto> Report(int id) => exams.ReportAsync(id);

    /// <param name="anonymous">Toplu paylaşım için öğrenci numara ve adlarını gizler.</param>
    [HttpGet("report.xlsx")]
    public async Task<IActionResult> ReportExcel(int id, [FromQuery] bool anonymous = false)
    {
        var r = await exams.ReportAsync(id);
        return File(ExcelExport.ExamReport(anonymous ? ReportBuilder.Anonymize(r) : r), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{r.CourseCode}-{ExcelExport.ExamTypeName(r.Type)}-rapor.xlsx");
    }

    [HttpGet("report.docx")]
    public async Task<IActionResult> ReportWord(int id, [FromQuery] bool anonymous = false)
    {
        var r = await exams.ReportAsync(id);
        return File(WordExport.ExamReport(anonymous ? ReportBuilder.Anonymize(r) : r), "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            $"{r.CourseCode}-{ExcelExport.ExamTypeName(r.Type)}-rapor.docx");
    }
}
