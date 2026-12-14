using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/audit")]
public class AuditController(AuditService audit) : ControllerBase
{
    /// <summary>İşlem kayıtları: courseId verilirse o dersin kaydı, yoksa rolün kapsamı (admin, dekan, bölüm başkanı).</summary>
    [HttpGet]
    public Task<List<AuditLogDto>> List([FromQuery] int? courseId, [FromQuery] AuditFilter filter) => audit.ListAsync(courseId, filter);

    /// <summary>Süzgece uyan işlem kayıtlarını Excel olarak indirir.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] int? courseId, [FromQuery] AuditFilter filter) =>
        File(await audit.ExportAsync(courseId, filter), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "islem-kayitlari.xlsx");

    [HttpGet("facets")]
    public Task<AuditFacetsDto> Facets([FromQuery] int? courseId) => audit.FacetsAsync(courseId);
}
