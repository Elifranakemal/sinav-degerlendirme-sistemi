using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(Db.ConnectionString(builder.Configuration.GetConnectionString("Default"))));
builder.Services.AddHttpContextAccessor();
// Servis katmanı: controller'lar yalnız HTTP'yi servis çağrısına çevirir, iş kuralları burada.
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<MailService>();
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<CourseService>();
builder.Services.AddScoped<ExamService>();
builder.Services.AddScoped<AnalysisService>();
builder.Services.AddHttpClient<IExamAi, GeminiExamAi>(c => c.Timeout = TimeSpan.FromMinutes(2));
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<TermService>();
builder.Services.AddScoped<Trash>();
builder.Services.AddScoped<OverviewService>();
builder.Services.AddScoped<MudekService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<BolognaService>();
builder.Services.AddScoped<MeasureService>();
builder.Services.AddScoped<PrivacyService>();
builder.Services.AddHttpClient<IBolognaClient, BolognaClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Bologna:BaseUrl"] ?? "https://bologna.selcuk.edu.tr/");
    c.Timeout = TimeSpan.FromSeconds(60);
    c.MaxResponseContentBufferSize = 5_000_000; // beklenmedik büyük yanıt belleği şişirmesin
    c.DefaultRequestHeaders.UserAgent.ParseAdd("SDS-Bologna/1.0");
})
// Çerez yok: site aynı oturum çerezli istekleri sıraya sokuyor (118 ders 3 dk); çerezsiz paralel istekler birkaç saniyede biter.
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false });

// Üretimde anahtar ortam değişkeninden gelir (Jwt__Key); repodaki geliştirme anahtarıyla çalışmayı reddet.
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrEmpty(jwtKey) || jwtKey.Length < 32 || (!builder.Environment.IsDevelopment() && jwtKey.StartsWith("gelistirme-")))
    throw new InvalidOperationException("Jwt:Key ayarlanmamış ya da geliştirme anahtarı; en az 32 karakterlik gizli bir anahtar verin (Jwt__Key).");

var authBuilder = builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Issuer"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
    });

// Kurumsal kimlik doğrulama (OpenID Connect: Microsoft Entra ID / Google Workspace / Keycloak…). Sso:Authority yoksa kapalı.
// Akış: /api/auth/sso → kurum giriş sayfası → /api/auth/sso/callback (kısa ömürlü çerez) → /api/auth/sso/done → sistemin JWT'si.
var sso = builder.Configuration.GetSection("Sso");
if (!string.IsNullOrWhiteSpace(sso["Authority"]))
{
    authBuilder
        .AddCookie(SsoOptions.CookieScheme, o =>
        {
            o.Cookie.Name = "sds_sso";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5); // yalnız JWT'ye çevrilene kadar
        })
        .AddOpenIdConnect(SsoOptions.Scheme, o =>
        {
            o.SignInScheme = SsoOptions.CookieScheme;
            o.Authority = sso["Authority"];
            o.ClientId = sso["ClientId"];
            o.ClientSecret = sso["ClientSecret"];
            o.ResponseType = "code";
            o.UsePkce = true;
            // Dönüş üst düzey GET ile: doğrulama çerezleri SameSite=Lax gider (form_post için SameSite=None + HTTPS gerekirdi).
            o.ResponseMode = "query";
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.NonceCookie.SameSite = SameSiteMode.Lax;
            // HTTPS'te Secure; düz HTTP'deki kurulumda da çalışsın (nginx X-Forwarded-Proto iletir).
            o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.CallbackPath = "/api/auth/sso/callback";
            o.RequireHttpsMetadata = sso.GetValue("RequireHttps", true);
            o.MapInboundClaims = false;
            o.GetClaimsFromUserInfoEndpoint = true;
            o.Scope.Clear();
            foreach (var s in (sso["Scopes"] ?? "openid profile email").Split(' ', StringSplitOptions.RemoveEmptyEntries)) o.Scope.Add(s);
            o.Events.OnRemoteFailure = ctx =>
            {
                ctx.Response.Redirect(SsoOptions.ErrorRedirect("Kurumsal giriş tamamlanamadı; tekrar deneyin."));
                ctx.HandleResponse();
                return Task.CompletedTask;
            };
        });
}
builder.Services.Configure<SsoOptions>(sso);
builder.Services.AddAuthorization();

