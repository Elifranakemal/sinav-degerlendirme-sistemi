using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Dtos;

namespace Sds.Api.Controllers;

/// <summary>Sistem günlüğü (her API isteği): yalnız admin.</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/logs")]
public class LogsController(AppDbContext db) : ControllerBase
{
    /// <summary>En yeni önce; metin kişi, rol, uç, IP ve tarayıcıda aranır. shortcut: en çok 1000 satır, eskisi süzgeç daraltılarak bulunur.</summary>
    [HttpGet]
    public async Task<List<RequestLogDto>> List([FromQuery] string? q, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] bool writesOnly = false)
    {
        var logs = db.RequestLogs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim().ToLower();
            logs = logs.Where(l => (l.UserName ?? "").ToLower().Contains(s) || (l.Role ?? "").ToLower().Contains(s) || l.Path.ToLower().Contains(s)
                || (l.Ip ?? "").Contains(s) || (l.UserAgent ?? "").ToLower().Contains(s) || l.Method.ToLower() == s);
        }
        if (writesOnly) logs = logs.Where(l => l.Method != "GET");
        if (from is { } f) logs = logs.Where(l => l.At >= f.ToUniversalTime());
        if (to is { } t) logs = logs.Where(l => l.At < t.ToUniversalTime());
        return await logs.OrderByDescending(l => l.Id).Take(1000)
            .Select(l => new RequestLogDto(l.Id, l.At, l.UserName, l.Role, l.Method, l.Path, l.Status, l.DurationMs, l.Ip, l.UserAgent)).ToListAsync();
    }
}
