using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>Şifre özeti, şifre kuralı, JWT ve şifre sıfırlama bağlantısı üretimi.</summary>
public class AuthService(IConfiguration config)
{
    static readonly PasswordHasher<User> Hasher = new();

    public const int MinPasswordLength = 8;

    /// <summary>Sık kullanılan, tahmin edilmesi kolay şifreler (harf + rakam kuralını geçenler).</summary>
    static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "abcdefg1", "abcd1234", "abc12345", "abcde123", "qwerty123", "qwerty12", "qwerty1234", "password1", "password12", "password123",
        "passw0rd", "p@ssw0rd", "welcome1", "welcome123", "admin123", "admin1234", "selcuk123", "selcuk2026", "selcuk1", "sifre123",
        "sifre1234", "parola123", "a1234567", "aa123456", "iloveyou1", "letmein123", "qazwsx123", "1q2w3e4r", "1qaz2wsx", "q1w2e3r4",
        "test1234", "demo1234", "changeme1", "gizli123", "turkiye1", "turkiye123", "fenerbahce1", "galatasaray1", "besiktas1",
    };

    public static void EnsureStrong(string password)
    {
        if (password.Length < MinPasswordLength || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw AppException.BadRequest($"Şifre en az {MinPasswordLength} karakter olmalı, harf ve rakam içermelidir.");
        if (Common.Contains(password.TrimEnd('*', '!', '.', '?', '#', '$')))
            throw AppException.BadRequest("Bu şifre çok yaygın ve kolay tahmin edilir; başka bir şifre seçin.");
    }

    static readonly User Dummy = new() { PasswordHash = Hasher.HashPassword(new User(), "dummy-parola-1") };

    /// <summary>Kayıtsız e-postada da gerçek bir şifre doğrulaması kadar zaman harcanır; yanıt süresinden hesabın varlığı anlaşılmasın.</summary>
    public static void BurnTime(string password) => Hasher.VerifyHashedPassword(Dummy, Dummy.PasswordHash, password);

    /// <summary>Yeni hesap için geçici şifre (karışan 0/O, 1/l/I yok).</summary>
    public static string TemporaryPassword()
    {
        string p;
        do p = RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);
        while (!p.Any(char.IsLetter) || !p.Any(char.IsDigit));
        return p;
    }

    /// <summary>
    /// Şifre sıfırlama bağlantısının belirteci: kullanıcı no + son geçerlilik + imza. İmza kullanıcının mevcut şifre özetini de kapsar;
    /// şifre değişince (bağlantı kullanılınca ya da onaylı talep uygulanınca) belirteç kendiliğinden geçersizleşir — tek kullanımlık.
    /// </summary>
    public string ResetToken(User user, TimeSpan life)
    {
        var exp = DateTimeOffset.UtcNow.Add(life).ToUnixTimeSeconds();
        return $"{user.Id}.{exp}.{Sign(user, exp)}";
    }

    public static int? ResetTokenUserId(string token) =>
        token.Split('.') is [var id, _, _] && int.TryParse(id, out var v) ? v : null;

    public bool CheckResetToken(User user, string token) =>
        token.Split('.') is [_, var e, var sig] && long.TryParse(e, out var exp) && exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(sig), Encoding.ASCII.GetBytes(Sign(user, exp)));

    string Sign(User user, long exp) => Base64UrlEncoder.Encode(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(config["Jwt:Key"]!), Encoding.UTF8.GetBytes($"reset.{user.Id}.{exp}.{user.PasswordHash}")));

    public static string Hash(User user, string password) => Hasher.HashPassword(user, password);

    public static bool Verify(User user, string password) =>
        Hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;

    /// <param name="roles">Oturumdaki kullanıcı için AccessService.MyRoles (aktif panel Role'ü değiştirdiğinden); diğerlerinde hesaptan.</param>
    public static UserDto ToDto(User u, IReadOnlyList<UserRole>? roles = null) => new(
        u.Id, u.Email, u.FullName, u.Role,
        u.FacultyId, u.Faculty?.Name ?? u.Department?.Faculty?.Name, u.DepartmentId, u.Department?.Name, u.IsActive, u.MustChangePassword,
        [.. roles ?? u.Roles()], u.AlsoInstructor);

    public static UserDto ToDto(User u) => ToDto(u, null);

    /// <summary>JWT; rol talebi oturumun aktif panelidir (varsayılan ana rol). Panel geçişi yeni belirteçle olur.</summary>
    /// <param name="impersonator">Admin başkasının hesabına geçtiyse: belirteç kısa ömürlü olur, admin ve gerekçe her istekte bilinir.</param>
    public string CreateToken(User user, UserRole? activeRole = null, User? impersonator = null, string? reason = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, (activeRole ?? user.Role).ToString()),
            new(AccessService.StampClaim, user.SecurityStamp),
        };
        if (impersonator is not null)
        {
            claims.Add(new(AccessService.ImpersonatorClaim, impersonator.Id.ToString()));
            claims.Add(new(AccessService.ImpersonationReasonClaim, reason ?? ""));
        }
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"],
            audience: config["Jwt:Issuer"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(impersonator is null ? 12 : 2),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
