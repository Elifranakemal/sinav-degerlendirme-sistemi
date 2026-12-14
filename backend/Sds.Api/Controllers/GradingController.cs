using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Domain;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Notlandırma yönetmeliği (ağırlıklar, geçme eşiği, harf notu aralıkları, ÖÇ hedefi): admin ve dekan düzenler.</summary>
[ApiController]
[Authorize(Roles = "Admin,Dean")]
[Route("api/grading")]
public class GradingController(AdminService admin) : ControllerBase
{
    [HttpGet]
    public Task<GradingSettingsDto> Get([FromQuery] int? facultyId, [FromQuery] string? year, [FromQuery] TermSeason? season) => admin.GradingAsync(facultyId, year, season);

    /// <summary>Kapsamdaki (fakülte + genel) tüm kural sürümleri: yeni dönemde geçmiş bir format seçilebilsin diye.</summary>
    [HttpGet("versions")]
    public Task<List<GradingSettingsDto>> Versions([FromQuery] int? facultyId) => admin.GradingVersionsAsync(facultyId);

    [HttpPut]
    public Task<GradingSettingsDto> Save(GradingSettingsDto req) => admin.SaveGradingAsync(req);
}
