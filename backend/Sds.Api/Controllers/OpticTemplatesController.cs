using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Optik form şablonları: admin ve dekan düzenler. Dekanın kaydı hemen uygulanır, admininki dekan onayına gider.</summary>
[ApiController]
[Authorize(Roles = "Admin,Dean")]
[Route("api/optic-templates")]
public class OpticTemplatesController(AdminService admin) : ControllerBase
{
    [HttpGet]
    public Task<List<OpticTemplateDto>> List() => admin.OpticTemplatesAsync();

    /// <summary>Ek alan için hazır türler: ad, sütun sayısı, değer biçimi ve örnek değerler.</summary>
    [HttpGet("extra-kinds")]
    public IReadOnlyList<ExtraKind> ExtraKinds() => OpticExtraKinds.All;

    /// <summary>Dekan: fakültenin aktif şablonu (null = otomatik). Onaysız, gerekçeli.</summary>
    [HttpPut("active")]
    public async Task<IActionResult> SetActive(SetActiveTemplateRequest req)
    {
        await admin.SetActiveTemplateAsync(req.TemplateId, req.Reason);
        return NoContent();
    }

    [HttpPost]
    public Task<OpticSaveResult> Create(OpticSettingsDto req) => admin.RequestOpticChangeAsync(null, req);

    [HttpPut("{id:int}")]
    public Task<OpticSaveResult> Update(int id, OpticSettingsDto req) => admin.RequestOpticChangeAsync(id, req);

    /// <summary>Kaydetmeden önce: örnek dosya bu ayarlarla nasıl okunur.</summary>
    [HttpPost("preview")]
    [RequestSizeLimit(3_000_000)]
    public Task<OpticPreviewDto> Preview(OpticPreviewRequest req) => admin.OpticPreviewAsync(req);
}