// Giriş ve şifre talebi: IP başına dakikada 10 deneme.
// Ters vekil (nginx) arkasında gerçek IP için ASPNETCORE_FORWARDEDHEADERS_ENABLED=true verilir (docker-compose.yml).
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (ctx, ct) => new ValueTask(ctx.HttpContext.Response.WriteAsJsonAsync(
        new { message = "Çok fazla deneme yapıldı; bir dakika sonra tekrar deneyin." }, ct));
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"])
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Sınav Değerlendirme Sistemi API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = [],
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    // Demo hesaplar (tahmin edilebilir şifre) yalnız açıkça istenirse: Seed__Demo=true (docker-compose SEED_DEMO).
    var seed = await Seeder.SeedAsync(db, new Seeder.Settings(
        Demo: app.Configuration.GetValue<bool>("Seed:Demo"),
        AdminEmail: app.Configuration["Admin:Email"] is { Length: > 0 } adminEmail ? adminEmail : "admin@selcuk.edu.tr",
        AdminPassword: app.Configuration["Admin:Password"]));
    if (seed.GeneratedAdminPassword is { } generated)
        app.Logger.LogWarning("İlk kurulum: admin hesabı açıldı ({Email}), geçici şifre: {Password} — ilk girişte değiştirilmesi zorunludur.",
            app.Configuration["Admin:Email"] is { Length: > 0 } e ? e : "admin@selcuk.edu.tr", generated);
    if (seed.RetiredDemoAccounts.Count > 0)
        app.Logger.LogWarning("Demo şifresiyle açılan hesapların şifresi geçersiz kılındı: {Accounts}. Bu kullanıcılar \"Şifremi unuttum\" ile yeni şifre almalı.",
            string.Join(", ", seed.RetiredDemoAccounts));
    if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("Seed:Demo"))
    {
        if (string.IsNullOrEmpty(app.Configuration["Smtp:Host"]))
            app.Logger.LogWarning("Smtp__Host tanımlı değil: hesap açma ve şifre sıfırlama e-postaları gönderilemez (istekler hata döner).");
        if (string.IsNullOrEmpty(app.Configuration["App:Url"]))
            app.Logger.LogWarning("App__Url tanımlı değil: e-postadaki bağlantılar varsayılan (localhost) adresle kurulur.");
    }
    if (await Trash.PurgeAsync(db, DateTime.UtcNow) is > 0 and var purged)
        app.Logger.LogInformation("Çöp kutusunda süresi dolan {Count} kayıt kalıcı silindi.", purged);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Sistem günlüğü: her API isteği (gövde hariç) yanıt kodu ve süresiyle; kimlik doğrulama içeride çalıştığı için kullanıcı sonradan okunur.
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(); return; }
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var crashed = false;
    try { await next(); }
    catch { crashed = true; throw; }
    finally
    {
        try
        {
            using var scope = ctx.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var logDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var u = ctx.User;
            logDb.RequestLogs.Add(new RequestLog
            {
                UserId = int.TryParse(u.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : null,
                UserName = u.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value is { } n ? $"{n} <{u.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value}>" : null,
                Role = u.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value,
                Method = ctx.Request.Method,
                Path = (ctx.Request.Path + ctx.Request.QueryString.Value)[..Math.Min(1000, (ctx.Request.Path + ctx.Request.QueryString.Value).Length)],
                Status = crashed ? 500 : ctx.Response.StatusCode,
                DurationMs = (int)sw.ElapsedMilliseconds,
                Ip = ctx.Connection.RemoteIpAddress?.ToString(),
                UserAgent = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(300, ua.Length)] : null,
            });
            await logDb.SaveChangesAsync();
        }
        catch (Exception e) { app.Logger.LogWarning(e, "Sistem günlüğü yazılamadı"); } // günlük hatası isteği bozmasın
    }
});

