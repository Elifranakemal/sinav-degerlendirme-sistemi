using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Giriş ve şifre işlemleri. Şifremi unuttum iki yoldan: (1) e-postaya gelen tek kullanımlık bağlantıyla yeni şifre (onaysız);
/// (2) e-postasına erişemeyen kullanıcı yeni şifresini girer, talep onaylanınca geçerli olur.
/// Onaylayan: öğretim elemanı için bölüm başkanı, bölüm başkanı için dekan, dekan için admin. Admin her talebi görebilir (yedek).
/// </summary>
public class AccountService(AppDbContext db, AuthService auth, AccessService access, MailService mail, AuditService audit)
{
    IQueryable<User> UsersWithScope => db.Users.Include(u => u.Department).ThenInclude(d => d!.Faculty).Include(u => u.Faculty);

    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    /// <summary>
    /// IP başına deneme sınırına ek olarak hesap kilidi: art arda <see cref="MaxFailedLogins"/> hatalı şifrede hesap <see cref="LockTime"/> kilitlenir
    /// (farklı IP'lerden tahmin denemesine karşı). Kilitliyken doğru şifre de kabul edilmez; şifre sıfırlama kilidi açar.
    /// </summary>
    public async Task<LoginResponse> LoginAsync(LoginRequest req)
    {
        var user = await UsersWithScope.FirstOrDefaultAsync(u => u.Email == req.Email.Trim().ToLower());
        if (user?.LockedUntil is { } until && until > DateTime.UtcNow)
            throw new AppException(StatusCodes.Status423Locked,
                $"Çok fazla hatalı deneme yapıldı; hesap {Math.Ceiling((until - DateTime.UtcNow).TotalMinutes)} dakika kilitli. \"Şifremi unuttum\" ile hemen açabilirsiniz.");
        if (user is null) AuthService.BurnTime(req.Password);
        if (user is null || !AuthService.Verify(user, req.Password))
        {
            if (user is not null)
            {
                if (++user.FailedLogins >= MaxFailedLogins)
                {
                    (user.FailedLogins, user.LockedUntil) = (0, DateTime.UtcNow.Add(LockTime));
                    db.AuditLogs.Add(new AuditLog // oturum yok: kayıt hesabın kendisi adına
                    {
                        UserId = user.Id, UserName = user.FullName, Action = "Hesap kilitlendi", Subject = $"{user.FullName} <{user.Email}>",
                        NewValue = $"{MaxFailedLogins} hatalı şifre, {LockTime.TotalMinutes:0} dk", FacultyId = user.FacultyId, DepartmentId = user.DepartmentId,
                    });
                }
                await db.SaveChangesAsync();
            }
            throw new AppException(StatusCodes.Status401Unauthorized, "E-posta veya şifre hatalı.");
        }
        if (user.FailedLogins > 0 || user.LockedUntil is not null)
        {
            (user.FailedLogins, user.LockedUntil) = (0, null);
            await db.SaveChangesAsync();
        }
        if (!user.IsActive) throw new AppException(StatusCodes.Status401Unauthorized, "Hesabınız pasif durumda; sistem yöneticisine başvurun.");
        return new LoginResponse(auth.CreateToken(user), AuthService.ToDto(user));
    }

