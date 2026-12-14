using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Optik form şablonu değişiklik talepleri: admin önerir (api/optic-templates), dekan onaylar.</summary>
[ApiController]
[Route("api/optic-requests")]
public class OpticRequestsController(AdminService admin) : ControllerBase
{
    [Authorize(Roles = "Admin,Dean")]
    [HttpGet]
    public Task<List<OpticChangeDto>> Pending() => admin.PendingOpticChangesAsync();

    [Authorize(Roles = "Dean")]
    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        await admin.ResolveOpticChangeAsync(id, approve: true);
        return NoContent();
    }

    [Authorize(Roles = "Dean")]
    [HttpPost("{id:int}/reject")]
    public async Task<IActionResult> Reject(int id)
    {
        await admin.ResolveOpticChangeAsync(id, approve: false);
        return NoContent();
    }
}
