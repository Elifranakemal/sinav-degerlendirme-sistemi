using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Sds.Api.Domain;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(AccountService accounts, IOptions<SsoOptions> ssoOptions, MailService mail) : ControllerBase
{
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public Task<LoginResponse> Login(LoginRequest req) => accounts.LoginAsync(req);

    // ---------- Kurumsal kimlik doğrulama (OpenID Connect) ----------

    /// <summary>Giriş ekranı için: kurumsal giriş açık mı, düğmede ne yazsın; e-posta kapalıysa şifre yenileme yalnız onaylı yoldan.</summary>
    [HttpGet("sso/config")]
    public object SsoConfig() => new { enabled = ssoOptions.Value.Enabled, displayName = ssoOptions.Value.DisplayName, mail = mail.Enabled };

    /// <summary>Kurumun giriş sayfasına yönlendirir.</summary>
    [HttpGet("sso")]
    [EnableRateLimiting("login")]
    public IActionResult Sso() => ssoOptions.Value.Enabled
        ? Challenge(new AuthenticationProperties { RedirectUri = "/api/auth/sso/done" }, SsoOptions.Scheme)
        : NotFound(new { message = "Kurumsal giriş bu kurulumda tanımlı değil." });

    /// <summary>
    /// Kimlik sağlayıcıdan dönüş: doğrulanan e-postayla kayıtlı kullanıcıya sistemin JWT'si verilir ve giriş sayfasına
    /// adres parçasıyla (#sso=…) dönülür; parça sunucuya gönderilmez, günlüklere düşmez. Kısa ömürlü çerez hemen silinir.
    /// </summary>
    [HttpGet("sso/done")]
    public async Task<IActionResult> SsoDone()
    {
        if (!ssoOptions.Value.Enabled) return NotFound();
        var result = await HttpContext.AuthenticateAsync(SsoOptions.CookieScheme);
        await HttpContext.SignOutAsync(SsoOptions.CookieScheme);
        if (!result.Succeeded) return Redirect(SsoOptions.ErrorRedirect("Kurumsal giriş tamamlanamadı; tekrar deneyin."));
        // Kimlik sağlayıcı e-postayı doğrulanmamış bildiriyorsa (ör. Entra'da kullanıcının değiştirebildiği adres) giriş verilmez.
        if (result.Principal!.FindFirst("email_verified")?.Value is { } verified && verified.Equals("false", StringComparison.OrdinalIgnoreCase))
            return Redirect(SsoOptions.ErrorRedirect("Kurumsal hesabınızın e-posta adresi doğrulanmamış; sistem yöneticisine başvurun."));
        var email = ssoOptions.Value.EmailClaims.Split(',', StringSplitOptions.TrimEntries)
            .Select(c => result.Principal!.FindFirst(c)?.Value).FirstOrDefault(v => v?.Contains('@') == true);
        try
        {
            var login = await accounts.SsoLoginAsync(email, ssoOptions.Value.Domains);
            return Redirect("/giris#sso=" + Uri.EscapeDataString(login.Token));
        }
        catch (AppException ex)
        {
            return Redirect(SsoOptions.ErrorRedirect(ex.Message));
        }
    }

    [Authorize]
    [HttpPost("switch-role")]
    public Task<LoginResponse> SwitchRole(SwitchRoleRequest req) => accounts.SwitchRoleAsync(req.Role);

    [Authorize(Roles = "Admin")]
    [HttpPost("impersonate")]
    public Task<LoginResponse> Impersonate(ImpersonateRequest req) => accounts.ImpersonateAsync(req);

    [Authorize]
    [HttpGet("me")]
    public Task<UserDto> Me() => accounts.MeAsync();

    [HttpPost("forgot-password")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest req)
    {
        await accounts.ForgotPasswordAsync(req);
        return Ok(new { message = "Talebiniz onaya gönderildi. Yetkiliniz (öğretim elemanı için bölüm başkanı) onayladığında yeni şifrenizle giriş yapabilirsiniz." });
    }

    [HttpPost("reset-link")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ResetLink(ResetLinkRequest req)
    {
        await accounts.SendResetLinkAsync(req);
        return Ok(new { message = "Şifre sıfırlama bağlantısı e-postanıza gönderildi (1 saat geçerli)." });
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req)
    {
        await accounts.ResetWithTokenAsync(req);
        return Ok(new { message = "Şifreniz değiştirildi; yeni şifrenizle giriş yapabilirsiniz." });
    }

    [Authorize]
    [HttpPost("change-password")]
    [EnableRateLimiting("login")] // çalınmış belirteçle mevcut şifre denenemesin
    public Task<LoginResponse> ChangePassword(ChangePasswordRequest req) => accounts.ChangePasswordAsync(req);

    /// <summary>Onaylayanın (bölüm başkanı, dekan, admin) görebildiği şifre talepleri.</summary>
    [Authorize(Roles = "Admin,Dean,DepartmentHead")]
    [HttpGet("password-resets")]
    public Task<List<ResetRequestDto>> PasswordResets([FromQuery] ResetStatus status = ResetStatus.Pending) => accounts.ResetsAsync(status);

    [Authorize(Roles = "Admin,Dean,DepartmentHead")]
    [HttpPost("password-resets/{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        await accounts.ResolveAsync(id, approve: true);
        return NoContent();
    }

    [Authorize(Roles = "Admin,Dean,DepartmentHead")]
    [HttpPost("password-resets/{id:int}/reject")]
    public async Task<IActionResult> Reject(int id)
    {
        await accounts.ResolveAsync(id, approve: false);
        return NoContent();
    }
}