    /// <summary>
    /// Kurumsal kimlik sağlayıcısının doğruladığı e-postayla giriş. Hesap otomatik açılmaz: kullanıcıyı yine admin ya da bölüm başkanı açar.
    /// İlk şifresini henüz değiştirmemiş kullanıcının e-postayla gönderilen geçici şifresi geçersiz kılınır (artık kurumsal hesapla girer).
    /// </summary>
    public async Task<LoginResponse> SsoLoginAsync(string? email, IEnumerable<string> allowedDomains)
    {
        var normalized = (email ?? "").Trim().ToLowerInvariant();
        if (!normalized.Contains('@'))
            throw new AppException(StatusCodes.Status401Unauthorized, "Kurumsal hesaptan e-posta adresi alınamadı; sistem yöneticisine başvurun.");
        var domains = allowedDomains.Select(d => d.Trim().TrimStart('@').ToLowerInvariant()).ToList();
        if (domains.Count > 0 && !domains.Any(d => normalized.EndsWith("@" + d)))
            throw new AppException(StatusCodes.Status401Unauthorized, $"Yalnız {string.Join(", ", domains.Select(d => "@" + d))} uzantılı kurumsal hesaplarla giriş yapılabilir.");
        var user = await UsersWithScope.FirstOrDefaultAsync(u => u.Email == normalized)
                   ?? throw new AppException(StatusCodes.Status401Unauthorized, $"{normalized} için sistemde kayıtlı kullanıcı yok; hesabınızı sistem yöneticisi ya da bölüm başkanınız açmalı.");
        if (!user.IsActive) throw new AppException(StatusCodes.Status401Unauthorized, "Hesabınız pasif durumda; sistem yöneticisine başvurun.");
        if (user.MustChangePassword)
        {
            user.PasswordHash = AuthService.Hash(user, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            user.RotateSecurityStamp();
            user.MustChangePassword = false;
            await db.SaveChangesAsync();
        }
        return new LoginResponse(auth.CreateToken(user), AuthService.ToDto(user));
    }

    public async Task<UserDto> MeAsync()
    {
        var me = await access.MeAsync(allowPendingPasswordChange: true);
        return Dto(await UsersWithScope.FirstAsync(u => u.Id == me.Id));
    }

    /// <summary>Yerine geçen admin hesabın e-postasını görmez; arayüz geçişi bildiren şeridi gösterir.</summary>
    UserDto Dto(User u) => access.Impersonator is { } imp
        ? AuthService.ToDto(u, access.MyRoles) with { Email = "", MustChangePassword = false, ImpersonatedBy = imp.FullName, ImpersonationReason = access.ImpersonationReason }
        : AuthService.ToDto(u, access.MyRoles);

    /// <summary>
    /// Admin, gerekçe yazarak öğretim elemanı/bölüm başkanı/dekan hesabına geçer ve onun yetkileriyle düzenleme yapar.
    /// Geçiş ve sonraki tüm işlemler adminin adına, gerekçeyle kaydedilir; şifre ve kişisel bilgi işlemleri kapalıdır. Admin hesabına geçilmez.
    /// </summary>
    public async Task<LoginResponse> ImpersonateAsync(ImpersonateRequest req)
    {
        var me = await access.MeAsync();
        if (me.Role != UserRole.Admin || access.Impersonator is not null) throw AppException.Forbidden("Kullanıcı yerine yalnız sistem yöneticisi geçebilir.");
        var reason = req.Reason?.Trim() ?? "";
        if (reason.Length < 10) throw AppException.BadRequest("Gerekçe en az 10 karakter olmalı.");
        var target = await UsersWithScope.FirstOrDefaultAsync(u => u.Id == req.UserId && u.IsActive)
                     ?? throw AppException.NotFound("Aktif kullanıcı bulunamadı.");
        if (target.Role == UserRole.Admin) throw AppException.BadRequest("Başka bir yöneticinin hesabına geçilemez.");
        await audit.AddAsync("Kullanıcı yerine geçildi", subject: target.FullName, reason: reason,
            departmentId: target.DepartmentId, facultyId: target.FacultyId ?? target.Department?.FacultyId);
        await db.SaveChangesAsync();
        return new LoginResponse(auth.CreateToken(target, null, me, reason),
            AuthService.ToDto(target) with { Email = "", MustChangePassword = false, ImpersonatedBy = me.FullName, ImpersonationReason = reason });
    }

    /// <summary>Paneller arası geçiş (ör. bölüm başkanı → öğretim elemanı): hesabın sahip olduğu rol için yeni belirteç.</summary>
    public async Task<LoginResponse> SwitchRoleAsync(UserRole role)
    {
        var me = await access.MeAsync();
        if (!access.MyRoles.Contains(role)) throw AppException.Forbidden("Bu panele erişiminiz yok.");
        var user = await UsersWithScope.FirstAsync(u => u.Id == me.Id);
        AccessService.ActAs(db, user, role); // ana rol veritabanında kalır
        return new LoginResponse(auth.CreateToken(user, null, access.Impersonator, access.ImpersonationReason), Dto(user));
    }

    /// <summary>
    /// Kimlik yalnız e-postayla belirlenir; başkası adına açılan talebe karşı koruma onaylayanın kişiyle teyididir.
    /// Kayıtlı aktif hesap yoksa kullanıcı uyarılır (hesap varlığını açığa vurur; deneme sınırı IP başına dakikada 10).
    /// Yeni talep bekleyen eskisini geçersiz kılar.
    /// </summary>
    public async Task ForgotPasswordAsync(ForgotPasswordRequest req)
    {
        AuthService.EnsureStrong(req.NewPassword);
        var user = await ActiveUserAsync(req.Email);
        var ip = access.ClientIp ?? "";
        // Aynı IP'nin eski bekleyen talebi yenisiyle değişir; başka IP'lerin talepleri yan yana durur, yani başkası meşru talebi silemez.
        await db.PasswordResetRequests.Where(r => r.UserId == user.Id && r.Status == ResetStatus.Pending && r.RequestIp == ip).ExecuteDeleteAsync();
        var cutoff = DateTime.UtcNow - RequestLife;
        if (await db.PasswordResetRequests.CountAsync(r => r.UserId == user.Id && r.Status == ResetStatus.Pending && r.CreatedAt > cutoff) >= MaxPendingPerUser)
            throw AppException.BadRequest("Bu hesap için çok sayıda bekleyen şifre talebi var; yetkilinizle görüşün.");
        db.PasswordResetRequests.Add(new PasswordResetRequest { UserId = user.Id, NewPasswordHash = AuthService.Hash(user, req.NewPassword), RequestIp = ip });
        LogAnonymous(user, "Şifre talebi açıldı", reason: $"IP {ip}");
        await db.SaveChangesAsync();
    }

    /// <summary>Bekleyen şifre talebi bu süre sonunda geçersiz olur (eski talep aylar sonra onaylanıp saldırganın şifresini geçerli kılmasın).</summary>
    public static readonly TimeSpan RequestLife = TimeSpan.FromDays(3);
    public const int MaxPendingPerUser = 5;

    /// <summary>Oturum yokken yapılan kritik işlem (talep, bağlantı isteği/kullanımı): kayıt hesabın kendisi adına düşer. Çağıran kaydeder.</summary>
    void LogAnonymous(User u, string action, string? newValue = null, string? reason = null) => db.AuditLogs.Add(new AuditLog
    {
        UserId = u.Id, UserName = u.FullName, Action = action, Subject = $"{u.FullName} <{u.Email}>", NewValue = newValue, Reason = reason,
        FacultyId = u.FacultyId, DepartmentId = u.DepartmentId,
    });

    async Task<User> ActiveUserAsync(string email) =>
        await db.Users.FirstOrDefaultAsync(u => u.Email == email.Trim().ToLower() && u.IsActive)
        ?? throw AppException.NotFound("Bu e-posta ile kayıtlı aktif bir hesap yok. E-postanızı kontrol edin ya da sistem yöneticisine başvurun.");

    public static readonly TimeSpan ResetLinkLife = TimeSpan.FromHours(1);

    /// <summary>Şifremi unuttum (1): e-postaya 1 saat geçerli, tek kullanımlık sıfırlama bağlantısı.</summary>
    public async Task SendResetLinkAsync(ResetLinkRequest req)
    {
        var user = await ActiveUserAsync(req.Email);
        var link = $"{mail.AppUrl}/sifre-sifirla?token={Uri.EscapeDataString(auth.ResetToken(user, ResetLinkLife))}";
        try
        {
            await mail.SendAsync(user.Email, "Sınav Değerlendirme Sistemi — şifre sıfırlama",
                $"Merhaba {user.FullName},\n\nŞifrenizi sıfırlamak için aşağıdaki bağlantıyı açın (1 saat geçerli, tek kullanımlık):\n{link}\n\n" +
                "Bu talebi siz yapmadıysanız bu e-postayı dikkate almayın; şifreniz değişmez.");
        }
        catch (Exception ex) when (ex is System.Net.Mail.SmtpException or IOException)
        {
            throw new AppException(StatusCodes.Status502BadGateway, "E-posta gönderilemedi; sistem yöneticisine başvurun.");
        }
        LogAnonymous(user, "Şifre sıfırlama bağlantısı istendi", reason: $"IP {access.ClientIp}");
        await db.SaveChangesAsync();
    }

    public async Task ResetWithTokenAsync(ResetPasswordRequest req)
    {
        AuthService.EnsureStrong(req.NewPassword);
        var id = AuthService.ResetTokenUserId(req.Token);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsActive);
        if (user is null || !auth.CheckResetToken(user, req.Token))
            throw AppException.BadRequest("Bağlantı geçersiz ya da süresi dolmuş; Şifremi Unuttum'dan yeni bağlantı isteyin.");
        await SetPasswordAsync(user, req.NewPassword, "Şifre bağlantıyla sıfırlandı");
    }

