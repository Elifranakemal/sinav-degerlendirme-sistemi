using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Dekan ve bölüm başkanının salt okunur kapsam özeti.</summary>
[ApiController]
[Authorize(Roles = "Admin,Dean,DepartmentHead")]
[Route("api/overview")]
public class OverviewController(OverviewService overview) : ControllerBase
{
    [HttpGet]
    public Task<OverviewDto> Get([FromQuery] string? year, [FromQuery] int? departmentId) => overview.GetAsync(year, departmentId);

    /// <summary>Bölüm/fakülte raporu (Excel); ekrandaki özetle aynı veriden, öğrenci kimliği içermez.</summary>
    [HttpGet("export.xlsx")]
    public async Task<IActionResult> Export([FromQuery] string? year, [FromQuery] int? departmentId)
    {
        var o = await overview.GetAsync(year, departmentId);
        return File(ExcelExport.Overview(o), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"rapor-{o.AcademicYear}.xlsx");
    }
}
