using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Silinen ders ve sınavlar: listele, geri al (30 gün).</summary>
[ApiController]
[Authorize]
[Route("api/trash")]
public class TrashController(Trash trash) : ControllerBase
{
    [HttpGet]
    public Task<List<TrashItemDto>> List() => trash.ListAsync();

    [HttpPost("courses/{id:int}/restore")]
    public Task RestoreCourse(int id) => trash.RestoreCourseAsync(id);

    [HttpPost("exams/{id:int}/restore")]
    public Task RestoreExam(int id) => trash.RestoreExamAsync(id);
}
