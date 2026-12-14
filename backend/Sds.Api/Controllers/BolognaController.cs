using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>
/// Bologna'dan dersleri getir: bölüm başkanı yalnız kendi bölümünün programıyla çalışır (program otomatik bulunur);
/// eşleşme yoksa admin bölüme programı bağlar.
/// </summary>
[ApiController]
[Authorize]
[Route("api/bologna")]
public class BolognaController(BolognaService bologna) : ControllerBase
{
    [HttpGet("programs")]
    [Authorize(Roles = "Admin")]
    public Task<List<BolognaProgramDto>> Programs() => bologna.ProgramsAsync();

    [HttpPut("departments/{id:int}/program")]
    [Authorize(Roles = "Admin")]
    public Task SetDepartmentProgram(int id, SetBolognaProgramRequest req) => bologna.SetDepartmentProgramAsync(id, req);

    /// <summary>Bölüm başkanı: kendi bölümünün bağlı programı.</summary>
    [HttpGet("program")]
    [Authorize(Roles = "DepartmentHead")]
    public Task<BolognaProgramDto?> Program() => bologna.ProgramAsync();

    /// <summary>Öğretim elemanı: ders açma talebi için Bologna dersi arama (kod ya da ad).</summary>
    [HttpGet("catalog")]
    [Authorize(Roles = "Instructor")]
    public Task<CourseCatalogDto> Catalog([FromQuery] string? q) => bologna.CatalogAsync(q);

    [HttpGet("preview")]
    [Authorize(Roles = "DepartmentHead")]
    public Task<BolognaPreviewDto> Preview([FromQuery] string year) => bologna.PreviewAsync(year);

    /// <summary>Dekan (admin fakülte seçerek): fakültenin bütün bölümlerinin dersleri ve akademik personeli.</summary>
    [HttpPost("faculty-import")]
    [Authorize(Roles = "Dean,Admin")]
    public Task<BolognaImportResultDto> ImportFaculty(BolognaFacultyImportRequest req) => bologna.ImportFacultyAsync(req);

    [HttpPost("import")]
    [Authorize(Roles = "DepartmentHead")]
    public Task<BolognaImportResultDto> Import(BolognaImportRequest req) => bologna.ImportAsync(req);
}
