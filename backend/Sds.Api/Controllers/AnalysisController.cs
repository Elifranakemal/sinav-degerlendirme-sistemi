using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/analysis")]
public class AnalysisController(AnalysisService analysis) : ControllerBase
{
    /// <summary>Kapsamdaki derslerin analiz durumu (bölüm başkanı, dekan, admin).</summary>
    [HttpGet("inbox")]
    public Task<List<AnalysisInboxRowDto>> Inbox([FromQuery] string? year) => analysis.InboxAsync(year);

    [HttpGet("courses/{courseId:int}")]
    public Task<AnalysisInboxRowDto> ForCourse(int courseId) => analysis.ForCourseAsync(courseId);

    [HttpPost("exams/{examId:int}/send")]
    public async Task<IActionResult> Send(int examId, SendAnalysisRequest req)
    {
        await analysis.SendAsync(examId, req.Note);
        return NoContent();
    }

    [HttpPost("requests")]
    public async Task<IActionResult> Request(CreateAnalysisRequest req)
    {
        await analysis.RequestAsync(req);
        return NoContent();
    }

    [HttpDelete("requests/{id:int}")]
    public async Task<IActionResult> Cancel(int id)
    {
        await analysis.CancelRequestAsync(id);
        return NoContent();
    }
}