// Servis katmanının AppException'larını { message } gövdeli HTTP yanıtına çevir.
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (AppException ex) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = ex.Status;
        await ctx.Response.WriteAsJsonAsync(new { message = ex.Message });
    }
});

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();

// Geçici şifreli hesap, şifresini değiştirene kadar yalnız kendi bilgisini görür ve şifresini değiştirir. Servislerdeki
// kontrol (AccessService.MeAsync) her uçta çağrılmıyordu; burada tek yerde, bütün uçlar için uygulanır. Pasif hesap da durur.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (ctx.User.Identity?.IsAuthenticated == true
        && !path.StartsWithSegments("/api/auth/me") && !path.StartsWithSegments("/api/auth/change-password")
        && int.TryParse(ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId))
    {
        var state = await ctx.RequestServices.GetRequiredService<AppDbContext>().Users
            .Where(u => u.Id == userId).Select(u => new { u.IsActive, u.MustChangePassword, u.SecurityStamp }).FirstOrDefaultAsync();
        if (state is null || !state.IsActive) throw new AppException(StatusCodes.Status401Unauthorized, "Hesabınız pasif durumda.");
        // Şifre değişince eski belirteçler düşer; damgasız (eski sürüm) belirteç de geçersizdir.
        if (ctx.User.FindFirst(AccessService.StampClaim)?.Value != state.SecurityStamp)
            throw new AppException(StatusCodes.Status401Unauthorized, "Oturumunuz sona erdi; yeniden giriş yapın.");
        // Yönetici hocanın yerine geçtiyse hocanın bekleyen şifre değişikliği onu engellemez (AccessService ile aynı kural).
        if (state.MustChangePassword && ctx.User.FindFirst(AccessService.ImpersonatorClaim) is null) throw AppException.Forbidden("Devam etmek için önce geçici şifrenizi değiştirin.");
    }
    await next();
});
app.UseAuthorization();
app.MapControllers();

// Tek konteynerli kurulum (Render vb.): arayüz derlemesi wwwroot'taysa API onu da sunar; nginx'li docker-compose'da wwwroot yoktur.
if (Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot")))
{
    // nginx'teki headers.conf'un karşılığı.
    app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "same-origin";
        h.StrictTransportSecurity = "max-age=31536000";
        await next();
    });
    var types = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
    types.Mappings[".mjs"] = "text/javascript"; // PDF.js worker'ı modül olarak yüklenir
    app.UseStaticFiles(new StaticFileOptions
    {
        ContentTypeProvider = types,
        // Vite dosya adları içerik özeti taşır; index.html önbelleklenmez ki güncellemeden sonra eski arayüz kalmasın.
        OnPrepareResponse = c => c.Context.Response.Headers.CacheControl =
            c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
    });
    app.MapFallbackToFile("index.html", new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
}

app.Run();

/// <summary>Barındırma platformları (Neon, Render) bağlantıyı postgres://kullanıcı:şifre@host/db URL'si olarak verir; Npgsql anahtar=değer biçimi ister.</summary>
public static class Db
{
    public static string? ConnectionString(string? cs)
    {
        if (cs is null || !(cs.StartsWith("postgres://") || cs.StartsWith("postgresql://"))) return cs;
        var u = new Uri(cs);
        var user = u.UserInfo.Split(':', 2);
        return $"Host={u.Host};Port={(u.Port > 0 ? u.Port : 5432)};Database={u.AbsolutePath.TrimStart('/')};" +
               $"Username={Uri.UnescapeDataString(user[0])};Password={Uri.UnescapeDataString(user.ElementAtOrDefault(1) ?? "")};SSL Mode=Require";
    }
}

public partial class Program;