    /// <summary>Oturumdaki kullanıcının şifre değiştirmesi; geçici şifreli hesabın ilk girişte zorunlu adımı.</summary>
    /// <summary>Diğer oturumlar kapanır; bu oturum için yeni damgalı belirteç döner.</summary>
    public async Task<LoginResponse> ChangePasswordAsync(ChangePasswordRequest req)
    {
        await access.EnsureNotImpersonatingAsync();
        var me = await access.MeAsync(allowPendingPasswordChange: true);
        if (!AuthService.Verify(me, req.CurrentPassword)) throw AppException.BadRequest("Mevcut şifre hatalı.");
        if (req.NewPassword == req.CurrentPassword) throw AppException.BadRequest("Yeni şifre mevcut şifreden farklı olmalıdır.");
        AuthService.EnsureStrong(req.NewPassword);
        await SetPasswordAsync(me, req.NewPassword, "Şifre değiştirildi");
        return new LoginResponse(auth.CreateToken(me), Dto(me));
    }

    /// <summary>Yeni şifre bekleyen onay talebini de geçersiz kılar (kullanıcı şifresini kendisi belirledi).</summary>
    async Task SetPasswordAsync(User user, string password, string action)
    {
        user.PasswordHash = AuthService.Hash(user, password);
        user.RotateSecurityStamp(); // eski belirteçler (çalınmış olabilir) düşer
        LogAnonymous(user, action);
        user.MustChangePassword = false;
        (user.FailedLogins, user.LockedUntil) = (0, null); // yeni şifre kilidi açar
        await db.PasswordResetRequests.Where(r => r.UserId == user.Id && r.Status == ResetStatus.Pending).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
    }

