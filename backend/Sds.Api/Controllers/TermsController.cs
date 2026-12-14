using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Akademik dönemler (güz/bahar): dekanlık kendi fakültesininkini, admin hepsini kapatır, yeniden açar, arşivler.</summary>
[ApiController]
[Authorize(Roles = "Admin,Dean")]
[Route("api/terms")]
public class TermsController(TermService terms) : ControllerBase
{
    [HttpGet]
    public Task<List<TermDto>> List([FromQuery] int? facultyId) => terms.ListAsync(facultyId);

    /// <summary>Yeni dönem açar (gerekçe zorunlu); ardından arayüz optik form ve harf notu aralığı adımlarına geçer.</summary>
    [HttpPost]
    public Task<List<TermDto>> Open(OpenTermRequest req) => terms.OpenAsync(req);

    [HttpPut]
    public Task<List<TermDto>> SetStatus(SetTermStatusRequest req) => terms.SetStatusAsync(req);
}
