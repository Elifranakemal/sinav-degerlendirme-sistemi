using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>MÜDEK program çıktısı raporu (dekan / bölüm başkanı / admin; salt okunur, öğrenci kimliği yok).</summary>
[ApiController]
[Authorize(Roles = "Admin,DepartmentHead")]
[Route("api/mudek")]
public class MudekController(MudekService mudek) : ControllerBase
{
    [HttpGet]
    public Task<MudekReportDto> Get([FromQuery] string? year, [FromQuery] int? departmentId) => mudek.GetAsync(year, departmentId);

    [HttpGet("export.xlsx")]
    public async Task<IActionResult> Export([FromQuery] string? year, [FromQuery] int? departmentId)
    {
        var r = await mudek.GetAsync(year, departmentId);
        return File(ExcelExport.Mudek(r), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"mudek-{r.AcademicYear}.xlsx");
    }
}