    /// <summary>Onaylayanın görebildiği talepler: bölüm başkanı kendi bölümündeki öğretim elemanlarınınkini, admin hepsini (dekan görmez).</summary>
    async Task<IQueryable<PasswordResetRequest>> VisibleResetsAsync()
    {
        await access.EnsureNotImpersonatingAsync(); // şifre talepleri yerine geçen yöneticiye kapalı
        var me = await access.MeAsync();
        var q = db.PasswordResetRequests.AsQueryable();
        return me.Role switch
        {
            UserRole.Admin => q,
            UserRole.DepartmentHead => q.Where(r => r.User.Role == UserRole.Instructor && r.User.DepartmentId == me.DepartmentId),
            _ => throw AppException.Forbidden(),
        };
    }

    public async Task<List<ResetRequestDto>> ResetsAsync(ResetStatus status)
    {
        var cutoff = DateTime.UtcNow - RequestLife;
        return await (await VisibleResetsAsync()).Where(r => r.Status == status && (status != ResetStatus.Pending || r.CreatedAt > cutoff))
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new ResetRequestDto(r.Id, r.UserId, r.User.FullName, r.User.Email, r.User.Role, r.User.Department!.Name,
                r.Status, r.CreatedAt, r.ResolvedAt, r.ResolvedBy!.FullName, r.RequestIp))
            .ToListAsync();
    }

    public async Task ResolveAsync(int id, bool approve)
    {
        var me = await access.MeAsync();
        var r = await (await VisibleResetsAsync()).Include(x => x.User).FirstOrDefaultAsync(x => x.Id == id && x.Status == ResetStatus.Pending)
                ?? throw AppException.NotFound("Bekleyen talep bulunamadı.");
        if (r.CreatedAt < DateTime.UtcNow - RequestLife)
            throw AppException.BadRequest("Talebin süresi doldu; kullanıcı yeni talep açmalı.");
        if (approve)
        {
            r.User.PasswordHash = r.NewPasswordHash;
            r.User.RotateSecurityStamp();
            (r.User.FailedLogins, r.User.LockedUntil, r.User.MustChangePassword) = (0, null, false); // onaylı şifre kilidi de açar
            // Aynı hesabın diğer bekleyen talepleri (başka kişiden gelmiş olabilir) onayla birlikte geçersiz olur.
            foreach (var other in await db.PasswordResetRequests.Where(x => x.UserId == r.UserId && x.Id != r.Id && x.Status == ResetStatus.Pending).ToListAsync())
            {
                other.Status = ResetStatus.Rejected;
                other.ResolvedAt = DateTime.UtcNow;
                other.ResolvedById = me.Id;
            }
        }
        await audit.AddAsync(approve ? "Şifre talebi onaylandı" : "Şifre talebi reddedildi", subject: $"{r.User.FullName} <{r.User.Email}>",
            departmentId: r.User.DepartmentId, facultyId: r.User.FacultyId);
        r.Status = approve ? ResetStatus.Approved : ResetStatus.Rejected;
        r.ResolvedAt = DateTime.UtcNow;
        r.ResolvedById = me.Id;
        await db.SaveChangesAsync();
    }
}
