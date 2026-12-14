namespace Sds.Api.Services;

/// <summary>
/// Kurumsal kimlik doğrulama (OpenID Connect) ayarları — "Sso" bölümü / Sso__* ortam değişkenleri.
/// Authority boşsa kurumsal giriş kapalıdır; e-posta + şifre girişi her durumda çalışır.
/// </summary>
public class SsoOptions
{
    public const string Scheme = "sso";
    public const string CookieScheme = "sso-cookie";

    /// <summary>Kimlik sağlayıcının adresi, ör. https://login.microsoftonline.com/{kiracı}/v2.0</summary>
    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    /// <summary>Giriş ekranındaki düğme yazısı.</summary>
    public string DisplayName { get; set; } = "Kurumsal Hesapla Giriş";
    /// <summary>Kabul edilen e-posta alan adları (virgülle); boşsa hepsi. Ör. "selcuk.edu.tr".</summary>
    public string? AllowedDomains { get; set; }
    /// <summary>E-postanın aranacağı talepler (sırayla): Entra ID çoğu zaman preferred_username/upn verir.</summary>
    public string EmailClaims { get; set; } = "email,preferred_username,upn";

    public bool Enabled => !string.IsNullOrWhiteSpace(Authority);

    public IEnumerable<string> Domains => (AllowedDomains ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Hata giriş sayfasına adres parçasıyla (#) döner: sunucu günlüklerine düşmez.</summary>
    public static string ErrorRedirect(string message) => "/giris#sso-hata=" + Uri.EscapeDataString(message);
}
