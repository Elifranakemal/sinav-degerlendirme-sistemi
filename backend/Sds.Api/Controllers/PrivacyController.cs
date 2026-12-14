using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

public record AnonymizeRequest(string? Reason);

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/privacy")]
public class PrivacyController(PrivacyService privacy) : ControllerBase
{
    [HttpGet("student/{studentNo}")]
    public Task<List<StudentRecordDto>> Export(string studentNo) => privacy.ExportAsync(studentNo);

    [HttpPost("student/{studentNo}/anonymize")]
    public async Task<object> Anonymize(string studentNo, AnonymizeRequest req) => new { records = await privacy.AnonymizeAsync(studentNo, req.Reason) };
}
